// How the model pass reads its lights' set, each light's arrival and the shadow maps that cut it,
// the metallic-roughness model's specular, the probes and the environment, and the glow lights
// global illumination marches to. Imported by modelpass alone, so a shader that imports modelpass
// sees the set and not these.
module lights;

__exported import lightset;
import scenefield;
import penumbra;
import gi;
import color;

// Whether this build of the model pass reads global illumination, which it leaves out where it is
// compiled with NO_BOUNCE, as ModelRenderer draws a frame without global illumination, and whether
// it shades the glow lights, which it leaves out where it is compiled with NO_GLOW_LIGHTS or
// NO_BOUNCE, as it draws a frame that has none. Their marches are half of its fragment stage,
// global illumination most of the rest, and lavapipe compiles each pipeline's variants as it first
// draws with them.
#if defined(NO_BOUNCE)
public static const bool Bouncing = false;
#else
public static const bool Bouncing = true;
#endif
#if defined(NO_GLOW_LIGHTS) || defined(NO_BOUNCE)
public static const bool Glowing = false;
#else
public static const bool Glowing = true;
#endif

// LightKind's values.
public static const int Directional = 0;
public static const int Point = 1;
public static const int Spot = 2;
public static const int Ambient = 3;

// Light arriving at a point with a normal from one light, by Lambert's cosine, divided by the
// square of the distance for a point or a spot, brought smoothly to nothing at its range, and cut
// to a spot's cone.
public float3 arrivingPlaced(Light light, float3 place, float3 n)
{
    int kind = int(light.positionAndKind.w);
    float3 color = light.colorAndShadow.xyz;
    if (kind == Ambient)
        return color;
    if (kind == Directional)
        return color * max(dot(n, -light.directionAndRange.xyz), 0.0);

    float3 toLight = light.positionAndKind.xyz - place;
    float distanceSquared = max(dot(toLight, toLight), 1e-4);
    float3 l = toLight * rsqrt(distanceSquared);
    float result = max(dot(n, l), 0.0) / distanceSquared;

    float range = light.directionAndRange.w;
    if (range > 0.0)
    {
        // Full near the light and nothing at the range, without the step a plain cut leaves.
        float edge = saturate(1.0 - pow(distanceSquared / (range * range), 2.0));
        result *= edge * edge;
    }

    if (kind == Spot)
        result *= smoothstep(light.cone.y, max(light.cone.x, light.cone.y + 1e-4), dot(-l, light.directionAndRange.xyz));
    return color * result;
}

// How much of the shadowed light reaches this point through cascade c, from 0 to 1, or -1 when the
// cascade's tile does not hold it, or the point lies before its near plane, where its casters are
// clamped onto that plane, so the next cascade, reaching farther toward the light, reads it. Each
// counted cascade is a quarter of the map, two tiles on a side, and the fill after them, c being
// the count, a map of its own. The point is moved off its surface by a texel and a half of that
// cascade along the normal turned to the sun's side of the face (litSide) before it is compared, so a
// surface does not shadow itself where the map's texels slant across it, and the sixteen depths of
// the four by four texels around it are compared and weighed bilinearly by where the point lies
// among them, three texels' worth, so the comparison ramps across each texel rather than standing
// still across it and stepping at its side. Taken at the nine nearest depths, on a face the sun
// grazes, where a texel spans some seven pixels, the edge stands in stairs that change their
// pattern as the face passes from one cascade to the next in flight, and a shadow's edge on a
// floor under texels of eight pixels steps by as much as ShadowEdgeTests reads. A point a little inside a tile's edge counts as outside, so the sixteen
// never reach into a neighboring tile. edge says how far toward the
// tile's edge the point is, from 0 in its middle to 1 at that border. Where the sun is given a
// width (SetShadowSoftness) the edge softens with the caster's height over the point instead
// (cascadeSoftly), its taps held a texel and a half inside the tile.
public float cascadeReachedPlaced(int c, float3 place, float3 n, float2 texel, out float edge)
{
    edge = 1.0;
    float3 off = litSide(n, -lighting.lights[max(lighting.shadowLight, 0)].directionAndRange.xyz);
    float4 clip = mul(lighting.shadowCascades[c], float4(place + off * lighting.shadowTexels[c] * 1.5, 1.0));
    float3 p = clip.xyz / clip.w;
    if (any(abs(p.xy) > 0.995) || p.z > 1.0 || p.z < 0.0)
        return -1.0;

    edge = max(abs(p.x), abs(p.y)) / 0.995;
    bool fill = c >= lighting.cascadeCount;
    if (fill)
    {
        uint width, height;
        shadowFillMap.GetDimensions(width, height);
        texel = 1.0 / float2(width, height);
    }
    float2 uv = fill ? p.xy * 0.5 + 0.5 : (p.xy * 0.5 + 0.5 + float2(c % 2, c / 2)) * 0.5;
    if (lighting.shadowSoftness.x > 0.0)
    {
        float2 corner = fill ? float2(0.0) : float2(c % 2, c / 2) * 0.5;
        float2 across = fill ? float2(1.0) : float2(0.5);
        return cascadeSoftly(c, p, uv, texel, corner + texel * 1.5, corner + across - texel * 1.5, fill, n, place);
    }
    float2 st = uv / texel - 0.5;
    float2 base = floor(st);
    float2 f = st - base;
    float reached = 0.0;
    for (int y = -1; y <= 2; y++)
    {
        float wy = y == -1 ? 1.0 - f.y : (y == 2 ? f.y : 1.0);
        for (int x = -1; x <= 2; x++)
        {
            float wx = x == -1 ? 1.0 - f.x : (x == 2 ? f.x : 1.0);
            float2 at = (base + float2(x, y) + 0.5) * texel;
            float depth = fill ? shadowFillMap.SampleLevel(lightNearest, at, 0.0).r : shadowMap.SampleLevel(lightNearest, at, 0.0).r;
            reached += wx * wy * (p.z - 0.0005 <= depth ? 1.0 : 0.0);
        }
    }
    return reached / 9.0;
}

// The normal n of a face turned to the side toward a light, toward being the way to it, which a
// shadow's point is moved along before it is compared. A two-sided face lit from its back, as a
// plant's thin wall is, has its normal facing away from the light, and moved along it the point
// goes behind the face as the light sees it, so the face shadows itself, and in a field of such
// walls those lit from their backs read in speckles and stripes where every wall is lit evenly.
public float3 litSide(float3 n, float3 toward)
{
    return dot(n, toward) < 0.0 ? -n : n;
}

// How many cascades the shadowed light's shadow is read through, the counted ones and the fill
// past them where the buffer carries one.
public int shadowCascadesRead()
{
    int counted = lighting.cascadeCount;
    return counted < 4 && lighting.shadowTexels[counted] > 0.0 ? counted + 1 : counted;
}

// How much of the shadowed light reaches this point, from 0 to 1, from the nearest cascade whose
// tile holds it. Across the outer fifth of a tile the next cascade is read too and blended in, so
// where one cascade gives way to the next the shadow's softness changes over a band rather than in
// a step, the last counted cascade giving way to the fill where there is one, and past the last
// cascade's band the shadow fades out rather than stopping at a line.
public float lightReachingPlaced(float3 place, float3 n)
{
    float held;
    return lightReachingPlaced(place, n, held);
}

// The same, with how much of the point the counted cascades hold, 1 within them, falling to 0
// across the last one's edge as its shadow is let go there, and 0 past it, the fill's coarse
// texels holding none, so the contact shadows kept past the map's reach go on over the fill's.
public float lightReachingPlaced(float3 place, float3 n, out float held)
{
    held = 0.0;
    uint width, height;
    shadowMap.GetDimensions(width, height);
    float2 texel = 1.0 / float2(width, height);
    int counted = lighting.cascadeCount;
    int cascades = shadowCascadesRead();
    for (int c = 0; c < cascades; c++)
    {
        float edge;
        float reached = cascadeReachedPlaced(c, place, n, texel, edge);
        if (reached < 0.0)
            continue;

        held = c < counted ? 1.0 : 0.0;
        float blend = saturate((edge - 0.8) / 0.2);
        if (blend <= 0.0)
            return reached;
        float nextEdge;
        float next = c + 1 < cascades ? cascadeReachedPlaced(c + 1, place, n, texel, nextEdge) : -1.0;
        if (c < counted && (next < 0.0 || c + 1 == counted))
            held = 1.0 - blend;
        return lerp(reached, next < 0.0 ? 1.0 : next, blend);
    }
    return 1.0;
}

// The light the plane a program set (SetReflectionPlane) mirrors onto a surface at `place` facing
// n, whose pixel is at `position` in the window (SV_Position), read at that pixel's place in the
// mirrored picture, blurred down its mips as roughness rises to a half, in a, how much of it holds:
// all of it on the plane, none as far off it as lighting.mirror.z or as n turns more than 25
// degrees from the plane's normal, and none in a view with no plane, a render target's or a
// probe's faces or the mirrored view's own. Each pixel of a surface lying in the plane looks at
// the plane's mirror image of what it would see through the plane, which the camera mirrored in
// the plane sees at the same place in its picture, turned upside down to keep the faces' order.
public float4 mirroredPlaced(float4 position, float3 place, float3 n, float roughness)
{
    if (lighting.mirror.x <= 0.0)
        return float4(0.0);
    float off = abs(dot(lighting.mirrorPlane.xyz, place) - lighting.mirrorPlane.w);
    float hold = saturate(1.0 - off / lighting.mirror.z) * smoothstep(0.9, 0.97, dot(n, lighting.mirrorPlane.xyz));
    if (hold <= 0.0)
        return float4(0.0);
    float2 uv = position.xy * lighting.mirrorScreen.xy;
    uv.y = 1.0 - uv.y;
    return float4(mirrorMap.SampleLevel(lightLinear, uv, saturate(roughness * 2.0) * min(lighting.mirror.y, 6.0)).rgb, hold);
}

// The light from all around a surface facing n that global illumination's probes leave to what lies
// past them, past the field's cascades, as a sky over a ground, the sky's light from above, `sky`,
// on the share of the sphere above the surface's horizon, (1 + n.y) / 2 of it, and below its
// horizon the light the ground sends back, the ground's color times the sky's light on it, the
// ground's color taken as the surface's own (`ground`). The directional lights add their share of
// the ground's light (distantSun). Taken as the environment's irradiance along n, a wall past the
// field would take the map's light below its horizon whole, and as the ambient lights' whole, all
// of it, where global illumination inside the field gives it half the sky and the ground's light.
public float3 distantAround(float3 sky, float3 n, float3 ground)
{
    float above = saturate(n.y * 0.5 + 0.5);
    return sky * (above + ground * (1.0 - above));
}

// The light the ground under a surface facing n sends it of a directional light, the ground's
// color times the light the lamp gives a floor where `reached` of it reaches the ground, on the
// share of the sphere below the surface's horizon (distantAround).
public float3 distantSun(Light lamp, float3 n, float3 ground, float reached)
{
    return ground * arrivingPlaced(lamp, float3(0.0), float3(0.0, 1.0, 0.0)) * (reached * saturate(0.5 - n.y * 0.5));
}

// How much of the shadowed light reaches the ground a surface at p facing n looks at, read where
// the point moved along n by a cell of the field's coarsest built cascade lies, as a floor. Read at
// the point itself, a face turned from the sun lies behind its own mesh as the sun sees it and is
// always in shadow, so a wall with the sun behind it would take none of the sunlit ground before
// it, which global illumination inside the field gives it; read there, it takes the ground lit
// where its own shadow ends short of the point and shadowed where the shadow reaches past it, as a
// hill's shaded side in its own long shadow at a low sun.
public float groundReachedPlaced(float3 p, float3 n)
{
    int c = fieldCoarsestBuilt(bouncedField, int(bouncedField.counts.x) - 1);
    float cell = c < 0 ? 0.0 : bouncedField.cascades[c].originAndCell.w;
    return lightReachingPlaced(p + n * cell, float3(0.0, 1.0, 0.0));
}

// Where the shadowed spot light in slot (counted from 0) lies in the map. The last tile is the
// map's lower right quarter, split by rank as ShadowFit.SpotTileArea splits it, whole for one light,
// quarters for up to four, and past four quarters for the first two and sixteenths in its lower
// half for the rest.
public void spotTile(int slot, out float2 origin, out float size)
{
    int count = lighting.spotShadowCount;
    size = 0.5;
    origin = float2(0.5, 0.5);
    if (count > 4 && slot >= 2)
    {
        size = 0.125;
        origin = float2(0.5, 0.75) + float2((slot - 2) % 4, (slot - 2) / 4) * 0.125;
    }
    else if (count > 1)
    {
        size = 0.25;
        origin = float2(0.5, 0.5) + float2(slot % 2, slot / 2) * 0.25;
    }
}

// The face of the shadowed point light in slot (counted from 0) that a point the way away from the
// light lies furthest along the axis of, and where it lies in the point map. The lights that matter
// most have a layer to each face, and the rest a quarter of one at half the size, as
// ShadowFit.PointFaceArea lays them out, with texels twice as wide.
public int pointFace(float3 away, int slot, out int layer, out float2 origin, out float scale)
{
    float3 size = abs(away);
    int face = size.x >= size.y && size.x >= size.z ? (away.x >= 0.0 ? 0 : 1)
             : size.y >= size.z ? (away.y >= 0.0 ? 2 : 3)
             : (away.z >= 0.0 ? 4 : 5);
    int full = int(lighting.pointShadow.z);
    layer = slot * 6 + face;
    origin = float2(0.0, 0.0);
    scale = 1.0;
    if (slot >= full)
    {
        int index = (slot - full) * 6 + face;
        layer = full * 6 + index / 4;
        origin = float2(index % 4 % 2, index % 4 / 2) * 0.5;
        scale = 0.5;
    }
    return face;
}

// How much of the shadowed spot light in slot (counted from 0) at lightPosition reaches this
// point, from 0 to 1, from its square of the map's last tile, compared as the cascades are. Its
// texels widen with distance from the light, so the offset along the normal, turned to the light's
// side (litSide), does too.
public float spotLightReachingPlaced(float3 place, float3 n, float3 lightPosition, int slot)
{
    float offset = lighting.spotShadowTexels[slot / 4][slot % 4] * distance(place, lightPosition) * 1.5;
    float4 clip = mul(lighting.spotShadows[slot], float4(place + litSide(n, lightPosition - place) * offset, 1.0));
    if (clip.w <= 0.0)
        return 1.0;
    float3 p = clip.xyz / clip.w;
    if (any(abs(p.xy) > 0.995) || p.z > 1.0 || p.z < 0.0)
        return 1.0;

    uint width, height;
    shadowMap.GetDimensions(width, height);
    float2 texel = 1.0 / float2(width, height);
    float2 origin;
    float size;
    spotTile(slot, origin, size);
    // Kept a texel inside the square, so the comparisons around an edge read no other light's.
    float2 uv = clamp(origin + (p.xy * 0.5 + 0.5) * size, origin + texel, origin + size - texel);
    float reached = 0.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
            reached += p.z - 0.00002 <= shadowMap.SampleLevel(lightNearest, uv + float2(x, y) * texel, 0.0).r ? 1.0 : 0.0;
    return reached / 9.0;
}

// How much of the shadowed point light in slot (counted from 0) at lightPosition reaches this
// point, from 0 to 1, from the face of its six that the point lies furthest along the axis of,
// compared as the cascades are. Its texels widen with distance from the light, as a spot light's.
public float pointLightReachingPlaced(float3 place, float3 n, float3 lightPosition, int slot)
{
    float3 away = place - lightPosition;
    int layer;
    float2 origin;
    float scale;
    int face = pointFace(away, slot, layer, origin, scale);
    float offset = lighting.pointShadow.x / scale * length(away) * 1.5;
    float4 clip = mul(lighting.pointShadowFaces[slot * 6 + face], float4(place + litSide(n, -away) * offset, 1.0));
    if (clip.w <= 0.0)
        return 1.0;
    float3 p = clip.xyz / clip.w;
    if (p.z > 1.0 || p.z < 0.0)
        return 1.0;

    uint width, height, layers;
    pointShadowMap.GetDimensions(width, height, layers);
    float2 texel = 1.0 / float2(width, height);
    float2 uv = clamp(origin + (p.xy * 0.5 + 0.5) * scale, origin + texel, origin + scale - texel);
    float reached = 0.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
            reached += p.z - 0.00002 <= pointShadowMap.SampleLevel(lightNearest, float3(uv + float2(x, y) * texel, layer), 0.0).r ? 1.0 : 0.0;
    return reached / 9.0;
}

// The way light comes from one light to a point, for specular.
public float3 fromLightPlaced(Light light, float3 place)
{
    int kind = int(light.positionAndKind.w);
    return kind == Directional ? light.directionAndRange.xyz : normalize(place - light.positionAndKind.xyz);
}

static const float PI = 3.14159265;

// How much of a light reflects toward the eye off microfacets of this roughness, as GGX's
// distribution and Smith's height-correlated shadowing have it, with Schlick's Fresnel. Times pi,
// since a light here is given as the light a white diffuse surface facing it returns, so the
// diffuse term is the albedo itself rather than the albedo over pi. Fresnel's base is held to 0 to
// 1, since with the light at the eye, as a lamp carried with the camera is, the half vector is the
// view's and their dot rounds a little over 1, and the fifth power of a base a little under 0 is no
// number on a device that takes a power as exp2 of a logarithm, as lavapipe does, which leaves
// pixels black in a room lit by a light at its camera.
public float3 specularReflected(float3 n, float3 v, float3 l, float3 f0, float alpha, out float3 fresnel)
{
    float3 h = normalize(v + l);
    float nl = max(dot(n, l), 1e-4);
    float nv = max(dot(n, v), 1e-4);
    float nh = max(dot(n, h), 0.0);
    float a2 = alpha * alpha;
    float d = nh * nh * (a2 - 1.0) + 1.0;
    float distribution = a2 / (PI * d * d);
    float visibility = 0.5 / (nl * sqrt(nv * nv * (1.0 - a2) + a2) + nv * sqrt(nl * nl * (1.0 - a2) + a2));
    fresnel = f0 + (1.0 - f0) * pow(saturate(1.0 - dot(v, h)), 5.0);
    return distribution * visibility * fresnel * PI;
}

// The light a white diffuse surface facing n returns from nine spherical harmonic coefficients in
// EnvironmentMap.Irradiance's order.
public float3 harmonics(float4 c[9], float3 n)
{
    float3 sum = c[0].xyz * 0.282095
        + c[1].xyz * (0.488603 * n.y)
        + c[2].xyz * (0.488603 * n.z)
        + c[3].xyz * (0.488603 * n.x)
        + c[4].xyz * (1.092548 * n.x * n.y)
        + c[5].xyz * (1.092548 * n.y * n.z)
        + c[6].xyz * (0.315392 * (3.0 * n.z * n.z - 1.0))
        + c[7].xyz * (1.092548 * n.x * n.z)
        + c[8].xyz * (0.546274 * (n.x * n.x - n.y * n.y));
    return max(sum, float3(0.0));
}

// A bound probe's irradiance from the buffer of its slot.
public float3 probeIrradiance(int i, float3 n)
{
    float4 c[9];
    for (int k = 0; k < 9; k++)
    {
        if (i == 0) c[k] = probeIrradiance0[k];
        else if (i == 1) c[k] = probeIrradiance1[k];
        else if (i == 2) c[k] = probeIrradiance2[k];
        else c[k] = probeIrradiance3[k];
    }
    return harmonics(c, n);
}

// The bound probe whose box holds a point, the smallest where boxes overlap, or -1. A point a
// hundredth past a wall of the box still counts, so a room's wall built on the box's wall is in it
// everywhere rather than in it and out of it pixel by pixel.
public int probeAtPlaced(float3 p)
{
    int found = -1;
    float smallest = 1e30;
    for (int i = 0; i < min(int(lighting.probeCount.x), 4); i++)
    {
        float3 h = lighting.probes[i].halfSizeAndMip.xyz;
        float3 d = abs(p - lighting.probes[i].centerAndIntensity.xyz);
        float volume = h.x * h.y * h.z;
        if (all(d <= h * 1.01 + 0.01) && volume < smallest)
        {
            found = i;
            smallest = volume;
        }
    }
    return found;
}

// A probe's cube along a direction at a mip, by its slot.
public float3 probeSample(int i, float3 direction, float mip)
{
    if (i == 0) return probeMap0.SampleLevel(lightLinear, direction, mip).rgb;
    if (i == 1) return probeMap1.SampleLevel(lightLinear, direction, mip).rgb;
    if (i == 2) return probeMap2.SampleLevel(lightLinear, direction, mip).rgb;
    return probeMap3.SampleLevel(lightLinear, direction, mip).rgb;
}

// The way into a probe's cube that a ray from p along r meets the box's wall, from the middle the
// probe was captured at, so a reflection lands where the room's wall is rather than at infinity.
public float3 boxProjectedPlaced(int i, float3 p, float3 r)
{
    float3 center = lighting.probes[i].centerAndIntensity.xyz;
    float3 h = lighting.probes[i].halfSizeAndMip.xyz;
    float3 far = (center + h - p) / r;
    float3 near = (center - h - p) / r;
    float3 exits = max(far, near);
    float t = min(exits.x, min(exits.y, exits.z));
    return p + r * t - center;
}

// The light a white diffuse surface facing n returns from the environment.
public float3 environmentIrradiance(float3 n)
{
    float4 c[9];
    for (int k = 0; k < 9; k++)
        c[k] = environmentIrradianceBuffer[k];
    return harmonics(c, n);
}

// The share of light from all around that a surface reflects, with no environment to reflect, as
// the split sum takes it apart from the light, GGX's lobe integrated for each cosine to the eye and
// roughness (SpecularShares), so a smooth or metal surface under an ambient light is not black.
// The analytic fit for mobile, the alternative, gives a rough metal wall seen square on less of
// the light around it than the lobe gives.
public float3 ambientReflected(float3 f0, float roughness, float nv)
{
    float2 ab = specularShares.SampleLevel(lightLinear, float2(saturate(nv), saturate(roughness)), 0).rg;
    return f0 * ab.x + ab.y;
}

// The light the glow lights send a surface at p facing n straight, irradiance over pi, which no
// probe above a floor holds of a lamp lying on it, the four brightest at p marched to, with halves
// by their faces' halves, or else once each to their middles as a ray's hit does (glowLightsAt in
// gi.slang).
public float3 glowLightsPlaced(float3 p, float3 n, bool halves)
{
    return glowLightsAt(SplitVolume(reflectField, lightLinear), bouncedField, reflectLights, p, n, 4, halves) / 3.14159265;
}

// The same light with nothing between, in closed form, which a pixel weighs by the share the
// view's gather found let through (glowGathered in windowgather.slang).
public float3 glowLightsUnhiddenPlaced(float3 p, float3 n) { return glowLightsUnhidden(bouncedField, reflectLights, p, n) / 3.14159265; }

// The same for a point in world numbers, as a program's shader holds input.world and the points it
// makes from it, each point taken against the frame's origin first (placeOf), with the precision a
// float has at its size. The engine's own lighting hands its places to the ones above.
public float3 arriving(Light light, float3 world, float3 n) { return arrivingPlaced(light, placeOf(world), n); }
public float cascadeReached(int c, float3 world, float3 n, float2 texel, out float edge) { return cascadeReachedPlaced(c, placeOf(world), n, texel, edge); }
public float lightReaching(float3 world, float3 n) { return lightReachingPlaced(placeOf(world), n); }
public float lightReaching(float3 world, float3 n, out float held) { return lightReachingPlaced(placeOf(world), n, held); }
public float4 mirrored(float4 position, float3 world, float3 n, float roughness) { return mirroredPlaced(position, placeOf(world), n, roughness); }
public float groundReached(float3 world, float3 n) { return groundReachedPlaced(placeOf(world), n); }
// lightPosition here and below is the light's place as the lighting buffer holds it, against the
// origin, beside a point in world numbers.
public float spotLightReaching(float3 world, float3 n, float3 lightPosition, int slot)
{
    return spotLightReachingPlaced(placeOf(world), n, lightPosition, slot);
}
public float pointLightReaching(float3 world, float3 n, float3 lightPosition, int slot)
{
    return pointLightReachingPlaced(placeOf(world), n, lightPosition, slot);
}
public float3 fromLight(Light light, float3 world) { return fromLightPlaced(light, placeOf(world)); }
public int probeAt(float3 world) { return probeAtPlaced(placeOf(world)); }
public float3 boxProjected(int i, float3 world, float3 r) { return boxProjectedPlaced(i, placeOf(world), r); }
public float3 glowLights(float3 world, float3 n, bool halves) { return glowLightsPlaced(placeOf(world), n, halves); }

// What the passes of global illumination share, which are directions laid out on an octahedron,
// rays traced through the scene's distance field, and the light reaching a surface the field holds,
// the sun's where the field lets the sun through and the lamps', each that casts shadows where the
// field lets it through too, which a surface sends back along a ray that met it (hitOwnLight in
// probelight.slang).
module gi;

import scenefield;
__exported import glow;
// What a ray carries and how it ended (ProbeRay), the sky a ray that leaves the field takes
// (ISky) and the octahedral map's texels, the RadianceCascades module's.
__exported import rc_probes;

public static const float Pi = 3.14159265358979;

// A surface's normal from the cross of its ways along two axes of the window's depth, or facing the
// eye along `toEye` where the cross has no length or none a float holds. Far from the world's
// origin, a far texel's neighbor read back from the depth falls on the same point, and the normal
// made from it is a value that is not a number, which the glow lights' light at the point would
// carry and the light gathered there spread over the land.
public float3 surfaceNormal(float3 crossed, float3 toEye)
{
    float length2 = dot(crossed, crossed);
    return length2 > 1e-20 && length2 < 1e30 ? crossed * rsqrt(length2) : normalize(toEye);
}

// The lights the indirect light is lit by, as the renderer writes them each frame, each laid out
// as the model pass's light is.
public struct GiLight
{
    // xyz: where it is. w: 1 for a point light, 2 for a spot light.
    public float4 positionAndKind;
    // xyz: the way a spot light points. w: how far it reaches, 0 for no limit.
    public float4 directionAndRange;
    // rgb: its color times its intensity, linear.
    public float4 colorAndShadow;
    // x: the cosine of a spot light's inner cone. y: of its outer one.
    public float4 cone;
};

// Every place in it, the lamps' and the glow lights', against the frame's origin (RenderOrigin).
public struct GiLights
{
    // xyz: the way toward the sun. w: 1 where there is a sun.
    public float4 sunDirection;
    // rgb: the sun's color times its intensity, linear.
    public float4 sunColor;
    // rgb: the light from all around where a ray reaches nothing, linear, or with w 1 what the
    // environment map is multiplied by, its intensity, where the map stands in for it.
    public float4 sky;
    // x: how many lights. y: unused. z: how strongly the indirect light of the frame before is
    // added. w: 1 where a probe's ray's hit takes every glow light by its own form, none as one
    // point (gi.points).
    public float4 counts;
    public GiLight lights[16];
    // x: how many of glows hold a light. yzw: the least corner of the box every glow light's reach
    // lies in.
    public float4 glowCounts;
    // xyz: the most corner of that box. w: 1 where the split's rays take the carried emitters' own
    // light where they meet them, a hit then taking no glow light and no pixel marching to one.
    public float4 glowHigh;
    // The places whose light is the one the frame before had there, a bit a place, the first 32 in
    // the first uint.
    public uint4 glowKept[GlowKeptVectors];
    public GlowLight glows[MostGlowLights];
    // How far each of them reaches as the eye can see it, four a vector, which is as far as a pixel
    // takes it, 0 for one no pixel takes. A ray's hit takes each as far as it reaches.
    public float4 glowSeen[MostGlowLights / 4];
};

// How much of the sun and of a glow light a point at p facing n takes, a ray's hit or a point the
// eye sees, from 0 to 1, or -1 where it is to be found through the scene's distance field.
public interface IHitShadows
{
    float sunReached(GiLights lights, float3 p, float3 n, float cell);
    float glowSeen(GlowLight light, float3 p, float3 n, float cell);
}

// The shadows found through the field alone.
public struct FieldShadows : IHitShadows
{
    public float sunReached(GiLights lights, float3 p, float3 n, float cell)
    {
        return -1.0;
    }

    public float glowSeen(GlowLight light, float3 p, float3 n, float cell)
    {
        return -1.0;
    }
}

// A color of the field at p, the cells' colors blended and divided by how much of them a surface
// painted, so a cell no surface painted lends nothing, or gray where none around p is painted.
public float3 surfaceAlbedo<V : IVolume>(V albedo, SceneFieldInfo info, float3 p)
{
    int c = fieldCascade(info, p, 1.0);
    if (c < 0)
        return float3(0.5);
    float4 oc = info.cascades[c].originAndCell;
    float size = info.counts.y;
    float3 cell = clamp((p - oc.xyz) / oc.w, 0.5, size - 0.5);
    float3 uvw = float3(cell.xy / size, (cell.z + float(c) * size) / (size * info.counts.x));
    float4 painted = albedo.sampleAt(uvw, 0);
    return painted.a > 0.05 ? painted.rgb / painted.a : float3(0.5);
}

// A color of the field at p on a surface facing n, the eight cells around p blended by hand, each
// kept only where the face whose color it holds looks the hit's way, its way within 60 degrees of
// n, a cosine of a half or more, or surfaceAlbedo's blend where none of them does, as at a thin
// edge, so the hit is not left dark. A cell on a corner's diagonal lies as far from either wall
// and holds whichever painted it, so a red wall's hit within a cell of the white wall it meets
// would blend the white in, and a cell's distance to the hit's plane does not tell those cells
// apart, as they lie as far from both.
public float3 surfaceAlbedoFacing<V : IVolume>(Texture3D<uint> faces, V albedo, SceneFieldInfo info, float3 p, float3 n)
{
    float2 gloss;
    return surfaceFacing(faces, albedo, info, p, n, gloss);
}

// The same, with in gloss the roughness and metallic share of the same cells blended the same way
// (faceGloss), or a material's default where no cell's face looks the way n does.
public float3 surfaceFacing<V : IVolume>(Texture3D<uint> faces, V albedo, SceneFieldInfo info, float3 p, float3 n, out float2 gloss)
{
    gloss = float2(0.5, 0.0);
    int c = fieldCascade(info, p, 1.0);
    if (c < 0)
        return float3(0.5);
    float4 oc = info.cascades[c].originAndCell;
    int size = int(info.counts.y);
    float3 q = clamp((p - oc.xyz) / oc.w, 0.5, float(size) - 0.5) - 0.5;
    int3 base = int3(floor(q));
    float3 f = q - float3(base);
    float4 sum = float4(0.0);
    float2 glossSum = float2(0.0);
    for (int corner = 0; corner < 8; corner++)
    {
        int3 offset = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        int3 at = min(base + offset, int3(size - 1));
        int3 texel = int3(at.xy, at.z + c * size);
        float3 lerps = lerp(1.0 - f, f, float3(offset));
        uint bits = faces.Load(int4(texel, 0));
        float facing = dot(faceWay(bits), n) >= 0.5 ? 1.0 : 0.0;
        float4 paint = albedo.loadAt(texel) * (lerps.x * lerps.y * lerps.z * facing);
        sum += paint;
        glossSum += faceGloss(bits) * paint.a;
    }
    if (sum.a <= 0.01)
        return surfaceAlbedo(albedo, info, p);
    gloss = glossSum / sum.a;
    return sum.rgb / sum.a;
}

// The emission of the field's surfaces at p, blended as their colors are.
public float3 surfaceGlow<V : IVolume>(V glow, V albedo, SceneFieldInfo info, float3 p)
{
    int c = fieldCascade(info, p, 1.0);
    if (c < 0)
        return float3(0.0);
    float4 oc = info.cascades[c].originAndCell;
    float size = info.counts.y;
    float3 cell = clamp((p - oc.xyz) / oc.w, 0.5, size - 0.5);
    float3 uvw = float3(cell.xy / size, (cell.z + float(c) * size) / (size * info.counts.x));
    float coverage = albedo.sampleAt(uvw, 0).a;
    return coverage > 0.05 ? glow.sampleAt(uvw, 0).rgb / coverage : float3(0.0);
}

// The emission of the field's surfaces at p as surfaceGlow blends it, less that of the surfaces
// global illumination carries as glow lights, whose cells say so in the glow's alpha, so a probe's
// ray that meets one does not take its light a second time. Near such a cell the eight cells around
// p are blended by hand, each carried one's light left out, since the blend of them all mixes the
// two.
public float3 surfaceGlowUncarried<V : IVolume>(V glow, V albedo, SceneFieldInfo info, float3 p)
{
    int c = fieldCascade(info, p, 1.0);
    if (c < 0)
        return float3(0.0);
    float4 oc = info.cascades[c].originAndCell;
    float size = info.counts.y;
    float3 cell = clamp((p - oc.xyz) / oc.w, 0.5, size - 0.5);
    float3 uvw = float3(cell.xy / size, (cell.z + float(c) * size) / (size * info.counts.x));
    float coverage = albedo.sampleAt(uvw, 0).a;
    if (coverage <= 0.05)
        return float3(0.0);
    float4 light = glow.sampleAt(uvw, 0);
    if (light.a <= 0.0)
        return light.rgb / coverage;
    float3 q = cell - 0.5;
    int3 base = int3(floor(q));
    float3 f = q - float3(base);
    float3 sum = float3(0.0);
    for (int corner = 0; corner < 8; corner++)
    {
        int3 offset = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        int3 at = min(base + offset, int3(int(size) - 1));
        float3 lerps = lerp(1.0 - f, f, float3(offset));
        float4 one = glow.loadAt(int3(at.xy, at.z + c * int(size)));
        sum += (one.a > 0.5 ? float3(0.0) : one.rgb) * (lerps.x * lerps.y * lerps.z);
    }
    return sum / coverage;
}

// GGX's reflection of a light along l toward v off a face of roughness and f0 facing n, its alpha
// squared widened by widen, times pi as the lights are given, as the reference's
// specularReflected, and in fresnel its Fresnel.
public float3 ggxReflected(float3 n, float3 v, float3 l, float3 f0, float roughness, float widen, out float3 fresnel)
{
    float alpha = max(roughness, 0.045) * max(roughness, 0.045);
    float3 h = normalize(v + l);
    float nl = max(dot(n, l), 1e-4);
    float nv = max(dot(n, v), 1e-4);
    float nh = max(dot(n, h), 0.0);
    float a2 = alpha * alpha + widen;
    float d = nh * nh * (a2 - 1.0) + 1.0;
    float distribution = a2 / (Pi * d * d);
    float visibility = 0.5 / (nl * sqrt(nv * nv * (1.0 - a2) + a2) + nv * sqrt(nl * nl * (1.0 - a2) + a2));
    fresnel = f0 + (1.0 - f0) * pow(1.0 - max(dot(v, h), 0.0), 5.0);
    return distribution * visibility * fresnel * Pi;
}

// The light the sun and the lights send back from p on a face facing n toward v, each light's
// diffuse share past its Fresnel and its GGX reflection, as the reference lights a glossy face,
// falling off as the model pass has it. The sun is found through shadows where they hold p and
// through the field elsewhere, and a lamp that casts shadows through the field, so a lamp the field
// hides lights none of a glossy hit either. A lamp's march goes toward the lamp from a cell and a
// half off the surface, looking from its first step. It stops half a cell or a quarter of a unit
// short of the lamp, whichever is more, so the lamp's own fitting does not hide it. The quarter
// is one length in all cells up to half a unit, so a fitting does not go dark as the eye comes
// near, and any farther short the march would pass over a floor the lamp hangs close under and
// light the room above. Kept two cells clear at its start, as seesThrough keeps both its ends, the
// march would begin a unit past its point in cells of half a unit and pass over a wall that near
// the surface, so a lamp outside a closed room of walls 0.3 thick would light the floor inside
// along the wall's foot. The lamps are read in one loop with one march of the field and one
// reflection in it, since each place a ray's hit is lit holds a copy of the whole. The sun is read
// before the loop, with its own march and reflection, so the loop holds no device ray.
public float3 directReflected<V : IVolume, Shadows : IHitShadows>(V field, SceneFieldInfo info, GiLights lights, float3 p, float3 n,
    float3 v, float3 diffuse, float3 f0, float roughness, float widen, Shadows shadows)
{
    float3 sent = float3(0.0);
    float cell = fieldCell(info, p);
    float3 from = p + n * (cell * 1.5);
    int count = min(int(lights.counts.x), 16);
    float3 sun = lights.sunDirection.xyz;
    float facing = dot(n, sun);
    if (lights.sunDirection.w > 0.5 && facing > 0.0)
    {
        // The sun's share, from shadows or from the field's march toward it where they hold
        // none of p. A hit the sun does not reach takes nothing of its reflection.
        float mapped = shadows.sunReached(lights, p, n, cell);
        if (mapped > 0.0 || (mapped < 0.0 && traceField(field, info, from, sun, cell, 1e5) < 0.0))
        {
            float result = mapped >= 0.0 ? facing * mapped : facing;
            float3 fresnel;
            float3 specular = ggxReflected(n, v, sun, f0, roughness, widen, fresnel);
            sent += lights.sunColor.rgb * result * (diffuse * (1.0 - fresnel) + specular);
        }
    }
    [loop]
    for (int i = 0; i < count; i++)
    {
        GiLight light = lights.lights[i];
        float3 toLight = light.positionAndKind.xyz - p;
        float distance2 = max(dot(toLight, toLight), 1e-4);
        float3 l = toLight * rsqrt(distance2);
        float3 color = light.colorAndShadow.rgb;
        float result = max(dot(n, l), 0.0) / distance2;
        float range = light.directionAndRange.w;
        if (range > 0.0)
        {
            float edge = saturate(1.0 - pow(distance2 / (range * range), 2.0));
            result *= edge * edge;
        }
        if (int(light.positionAndKind.w) == 2)
            result *= smoothstep(light.cone.y, max(light.cone.x, light.cone.y + 1e-4), dot(-l, light.directionAndRange.xyz));
        float3 along = light.positionAndKind.xyz - from;
        float apart = length(along);
        float reach = apart - max(cell * 0.5, 0.25);
        if (light.colorAndShadow.w >= 0.5 && result > 0.0 && reach > 0.0
            && traceField(field, info, from, along / apart, 0.0, reach) >= 0.0)
            continue;
        float3 fresnel;
        float3 specular = ggxReflected(n, v, l, f0, roughness, widen, fresnel);
        sent += color * result * (diffuse * (1.0 - fresnel) + specular);
    }
    return sent;
}

// Whether nothing the field holds stands between a and b, clearance kept clear at either end for
// the surfaces a and b lie near.
public bool seesThrough<V : IVolume>(V field, SceneFieldInfo info, float3 a, float3 b, float clearance)
{
    float3 toward = b - a;
    float length = length(toward);
    return length <= clearance * 2.0 || traceField(field, info, a, toward / length, clearance, length - clearance) < 0.0;
}

// The light a color gives the eye, by Rec. 709's weights.
public float luminance(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// The light the glow lights send a surface at p facing n, irradiance, each that reaches p by as
// much of it as p sees, by glowLightSeen's one march to its middle, as a probe's ray's hit reads
// them, or with halves by glowLightShown's marches to its faces' halves, as a pixel reads the
// lights it keeps, since the one march, its cone as wide as the light, lets more of a lamp past a
// wall half as high as it than the floor behind the wall sees. The marches are the cost, so the
// brightest at p, as many as `marches`, four at most, are kept with their light as the lights are
// read and only they are marched each. The fainter ones are gathered by their way from p into as
// many groups, a quarter of the surface's plane each, every group's light summed and shadowed by
// glowLightSeen's one march to its brightest's middle, at a pixel too, so a point lit by more
// lights than are marched takes them all for one march more a group. One way through for every
// count, the lights read and the kept ones marched in loops kept from unrolling, so a shader holds
// one march and one closed form of it, since a second way for few lights would stand in each of the
// model pass's two shadings of a reflection's hit and lengthen its compile for every app. A light
// gives nothing to its own surface, which a hit finds within half a cell of its box (glowLightOn).
// Where the field does not hold p, every light unhidden. This is the model pass's at a pixel, each
// light in closed form or by its pieces, which meet with no step on the floor.
public float3 glowLightsAt<V : IVolume>(V field, SceneFieldInfo info, GiLights lights, float3 p, float3 n, int marches, bool halves)
{
    float3 unhidden;
    return glowLightsFrom<V, false, FieldShadows>(field, info, lights, p, n, marches, halves, float3(0.0), FieldShadows(), unhidden);
}

// The share of the glow lights' light at p facing n that what stands between lets through, each
// color's its own, or -1 where the lights send p none. The lights are kept as a pixel's are, and
// how much of each p sees is found through shadows where they give it and otherwise by the marches
// to its faces' halves. The share changes only where a shadow falls and the light itself at every
// point, so a pixel takes the share of the points around it and works its light out at its own
// place (glowLightsUnhidden).
public float3 glowLightsShare<V : IVolume, Shadows : IHitShadows>(V field, SceneFieldInfo info, GiLights lights, float3 p, float3 n, Shadows shadows)
{
    float3 unhidden;
    float3 lit = glowLightsFrom<V, false, Shadows>(field, info, lights, p, n, 4, true, float3(0.0), shadows, unhidden);
    return luminance(unhidden) > 1e-9 ? lit / max(unhidden, 1e-9) : float3(-2.0);
}

// The light the glow lights send a surface at p facing n with nothing between, irradiance, each in
// closed form, which glowLightsShare gives the share of.
public float3 glowLightsUnhidden(SceneFieldInfo info, GiLights lights, float3 p, float3 n)
{
    if (any(p < lights.glowCounts.yzw) || any(p > lights.glowHigh.xyz))
        return float3(0.0);
    int count = min(int(lights.glowCounts.x), MostGlowLights);
    float margin = max(fieldCell(info, p), 0.0) * 0.5;
    float3 unhidden = float3(0.0);
    [loop]
    for (int i = 0; i < count; i++)
    {
        float faded = glowLightFade(lights.glows[i], p, n, lights.glowSeen[i >> 2][i & 3]);
        if (faded > 0.0)
            unhidden += glowLightIrradiance(lights.glows[i], p, n, margin) * faded;
    }
    return unhidden;
}

// The same at a probe's ray's hit, the ray along `way`, a light the ray passed through right before
// it met the field giving the hit none of its light (glowLightPassed). A hit within a cell of a
// light's box takes the light as its mean over a square a cell wide about it (glowLightBeside),
// since one probe's ray meets the patch a light thinner than a cell lights beside it and the next
// probe's misses it. Taken at a cell's distance from the box instead, the hit would lose the
// strip's light on its own wall, which is light the wall receives. A hit's way of none takes none
// of that. At a hit, a light farther than eight of its box's half diagonals takes each face it
// lights the hit from as one point (glowLightFaces), where the pieces are up to twelve, since every
// probe's ray takes every light at its hit. Its rough form is the model pass's scale for a share,
// not a value, so a hit does not take it. A hit finds how much it sees of a light's middle alone,
// through shadows where they give it and otherwise by one march, as a probe's ray's hit reads it,
// and takes no halves.
public float3 glowLightsAt<V : IVolume, Shadows : IHitShadows>(V field, SceneFieldInfo info, GiLights lights, float3 p, float3 n, int marches,
    float3 way, Shadows shadows)
{
    float3 unhidden;
    return glowLightsFrom<V, true, Shadows>(field, info, lights, p, n, marches, false, way, shadows, unhidden);
}

// The glow lights' light at p for glowLightsAt, at a probe's ray's hit where Hit says, the far
// ones by one point a face, and in unhidden the same light with nothing between. How much of each
// kept one p sees is found through shadows where they give it and otherwise by a march, at a hit to
// its middle. Hit is a parameter of the function's type rather than a value, so the marches to a
// face's halves are compiled only into a pixel's form and a hit's points and faces only into a
// hit's, since each place a ray's hit is lit holds a copy of the hit's form.
float3 glowLightsFrom<V : IVolume, let Hit : bool, Shadows : IHitShadows>(V field, SceneFieldInfo info, GiLights lights, float3 p, float3 n,
    int marches, bool halves, float3 way, Shadows shadows, out float3 unhidden)
{
    unhidden = float3(0.0);
    // A point past every light's reach takes none of their light, found before the loop over them,
    // which would otherwise run at each pixel of a far surface.
    if (any(p < lights.glowCounts.yzw) || any(p > lights.glowHigh.xyz))
        return float3(0.0);
    int count = min(int(lights.glowCounts.x), MostGlowLights);
    float cell = fieldCell(info, p);
    float margin = max(cell, 0.0) * 0.5;
    // The lights marched each in the first four places and the groups of the rest in the last
    // four, each with its light and its brightest light's.
    float3 kept[8] = { float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0) };
    float bright[8] = { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 };
    int which[8] = { -1, -1, -1, -1, -1, -1, -1, -1 };
    int most = min(marches, 4);
    float3 tangent = normalize(abs(n.y) < 0.9 ? cross(n, float3(0.0, 1.0, 0.0)) : cross(n, float3(1.0, 0.0, 0.0)));
    float3 bitangent = cross(n, tangent);
    // At a hit, each light taken as one point (glowLightPoint), kept so where it gives under a 32nd
    // of the largest such point of the lights before it, and otherwise taken by its own form. A hit
    // in a cave lit by many lamps takes many lights, the brightest few of them most of its light,
    // so the many faint ones take one point each in place of up to three for their faces. Measured
    // against the largest so far, a light kept as a point gives under a 32nd of the largest of all,
    // and a light read before the largest takes its own form at worst, a second pass to find the
    // largest first costing more than the points save.
    float largest = 0.0;
    [loop]
    for (int i = 0; i < count; i++)
    {
        GlowLight light = lights.glows[i];
        float faded = glowLightFade(light, p, n, Hit ? light.middleAndReach.w : lights.glowSeen[i >> 2][i & 3]);
        if (faded <= 0.0 || (dot(way, way) > 0.0 && glowLightPassed(light, p, way, 2.0 * margin)))
            continue;
        float3 arrived;
        float3 point = Hit ? glowLightPoint(light, p, n, margin) * faded : float3(0.0);
        float pointed = luminance(point);
        largest = max(largest, pointed);
        if (Hit && pointed * 32.0 <= largest && lights.counts.w < 0.5)
            arrived = point;
        else if (dot(way, way) > 0.0 && cell > 0.0 && glowLightDistance(light, p) < cell)
            arrived = glowLightBeside(light, p, n, cell) * faded;
        else if (Hit && glowLightFar(light, p))
            arrived = glowLightFaces(light, p, n, margin) * faded;
        else
            arrived = glowLightIrradiance(light, p, n, margin) * faded;
        unhidden += arrived;
        float b = luminance(arrived);
        int one = i;
        [unroll]
        for (int k = 0; k < 4; k++)
            if (k < most && b > bright[k])
            {
                float3 movedLight = kept[k];
                float movedBright = bright[k];
                int movedOne = which[k];
                kept[k] = arrived;
                bright[k] = b;
                which[k] = one;
                arrived = movedLight;
                b = movedBright;
                one = movedOne;
            }
        // The light no place keeps, into the group of its way from p across the surface's plane,
        // as many groups as places, which its brightest light stands for in the march.
        if (one >= 0 && b > 0.0)
        {
            float3 toward = lights.glows[clamp(one, 0, MostGlowLights - 1)].middleAndReach.xyz - p;
            int g = most >= 4 ? (dot(toward, tangent) > 0.0 ? 1 : 0) + (dot(toward, bitangent) > 0.0 ? 2 : 0)
                : most >= 2 ? (dot(toward, tangent) > 0.0 ? 1 : 0) : 0;
            kept[4 + g] += arrived;
            if (b > bright[4 + g])
            {
                bright[4 + g] = b;
                which[4 + g] = one;
            }
        }
    }
    if (cell <= 0.0)
        return unhidden;
    // The marched lights' light before shadow, the pixel's glow light by which glowLightShown
    // weighs a half of a kept light's face.
    float marched = 0.0;
    [unroll]
    for (int k = 0; k < 8; k++)
        if ((k & 3) < most && which[k] >= 0)
            marched += luminance(kept[k]);
    float3 sum = float3(0.0);
    [loop]
    for (int k = 0; k < 8; k++)
        if ((k & 3) < most && which[k] >= 0)
        {
            GlowLight light = lights.glows[clamp(which[k], 0, MostGlowLights - 1)];
            float seen = shadows.glowSeen(light, p, n, cell);
            if (seen < 0.0)
                seen = !Hit && halves && k < 4 ? glowLightShown(field, info, light, p, n, cell, luminance(kept[k]) / max(marched, 1e-20))
                    : glowLightSeen(field, info, light, p, n, cell, n);
            sum += kept[k] * seen;
        }
    return sum;
}

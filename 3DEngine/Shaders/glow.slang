// The small emissive surfaces global illumination carries as lights of their own, each a box in
// the world, the light one sends a point in closed form, and the marches through the field that say
// how much of it a point sees, which gi.slang sums (GlowLights.cs). Its loops are kept from
// unrolling, since unrolled, with each of the model pass's calls of them inlined apart, they
// lengthen the model pass's compile for every app.
module glow;

import scenefield;

// How many of the small emissive surfaces global illumination carries as lights at most, those
// that send the most about the eye (GlowLights.Most, which a test holds to this). The sizes below
// follow from it.
public static const int MostGlowLights = 64;

// The uint4s of a bit a place of which places hold the light the frame before had there, ahead of
// the lights (GiLights.glowKept, GlowPlaces.Kept).
public static const int GlowKeptVectors = (MostGlowLights + 127) / 128;

// The bytes ahead of the glow lights, the count and the box about their reach, then those bits
// (GlowLights.Head).
public static const int GlowLightsHead = 32 + GlowKeptVectors * 16;

// A small emissive surface, carried through global illumination as a light of its own rather
// than by the rays that meet it, since few of the split's rays meet a small one and those that do
// take it for a whole way's worth of the sky, and a floor's rays meet a lamp lying on it only at
// a graze (GlowLights.cs).
public struct GlowLight
{
    // xyz: the middle of the box around it. w: how far its light reaches, past which it gives none.
    public float4 middleAndReach;
    // xyz: half the box's side along each of the box's own axes, in the world. w: its length.
    public float4 halfX;
    public float4 halfY;
    public float4 halfZ;
    // rgb: its surface's emission, linear. w: its mesh's surface over that of the faces of its box
    // that emit, which their light is scaled by, as a ball emits from half its box's, below 2, and
    // twice the faces that emit above it, a bit a face, as glowShare and glowFaces read them.
    public float4 glowAndShare;
};

// A glow light's surface over that of its box's faces that emit.
public float glowShare(GlowLight light)
{
    float w = light.glowAndShare.w;
    return w - 2.0 * floor(w * 0.5);
}

// Which faces of a glow light's box emit, a bit a face, two an axis of halfX, halfY and halfZ, the
// side the axis points to the higher, every face where the light names none, as a block showing
// all six does. A block showing its top and one side emits from those alone.
public uint glowFaces(GlowLight light)
{
    uint faces = uint(floor(light.glowAndShare.w * 0.5));
    return faces == 0u ? 63u : faces;
}

// The arc from a to b, both of length one, times the way the plane through them faces, over two
// pi, one edge's term of Lambert's sum for the light a polygon sends a point, by a rational fit
// of the arc over two pi times its sine, which keeps the short edges of a far square that acos
// loses near 1.
float3 edgeIntegral(float3 a, float3 b)
{
    float x = dot(a, b);
    float y = abs(x);
    float u = 0.8543985 + (0.4965155 + 0.0145206 * y) * y;
    float v = 3.4175940 + (4.1616724 + y) * y;
    float ratio = u / v;
    float arcOverSine = x > 0.0 ? ratio : 0.5 * rsqrt(max(1.0 - x * x, 1e-7)) - ratio;
    return cross(a, b) * arcOverSine;
}

// The light reaching a point x facing n from a square that emits one unit of light, its middle
// c and its half sides u and v, of the part of it above x's plane, by Lambert's sum over the edges
// of that part, the square clipped where it crosses the plane.
float squareIrradiance(float3 x, float3 n, float3 c, float3 u, float3 v)
{
    float3 corners[4] = { c + u + v - x, c - u + v - x, c - u - v - x, c + u - v - x };
    float3 kept[5];
    int count = 0;
    [loop]
    for (int i = 0; i < 4; i++)
    {
        float3 a = corners[i], b = corners[(i + 1) & 3];
        float above = dot(a, n), next = dot(b, n);
        if (above >= 0.0 && count < 5)
            kept[count++] = a;
        if ((above >= 0.0) != (next >= 0.0) && count < 5)
            kept[count++] = a + (b - a) * (above / (above - next));
    }
    if (count < 3)
        return 0.0;
    float3 sum = float3(0.0);
    [loop]
    for (int i = 0; i < count; i++)
    {
        float3 a = kept[i], b = kept[(i + 1) % count];
        if (dot(a, a) > 1e-12 && dot(b, b) > 1e-12)
            sum += edgeIntegral(normalize(a), normalize(b));
    }
    return 3.14159265358979 * abs(dot(sum, n));
}

// The light reaching a point x facing n from a glow light, unhidden, the light from each face of
// its box that x lies before, three at most, in closed form within four of the box's half
// diagonals, and past them each face's as points, its area by the two cosines over the square of
// its distance, which there come near the closed form at a fraction of its cost. None where x lies
// on the light's own surface, as glowLightOn finds it within margin.
public float3 glowLightIrradiance(GlowLight light, float3 x, float3 n, float margin)
{
    if (glowLightOn(light, x, n, margin))
        return float3(0.0);
    float3 middle = light.middleAndReach.xyz;
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    float3 offset = x - middle;
    bool near = glowLightClose(light, x);
    uint faces = glowFaces(light);
    float sum = 0.0;
    [loop]
    for (int k = 0; k < 3; k++)
    {
        float3 h = halves[k].xyz;
        float side = dot(offset, h);
        float squared = halves[k].w * halves[k].w;
        if (squared < 1e-12 || abs(side) <= squared || (faces & (1u << uint(2 * k + (side > 0.0 ? 1 : 0)))) == 0u)
            continue;
        float3 face = middle + (side > 0.0 ? h : -h);
        float4 u = halves[(k + 1) % 3], v = halves[(k + 2) % 3];
        if (near)
            sum += squareIrradiance(x, n, face, u.xyz, v.xyz);
        else
        {
            // The face cut along its longer side into pieces about as long as its shorter, four at
            // most, or a face about square into quarters, each a point at its middle, since a long
            // face taken whole as one point, as an emissive rod's side, stands off the closed form
            // at four half diagonals and leaves a step in the floor's light where the forms meet.
            // Unrolled with the count kept, so no loop nests in the faces' loop.
            bool longer = u.w >= v.w;
            float3 along = longer ? u.xyz : v.xyz, across = longer ? v.xyz : u.xyz;
            int pieces = clamp(int(max(u.w, v.w) / max(min(u.w, v.w), 1e-6) + 0.5), 1, 4);
            int points = pieces == 1 ? 4 : pieces;
            float area = 4.0 * u.w * v.w / float(points);
            [unroll]
            for (int piece = 0; piece < 4; piece++)
                if (piece < points)
                {
                    float3 at = pieces == 1
                        ? face + along * ((piece & 1) != 0 ? 0.5 : -0.5) + across * ((piece & 2) != 0 ? 0.5 : -0.5)
                        : face + along * ((2.0 * float(piece) + 1.0) / float(pieces) - 1.0);
                    float3 toward = at - x;
                    float distance2 = dot(toward, toward);
                    float3 way = toward * rsqrt(distance2);
                    sum += area * abs(dot(way, h)) / halves[k].w * max(dot(way, n), 0.0) / distance2;
                }
        }
    }
    return light.glowAndShare.rgb * (sum * glowShare(light));
}

// Whether x lies within four of a glow light's box's half diagonals of its middle, where its light
// is taken in closed form, past which its faces are taken as points (glowLightIrradiance).
public bool glowLightClose(GlowLight light, float3 x)
{
    float3 offset = x - light.middleAndReach.xyz;
    return dot(offset, offset) < 16.0 * (light.halfX.w * light.halfX.w + light.halfY.w * light.halfY.w + light.halfZ.w * light.halfZ.w);
}

// Whether x lies past eight of a glow light's box's half diagonals of its middle, where a probe's
// ray's hit takes each face as one point (glowLightFaces, glowLightsAt).
public bool glowLightFar(GlowLight light, float3 x)
{
    float3 offset = x - light.middleAndReach.xyz;
    return dot(offset, offset) >= 64.0 * (light.halfX.w * light.halfX.w + light.halfY.w * light.halfY.w + light.halfZ.w * light.halfZ.w);
}

// The light reaching x facing n from a glow light, unhidden, each face of its box that x lies
// before and that emits taken as one point at its middle, its area by the two cosines over the
// square of its distance, as glowLightIrradiance's pieces are, one piece a face. None where x lies
// on the light's own surface.
public float3 glowLightFaces(GlowLight light, float3 x, float3 n, float margin)
{
    if (glowLightOn(light, x, n, margin))
        return float3(0.0);
    float3 middle = light.middleAndReach.xyz;
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    float3 offset = x - middle;
    uint faces = glowFaces(light);
    float sum = 0.0;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float3 h = halves[k].xyz;
        float side = dot(offset, h);
        float squared = halves[k].w * halves[k].w;
        if (squared < 1e-12 || abs(side) <= squared || (faces & (1u << uint(2 * k + (side > 0.0 ? 1 : 0)))) == 0u)
            continue;
        float3 toward = middle + (side > 0.0 ? h : -h) - x;
        float distance2 = dot(toward, toward);
        float3 way = toward * rsqrt(distance2);
        float area = 4.0 * halves[(k + 1) % 3].w * halves[(k + 2) % 3].w;
        sum += area * abs(dot(way, h)) / halves[k].w * max(dot(way, n), 0.0) / distance2;
    }
    return light.glowAndShare.rgb * (sum * glowShare(light));
}

// The light reaching x facing n from a glow light, unhidden, by glowLightFaces' formula with one
// distance and one way for every face, its box's middle's, each face that x lies before and that
// emits by its area, the cosine at the face and the cosine at x toward the face's own middle, since
// a light standing on the surface x lies on lights it at a grazing angle, which the middle, lower
// than the top face, would halve. A probe's ray's hit takes the lights that give it little this
// way (glowLightsAt). None where x lies on the light's own surface.
public float3 glowLightPoint(GlowLight light, float3 x, float3 n, float margin)
{
    if (glowLightOn(light, x, n, margin))
        return float3(0.0);
    float3 middle = light.middleAndReach.xyz;
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    float3 toward = middle - x;
    float distance2 = max(dot(toward, toward), 1e-12);
    float inverse = rsqrt(distance2);
    uint faces = glowFaces(light);
    float sum = 0.0;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float3 h = halves[k].xyz;
        float side = -dot(toward, h);
        float squared = halves[k].w * halves[k].w;
        if (squared < 1e-12 || abs(side) <= squared || (faces & (1u << uint(2 * k + (side > 0.0 ? 1 : 0)))) == 0u)
            continue;
        float3 face = toward + (side > 0.0 ? h : -h);
        sum += 4.0 * halves[(k + 1) % 3].w * halves[(k + 2) % 3].w * abs(dot(toward, h)) / halves[k].w * max(dot(face, n), 0.0);
    }
    return light.glowAndShare.rgb * (sum * inverse * inverse / distance2 * glowShare(light));
}

// The light a glow light within a cell of p sends it facing n, unhidden, its mean over a square a
// cell wide about p on its plane, at the middles of the square's four quarters, since a light
// thinner than a cell lights what stands against it within a few hundredths of a unit of its box, a
// patch one point meets and the next misses. None where p lies on the light's own surface.
public float3 glowLightBeside(GlowLight light, float3 p, float3 n, float cell)
{
    float margin = cell * 0.5;
    if (glowLightOn(light, p, n, margin))
        return float3(0.0);
    float3 along = normalize(abs(n.y) < 0.9 ? cross(n, float3(0.0, 1.0, 0.0)) : cross(n, float3(1.0, 0.0, 0.0)));
    float3 across = cross(n, along);
    float q = cell * 0.25;
    return (glowLightIrradiance(light, p + (along + across) * q, n, margin) + glowLightIrradiance(light, p + (along - across) * q, n, margin)
        + glowLightIrradiance(light, p - (along + across) * q, n, margin) + glowLightIrradiance(light, p - (along - across) * q, n, margin)) * 0.25;
}

// How far along the way from `from` its line enters a glow light's box, 0 where it starts inside.
public float glowLightEntry(GlowLight light, float3 from, float3 way)
{
    float3 offset = from - light.middleAndReach.xyz;
    float3 halves[3] = { light.halfX.xyz, light.halfY.xyz, light.halfZ.xyz };
    float enter = 0.0, leave = 1e6;
    [loop]
    for (int k = 0; k < 3; k++)
    {
        float squared = max(dot(halves[k], halves[k]), 1e-12);
        float at = dot(offset, halves[k]) / squared, speed = dot(way, halves[k]) / squared;
        if (abs(speed) < 1e-8)
            continue;
        float a = (-1.0 - at) / speed, b = (1.0 - at) / speed;
        enter = max(enter, min(a, b));
        leave = min(leave, max(a, b));
    }
    return enter <= leave ? enter : 0.0;
}

// How much of a glow light's light reaches a surface at p facing n by its reach, fading to none at
// it, or 0 where it lies past its reach or behind the surface.
public float glowLightFade(GlowLight light, float3 p, float3 n) { return glowLightFade(light, p, n, light.middleAndReach.w); }

// The same by a reach of the caller's, as a pixel takes a light no further than it can be seen.
public float glowLightFade(GlowLight light, float3 p, float3 n, float reach)
{
    float3 toward = light.middleAndReach.xyz - p;
    float distance2 = dot(toward, toward);
    if (distance2 >= reach * reach || dot(toward, n) <= -light.halfX.w - light.halfY.w - light.halfZ.w)
        return 0.0;
    float edge = saturate(1.0 - pow(distance2 / (reach * reach), 2.0));
    return edge * edge;
}

// Whether p, facing n, lies on a glow light's own surface, within margin of its box with n leading
// out of it, so that a step of margin along n moves p away from the box by half the step or more. A
// ray's hit on the light lies anywhere within a fraction of a cell of the box, inside or out, and
// the field's normal tilts near its edges, so part of a face rises above the hit's plane and lights
// it, and a hit a little outside the faces would reflect the block's own light onto the floor
// around it. A floor beside the box, n along the box's side, is not on it.
public bool glowLightOn(GlowLight light, float3 p, float3 n, float margin)
{
    float at = glowLightDistance(light, p);
    return at < margin && glowLightDistance(light, p + n * margin) >= at + margin * 0.5;
}

// Whether a ray along `way` that met the field at p passed through a glow light's box within
// `within` before it, as a ray passes a light thinner than a cell, which the field holds about its
// middle, and meets the wall behind it, where the light reaches it from no distance. The light
// reaches every surface as a light of its own (GlowLights), counted at the surface, and a ray that
// went on through it would count it again, so such a hit takes none of that light. Otherwise a ray
// through a thin strip meets the wall close behind it and brings the probes beside the strip far
// more of its light than they see. Leaving out instead any light whose box lies within half a cell
// behind a hit also takes the light around the strip from rays that never passed it.
public bool glowLightPassed(GlowLight light, float3 p, float3 way, float within)
{
    float3 offset = p - light.middleAndReach.xyz;
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    float enter = 0.0, leave = within;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float side = halves[k].w;
        float3 axis = halves[k].xyz / max(side, 1e-6);
        float o = dot(offset, axis), d = -dot(way, axis);
        if (abs(d) < 1e-6)
        {
            if (abs(o) > side)
                return false;
            continue;
        }
        float t0 = (-side - o) / d, t1 = (side - o) / d;
        enter = max(enter, min(t0, t1));
        leave = min(leave, max(t0, t1));
    }
    return enter <= leave;
}

// How far q lies from a glow light's box, 0 inside it.
public float glowLightDistance(GlowLight light, float3 q)
{
    float3 offset = q - light.middleAndReach.xyz;
    float3 beyond = float3(
        max(abs(dot(offset, light.halfX.xyz)) / max(light.halfX.w, 1e-6) - light.halfX.w, 0.0),
        max(abs(dot(offset, light.halfY.xyz)) / max(light.halfY.w, 1e-6) - light.halfY.w, 0.0),
        max(abs(dot(offset, light.halfZ.xyz)) / max(light.halfZ.w, 1e-6) - light.halfZ.w, 0.0));
    return length(beyond);
}

// The faces of a glow light that emit toward q, a bit a face as glowFaces numbers them, those whose
// plane q lies outside of, or every face where every face emits or q lies before none that does.
uint glowFacesToward(GlowLight light, float3 q)
{
    uint faces = glowFaces(light);
    if (faces == 63u)
        return 63u;
    float3 offset = q - light.middleAndReach.xyz;
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    uint toward = 0u;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float squared = halves[k].w * halves[k].w;
        float side = dot(offset, halves[k].xyz);
        uint bit = 1u << uint(2 * k + (side > 0.0 ? 1 : 0));
        if (squared >= 1e-12 && abs(side) > squared && (faces & bit) != 0u)
            toward |= bit;
    }
    return toward == 0u ? 63u : toward;
}

// Half the width along the unit `across` of the faces of a glow light given (glowFacesToward), the
// box's support where every face is given, and otherwise half the span the given faces cover
// together, each face as wide along `across` as its own two axes reach.
float glowLightAcross(GlowLight light, float3 across, uint faces)
{
    float3 along = float3(dot(across, light.halfX.xyz), dot(across, light.halfY.xyz), dot(across, light.halfZ.xyz));
    float3 spans = abs(along);
    float whole = spans.x + spans.y + spans.z;
    if (faces == 63u)
        return whole;
    float low = 1e20, high = -1e20;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        [unroll]
        for (int s = 0; s < 2; s++)
        {
            if ((faces & (1u << uint(2 * k + s))) == 0u)
                continue;
            float middle = s == 1 ? along[k] : -along[k];
            float span = whole - spans[k];
            low = min(low, middle - span);
            high = max(high, middle + span);
        }
    }
    return high > low ? (high - low) * 0.5 : whole;
}

// How much of a glow light's point `target` a surface at p facing n, in cells of `cell`, sees past
// what the field holds between, from 0 to 1, by a march through the field from `lift` cells off the
// surface toward the target, stopping a cell short of it, at each step the way's clearance from the
// nearest surface against the cone of half-width `radius` at the target seen from p, so a block
// that covers half the cone takes half the light and a shadow's edge is as soft as what is seen is
// wide and as near the block lies to the light, as a distance field gives a penumbra. Taken as hit
// or miss, the shadows have no soft edge and follow the field's cells. A surface counts only where
// it lies nearer than the plane p lies on and the light's own box, which the field holds as it
// holds any mesh. Counted, the box's own faces a cell from the march's end, where the cone is
// nearly as wide as the box, take a share of the light that comes and goes with where the last step
// falls, and the floor's light around a lamp falls in dark rings. Between two steps the way's
// nearest pass is found as a sphere tracer's is, from the two distances, so the share does not step
// with them. Inside a surface the share is half and less by how far under its edge the way passes,
// read by stepping out along `leave`, p's normal at a surface, since the distance to its nearest
// face reads no deeper than half a thin wall and lets light through one. That is read once, after
// the march, at the step that lay deepest inside, since read at each step, a loop inside the
// march's own, it lost the device where the rays of global illumination met a closed room's walls
// with a lamp inside, an MMU fault through the constant cache with no read out of range. The cone
// is kept within the step's height over p's plane, below which glowLightIrradiance cuts the box's
// light. Where nothing stands nearer, or the field does not hold p, all of it.
float glowMarch<V : IVolume>(V field, SceneFieldInfo info, GlowLight light, float3 p, float3 n, float cell, float3 target, float radius, float lift,
    float3 leave)
{
    float3 from = p + n * (cell * lift);
    float3 toward = target - from;
    float total = max(length(toward), 1e-6);
    float3 way = toward / total;
    float end = total - cell;
    // The faces whose width across the way the cone takes where no radius is given.
    uint shown = radius < 0.0 ? glowFacesToward(light, from) : 63u;
    float seen = 1.0;
    float before = 1e20;
    float t = cell * 0.5;
    // The step that lay deepest inside a surface, its point, cascade and cone.
    float deepest = 0.0;
    float3 deepAt = float3(0.0);
    int deepIn = 0;
    float deepCone = 1.0;
    [loop]
    for (int i = 0; i < 64 && t < end; i++)
    {
        float3 q = from + way * t;
        float3 cells;
        int c = fieldCascadeCells(info, q, 1.0, cells);
        if (c < 0)
            break;
        float step = info.cascades[c].originAndCell.w;
        float d = fieldDistanceAtCells(field, info, c, cells);
        float height = dot(q - p, n);
        if (d < min(height, glowLightDistance(light, q)) - step * 0.5)
        {
            float y = d > 0.0 ? d * d / (2.0 * before) : 0.0;
            // A radius below zero, the march to the box's middle (glowLightSeen), takes the cone as
            // wide as the light across the way toward the surface the step passes, the support
            // along the field's slope there of the faces that emit toward the march's start
            // (glowLightAcross), 0.03 for a strip 0.06 thick toward the wall it is mounted on and
            // 0.5 for a cube a unit wide toward a face. A lamp set flush in a wall shows the march
            // its one open face, and the box's depth behind it, in the wall, widens the half
            // shadow past an edge on the lamp's side by as much again where the way runs steeply
            // up to it, reaching into the full shadow the reference finds. As wide as the box's mean
            // half side in every way, a march from a hit above or below a strip runs along its wall
            // within a cell and takes the wall, inside the cone, for something between, though the
            // wall stands behind the strip, and the strip's room reads too little of its light.
            // The slope is read by forward differences, three reads of the field, since central
            // differences' six bring the light no nearer its closed form.
            float wide = radius;
            if (wide < 0.0)
            {
                float e = step * 0.5;
                float3 slope = float3(fieldDistanceIn(field, info, c, q + float3(e, 0, 0)), fieldDistanceIn(field, info, c, q + float3(0, e, 0)),
                    fieldDistanceIn(field, info, c, q + float3(0, 0, e))) - d;
                float3 across = slope - way * dot(slope, way);
                float acrossLength = length(across);
                across = acrossLength > 1e-4 ? across / acrossLength : slope;
                wide = glowLightAcross(light, across, shown);
            }
            float cone = max(min(wide * max(t - y, 0.0) / total, height), step * 0.25);
            // Outside a surface, the share is half and more by how far the way passes from it.
            if (d > 0.0)
                seen = min(seen, saturate(0.5 + 0.5 * sqrt(max(d * d - y * y, 0.0)) / cone));
            else
            {
                // Inside one, the way out along p's normal is no shorter than the way to the
                // nearest face, so the share is at most what that gives, and a march into a wall
                // thicker than the cone ends there rather than running on to the light, as it does
                // with the depth read after the march alone. It ends by its own condition, `t` set
                // to its end, since left by a break there the march loses the device, as a loop
                // nested in it does.
                seen = min(seen, saturate(0.5 + 0.5 * d / cone));
                if (seen <= 0.0)
                    t = end;
                else if (d < deepest)
                {
                    deepest = d;
                    deepAt = q;
                    deepIn = c;
                    deepCone = cone;
                }
            }
        }
        before = max(d, 1e-4);
        t += max(d, step * 0.5);
    }
    // Inside one, half and less by how far under its edge the way passes, stepped out along `leave`
    // and, where the field's slope there leans across the way, across it toward the nearest
    // face, the nearer way out kept. Along p's normal alone, a march passing a little inside the
    // side of a block floating over the floor steps up through the whole block, and the floor under
    // it takes too little of the light. Each way out ends where it left the surface, the step that
    // overshot taken back by the distance read past it. Ended at the step's end, a way that grazes
    // an edge is at least half a cell under it, and a lamp's light past a pillar falls in teeth on
    // the wall behind where the steps cross the pillar's ends rather than rising smoothly.
    if (deepest < 0.0 && seen > 0.0)
    {
        float step = info.cascades[deepIn].originAndCell.w;
        float e = step * 0.5;
        float3 slope = float3(
            fieldDistanceIn(field, info, deepIn, deepAt + float3(e, 0, 0)) - fieldDistanceIn(field, info, deepIn, deepAt - float3(e, 0, 0)),
            fieldDistanceIn(field, info, deepIn, deepAt + float3(0, e, 0)) - fieldDistanceIn(field, info, deepIn, deepAt - float3(0, e, 0)),
            fieldDistanceIn(field, info, deepIn, deepAt + float3(0, 0, e)) - fieldDistanceIn(field, info, deepIn, deepAt - float3(0, 0, e)));
        float3 across = slope - way * dot(slope, way);
        float acrossLength = length(across);
        float3 aside = acrossLength > 0.5 * length(slope) && acrossLength > 1e-6 ? across / acrossLength : leave;
        float under = 0.0, beside = 0.0;
        bool outUnder = false, outBeside = false;
        [loop]
        for (int out = 0; out < 8 && !(outUnder && outBeside) && min(under, beside) < deepCone; out++)
        {
            if (!outUnder)
            {
                float inside = fieldDistanceIn(field, info, deepIn, deepAt + leave * under);
                if (inside >= 0.0)
                {
                    outUnder = true;
                    under = max(under - inside, 0.0);
                }
                else
                    under += max(-inside, step * 0.5);
            }
            if (!outBeside)
            {
                float inside = fieldDistanceIn(field, info, deepIn, deepAt + aside * beside);
                if (inside >= 0.0)
                {
                    outBeside = true;
                    beside = max(beside - inside, 0.0);
                }
                else
                    beside += max(-inside, step * 0.5);
            }
        }
        seen = min(seen, saturate(0.5 - 0.5 * min(under, beside) / deepCone));
    }
    return seen;
}

// Where one march to a glow light from `from` aims: the middle of its box where every face emits,
// and otherwise the middle of the emitting face `from` lies before and faces most squarely, so a
// lamp set into a wall, whose box's middle lies behind the wall's face, is marched to through the
// face it shows and not through the wall beside it. The box's middle where `from` lies before no
// emitting face.
public float3 glowLightAimed(GlowLight light, float3 from)
{
    float3 middle = light.middleAndReach.xyz;
    uint faces = glowFaces(light);
    if (faces == 63u)
        return middle;
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    float3 offset = from - middle;
    float3 aimed = middle;
    float squarest = 0.0;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float squared = halves[k].w * halves[k].w;
        float side = dot(offset, halves[k].xyz);
        if (squared < 1e-12 || abs(side) <= squared || (faces & (1u << uint(2 * k + (side > 0.0 ? 1 : 0)))) == 0u)
            continue;
        float3 face = middle + (side > 0.0 ? halves[k].xyz : -halves[k].xyz);
        // The cosine between the face's normal and the way from its middle to `from`.
        float facing = (abs(side) - squared) / (halves[k].w * max(length(from - face), 1e-6));
        if (facing > squarest)
        {
            squarest = facing;
            aimed = face;
        }
    }
    return aimed;
}

// How much of a glow light a surface at p facing n, in cells of `cell`, sees, from 0 to 1: one
// march from half a cell off the surface to the middle of its box, or of the emitting face it faces
// most squarely where not every face emits (glowLightAimed), the cone as wide as its faces that
// emit toward p across the way toward each surface the march passes (glowMarch), which a probe's
// ray's hit takes, the light that bounces on asking less than the shadows near the eye. Where the
// field does not hold p, all of it. A march that ends up inside a surface steps out of it along
// `leave`, n at a surface.
public float glowLightSeen<V : IVolume>(V field, SceneFieldInfo info, GlowLight light, float3 p, float3 n, float cell, float3 leave)
{
    if (cell <= 0.0)
        return 1.0;
    float3 from = p + n * (cell * 0.5);
    float3 toward = glowLightAimed(light, from) - from;
    float total = max(length(toward), 1e-6);
    float entry = glowLightEntry(light, from, toward / total);
    if (entry <= cell * 2.0)
        return 1.0;
    float seen = glowMarch(field, info, light, p, n, cell, from + toward / total * entry, -1.0, 0.5, leave);
    return lerp(1.0, seen, fieldHold(info, p));
}

// The least share of a pixel's glow light before shadow that a half of a kept light's face gives
// for glowLightShown to march it.
static const float GlowHalfLeast = 0.005;

// The face of a glow light's box on axis k that p lies before, where it emits, halved across its
// axis that rises most from p's surface, as its middle, that axis, the cone of each half and the
// light each half gives p. False where p lies before neither face on k or the face does not emit.
bool glowFaceHalves(GlowLight light, uint faces, float3 p, float3 n, int k, out float3 face, out float3 rise,
    out float radius, out float2 given)
{
    float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
    float3 h = halves[k].xyz;
    float side = dot(p - light.middleAndReach.xyz, h);
    float squared = halves[k].w * halves[k].w;
    face = float3(0.0);
    rise = float3(0.0);
    radius = 0.0;
    given = float2(0.0);
    if (squared < 1e-12 || abs(side) <= squared || (faces & (1u << uint(2 * k + (side > 0.0 ? 1 : 0)))) == 0u)
        return false;
    face = light.middleAndReach.xyz + (side > 0.0 ? h : -h);
    float4 u = halves[(k + 1) % 3], v = halves[(k + 2) % 3];
    // The face's axis that rises most from p's surface is halved, the other kept whole, and the
    // longer where neither rises more, as from a floor under a level face. Halved along the
    // first, a row of three lamps under a ceiling, one light of a face three units long, is
    // marched to two points on its middle line, and a block floating under the middle lamp
    // hides the whole row from the floor beneath all three, which the end lamps light.
    float riseU = abs(dot(u.xyz, n)) * v.w, riseV = abs(dot(v.xyz, n)) * u.w;
    bool alongU = abs(riseU - riseV) > 0.05 * u.w * v.w ? riseU > riseV : u.w >= v.w;
    rise = alongU ? u.xyz : v.xyz;
    radius = (alongU ? u.w : v.w) * 0.5;
    [unroll]
    for (int half = 0; half < 2; half++)
    {
        float3 toward = face + rise * (half == 0 ? 0.5 : -0.5) - p;
        float distance2 = max(dot(toward, toward), 1e-8);
        float3 way = toward * rsqrt(distance2);
        // Each half by its own light as a point, its area by the two cosines over the square of
        // its distance. Weighed by the box's half size along the face's normal in place of the
        // face's area, as for a cube the two are alike, a light of four blocks two by two weighs
        // the face a pillar beside it hides at a quarter of its due against the face it leaves
        // open, and a wall past the pillar takes too much of the light.
        given[half] = abs(dot(way, h)) / halves[k].w * u.w * v.w * max(dot(way, n), 0.0) / distance2;
    }
    return true;
}

// How much of a glow light's light a surface at p facing n, in cells of `cell`, sees, from 0 to 1,
// which a pixel takes, by each face of its box that emits and p lies before, two or three, halved
// across the face's axis that rises most from p's surface, and a march from a tenth of a cell off
// the surface to the middle of each half, the cone the half's own rise, each half's share by its
// own light at p. Past a wall half as high as a lamp beside it the floor sees the lamp's side
// hidden and then its upper half from two units out, where one march to the box's middle, level
// with the wall's top, finds the lamp hidden from the whole floor past the wall, and marches from a
// cell and a half off see over the wall where the floor does not. A half that gives less than
// GlowHalfLeast of the pixel's glow light before shadow, of which the light gives `weight`, takes
// no march, and the light's halves that are marched stand for it, the brightest half always
// marched. Such halves, a face seen nearly edge on or the faces of a light far fainter at p than
// the brightest, carry little of the pixel's light and a large share of its steps.
public float glowLightShown<V : IVolume>(V field, SceneFieldInfo info, GlowLight light, float3 p, float3 n, float cell,
    float weight)
{
    if (cell <= 0.0)
        return 1.0;
    uint faces = glowFaces(light);
    // The halves' light summed first, for the least a marched half gives. Unrolled, as the loop
    // that marches, so each axis's halves and the bit of each of its faces are read at an index
    // the compiler knows.
    float total = 0.0, brightest = 0.0;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float3 face, rise;
        float radius;
        float2 given;
        if (glowFaceHalves(light, faces, p, n, k, face, rise, radius, given))
        {
            total += given.x + given.y;
            brightest = max(brightest, max(given.x, given.y));
        }
    }
    float least = min(total * GlowHalfLeast / max(weight, 1e-6), brightest);
    float lit = 0.0, seen = 0.0;
    [unroll]
    for (int k = 0; k < 3; k++)
    {
        float3 face, rise;
        float radius;
        float2 given;
        if (!glowFaceHalves(light, faces, p, n, k, face, rise, radius, given))
            continue;
        [loop]
        for (int half = 0; half < 2; half++)
        {
            if (given[half] <= 0.0 || given[half] < least)
                continue;
            lit += given[half];
            seen += given[half] * glowMarch(field, info, light, p, n, cell, face + rise * (half == 0 ? 0.5 : -0.5), radius, 0.1, n);
        }
    }
    return lit > 0.0 ? lerp(1.0, seen / lit, fieldHold(info, p)) : 1.0;
}

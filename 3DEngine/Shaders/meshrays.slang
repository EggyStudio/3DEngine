// The window's meshes as the device's ray tracing holds them, which gi_split.slang traces the
// split cascades' rays through at the top quality where the device traces rays, and how a ray
// meets them.
module meshrays;

import color;
import gi;

#if defined(RAY_QUERY)
// Where the device traces rays, the window's meshes as its ray tracing sees them, each copy's color
// and where its mesh's corners lie, and every mesh's corners in its own space with their colors,
// which the split's rays are traced through at the top quality in place of the field
// (lightset.slang).
[[vk::binding(18, 0)]]
RaytracingAccelerationStructure rayScene;

public struct RaySurface
{
    // The part of its faces its texture's alpha leaves standing in a (RayInstance.Cover).
    float4 color;
    float4 emission;
    uint4 corners;
};

[[vk::binding(19, 0)]]
StructuredBuffer<RaySurface> raySurfaces;

[[vk::binding(20, 0)]]
StructuredBuffer<float4> rayCorners;

// The mask of the copies that stand solid, which the split's rays meet, the blended ones held apart
// for the path traced reference alone (GpuRayScenes.SolidMask), as the field leaves them out.
static const uint SolidMask = 0x01u;

// A corner's color, linear, as the model pass brings a vertex's color in.
public float3 meshCornerColor(float4 corner)
{
    uint bits = asuint(corner.w);
    return srgbToLinear(float3(float(bits & 255u), float((bits >> 8) & 255u), float((bits >> 16) & 255u)) / 255.0);
}

// The share of its start a later stretch of a ray begins early by. The end of one stretch and the
// start of the next are rounded apart, and a face between them would be met by neither. The two
// lie over each other by this much instead, which does no harm, since a face met in the stretch
// before ends the ray.
static const float StretchLap = 1e-5;

// How far a ray from origin along way goes before it meets one of the window's meshes, from start
// to end along it, with that face's normal turned toward the ray, its color as the copy's color
// times its corners' and the copy's emission in glow, or below zero where it meets none. Every
// stretch of a ray takes the ray's own origin, so all of them measure a face alike.
public float meshHit(float3 origin, float3 way, float start, float end, out float3 n, out float3 color, out float2 gloss,
    out float3 glow)
{
    float3 outward;
    return meshHitFrom(origin, way, start * (1.0 - StretchLap), end, n, color, gloss, glow, outward);
}

// The nearest face a ray from a seen point's start along way meets within reach, as meshHit gives
// it, but a face the ray leaves through whose plane lies less than band behind origin, as the face
// the point lies on does where the start falls under a float's precision. Such a face is read as no
// hit and the trace taken on past it, up to three times. A face the ray goes into is met wherever
// it lies, as a ray a bent normal sends into the point's own face meets that face, and own says
// whether its plane lies less than band before origin, as the point's own face's does.
public float meshLeaving(float3 origin, float3 way, float band, float reach, out float3 n, out float3 color, out float2 gloss,
    out float3 glow, out bool own)
{
    own = false;
    float from = 0.0;
    for (uint faces = 0u; faces < 4u; faces++)
    {
        float3 outward;
        float t = meshHitFrom(origin, way, from, reach, n, color, gloss, glow, outward);
        if (t < 0.0)
            return -1.0;
        float leaving = dot(way, outward);
        if (leaving <= 0.0 || t * leaving >= band)
        {
            own = t * abs(leaving) < band;
            return t;
        }
        from = t + 1e-4 * band;
    }
    return -1.0;
}

// The nearest face a ray from origin along way meets from tMin to reach, as meshHit gives it, with
// the face's winding's way out, of unit length, in outward.
float meshHitFrom(float3 origin, float3 way, float tMin, float reach, out float3 n, out float3 color, out float2 gloss,
    out float3 glow, out float3 outward)
{
    gloss = float2(0.5, 0.0);
    n = float3(0.0, 1.0, 0.0);
    color = float3(0.0);
    glow = float3(0.0);
    outward = n;
    RayQuery<RAY_FLAG_FORCE_OPAQUE> query;
    RayDesc ray;
    ray.Origin = origin;
    ray.Direction = way;
    ray.TMin = tMin;
    ray.TMax = reach;
    query.TraceRayInline(rayScene, RAY_FLAG_NONE, SolidMask, ray);
    query.Proceed();
    if (query.CommittedStatus() != COMMITTED_TRIANGLE_HIT)
        return -1.0;
    RaySurface surface = raySurfaces[query.CommittedInstanceID()];
    gloss = meshGloss(query.CommittedInstanceID());
    glow = surface.emission.rgb;
    uint corner = surface.corners.x + query.CommittedPrimitiveIndex() * 3u;
    float3 a = rayCorners[corner].xyz, b = rayCorners[corner + 1u].xyz, c = rayCorners[corner + 2u].xyz;
    outward = normalize(mul(cross(b - a, c - a), (float3x3)query.CommittedWorldToObject3x4()));
    n = dot(outward, way) > 0.0 ? -outward : outward;
    float2 between = query.CommittedTriangleBarycentrics();
    color = surface.color.rgb * (meshCornerColor(rayCorners[corner]) * (1.0 - between.x - between.y)
        + meshCornerColor(rayCorners[corner + 1u]) * between.x + meshCornerColor(rayCorners[corner + 2u]) * between.y);
    return query.CommittedRayT();
}

// A face of a copy as its corners lie in the world, its winding's way out, from the copy's
// first corner and the face's index and the transform back to the copy's own space.
public float3 meshFaceOut(uint copy, uint face, float3x4 worldToObject)
{
    uint corner = raySurfaces[copy].corners.x + face * 3u;
    float3 a = rayCorners[corner].xyz, b = rayCorners[corner + 1u].xyz, c = rayCorners[corner + 2u].xyz;
    return mul(cross(b - a, c - a), (float3x3)worldToObject);
}

// A copy's roughness and metallic share, as the reference lights it by (GpuRayScene).
public float2 meshGloss(uint copy)
{
    return saturate(float2(asfloat(raySurfaces[copy].corners.y), asfloat(raySurfaces[copy].corners.z)));
}

// The nearest face a ray from origin along way meets from tMin to reach but those it leaves a copy
// that lets light through by, as gi_reference.slang's nearestEntered, its copy, its normal turned
// toward the ray and its color, or below zero where it meets none.
public float meshEntered(float3 origin, float3 way, float tMin, float reach, out uint copy, out float3 n, out float3 color)
{
    copy = 0u;
    n = float3(0.0, 1.0, 0.0);
    color = float3(0.0);
    RayQuery<RAY_FLAG_FORCE_NON_OPAQUE> query;
    RayDesc ray;
    ray.Origin = origin;
    ray.Direction = way;
    ray.TMin = tMin;
    ray.TMax = reach;
    query.TraceRayInline(rayScene, RAY_FLAG_NONE, SolidMask, ray);
    while (query.Proceed())
    {
        uint met = query.CandidateInstanceID();
        if (asfloat(raySurfaces[met].corners.w) > 0.0
            && dot(meshFaceOut(met, query.CandidatePrimitiveIndex(), query.CandidateWorldToObject3x4()), way) > 0.0)
            continue;
        query.CommitNonOpaqueTriangleHit();
    }
    if (query.CommittedStatus() != COMMITTED_TRIANGLE_HIT)
        return -1.0;
    copy = query.CommittedInstanceID();
    RaySurface surface = raySurfaces[copy];
    uint corner = surface.corners.x + query.CommittedPrimitiveIndex() * 3u;
    n = normalize(meshFaceOut(copy, query.CommittedPrimitiveIndex(), query.CommittedWorldToObject3x4()));
    if (dot(n, way) > 0.0)
        n = -n;
    float2 between = query.CommittedTriangleBarycentrics();
    color = surface.color.rgb * (meshCornerColor(rayCorners[corner]) * (1.0 - between.x - between.y)
        + meshCornerColor(rayCorners[corner + 1u]) * between.x + meshCornerColor(rayCorners[corner + 2u]) * between.y);
    return query.CommittedRayT();
}

// How far a ray that entered a copy letting light through at t runs inside it, to the nearest of
// the faces it leaves the copy by or of another copy's faces within 256 units, or 0 where it leaves
// by none, as past a sheet, which has no depth, as gi_reference.slang's depthInside.
public float meshDepthInside(float3 origin, float3 way, float t, uint copy)
{
    RayQuery<RAY_FLAG_FORCE_NON_OPAQUE> query;
    RayDesc ray;
    ray.Origin = origin;
    ray.Direction = way;
    ray.TMin = t + 1e-4;
    ray.TMax = t + 256.0;
    query.TraceRayInline(rayScene, RAY_FLAG_NONE, SolidMask, ray);
    float leaves = 1e30, other = 1e30;
    while (query.Proceed())
    {
        uint met = query.CandidateInstanceID();
        float at = query.CandidateTriangleRayT();
        if (met != copy)
            other = min(other, at);
        else if (dot(meshFaceOut(met, query.CandidatePrimitiveIndex(), query.CandidateWorldToObject3x4()), way) > 0.0)
            leaves = min(leaves, at);
    }
    return leaves < 1e30 ? min(leaves, other) - t : 0.0;
}

// The share of the light a copy lets through a unit of its depth, 0 for a solid one.
public float meshPassing(uint copy)
{
    return min(asfloat(raySurfaces[copy].corners.w), 1.0);
}

// 1 where a ray from `from` along `way` meets none of the window's solid meshes within `end`, and 0
// where it meets one.
public float meshReached(float3 from, float3 way, float end)
{
    RayQuery<RAY_FLAG_FORCE_OPAQUE | RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH> query;
    RayDesc ray;
    ray.Origin = from;
    ray.Direction = way;
    ray.TMin = 0.0;
    ray.TMax = end;
    query.TraceRayInline(rayScene, RAY_FLAG_NONE, SolidMask, ray);
    query.Proceed();
    return query.CommittedStatus() == COMMITTED_TRIANGLE_HIT ? 0.0 : 1.0;
}

// The levels the 32 rays to a glow light end at (meshPassed), by the rays' numbers and in
// sixteenths, four bits each from the lowest. Of each four rays one lies in each quarter from 0
// to 1, of each eight one in each eighth and of each sixteen one in each sixteenth, in the order
// found to lean least on the places the rays go to, so a card passes its part of the light of a
// lamp's near side as of its far one and of a lamp half hidden as of a whole one.
static const uint4 glowLevels = uint4(0xc791a4f3u, 0x286d0e5bu, 0x3f4a960cu, 0xb5e2d178u);

// The light a ray from `from` along `way` brings past the window's solid meshes within `end`, 1
// for the whole of it and 0 for none. A copy its texture's alpha cuts out lets through the part
// of its faces cut away, whichever of its texels the ray passes, so leaves painted on cards let
// the light between them through. The ray ends where the parts of the cards it met come together
// under `least`, a level of its own, so rays whose levels lie evenly from 0 to 1 bring that part
// of the light between them, and none passes a whole crown to bring next to nothing.
float meshPassed(float3 from, float3 way, float end, float least)
{
    RayQuery<RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH> query;
    RayDesc ray;
    ray.Origin = from;
    ray.Direction = way;
    ray.TMin = 0.0;
    ray.TMax = end;
    query.TraceRayInline(rayScene, RAY_FLAG_NONE, SolidMask, ray);
    float passed = 1.0;
    while (query.Proceed())
    {
        passed *= 1.0 - raySurfaces[query.CandidateInstanceID()].color.a;
        if (passed <= least)
            query.CommitNonOpaqueTriangleHit();
    }
    return query.CommittedStatus() == COMMITTED_TRIANGLE_HIT ? 0.0 : 1.0;
}

// The shadows found through the device's rays, each a ray from the point a thousandth of a unit off
// its face. The sun reaches the point where its ray toward the sun meets none of the window's
// meshes, so a face that lies closer under another than a cell of the field takes that face's
// shadow. A glow light is seen whole where its ray toward the middle of the light's box, or of the
// emitting face the point faces most squarely (glowLightAimed), meets none of the meshes before the
// box, and not at all where it meets one. The ray ends a cell short of the box, at least a
// thousandth of a unit, where the field's march ends, since the light's own faces lie on the box
// and the fixture that holds a light, as a lamp's holder and cap about its bulb, stands within the
// last cell before it, where a ray aimed at the light's middle meets it from much of the room. A
// point within two cells of the box sees it whole, as the field's march has it. The field's march
// weighs the light by how much of a cone as wide as the light passes what stands between, in up to
// 64 steps of the field, where the ray is one query of the meshes.
public struct MeshShadows : IHitShadows
{
    public float sunReached(GiLights lights, float3 p, float3 n, float cell)
    {
        return meshReached(p + n * 1e-3, lights.sunDirection.xyz, 1e5);
    }

    public float glowSeen(GlowLight light, float3 p, float3 n, float cell)
    {
        float3 from = p + n * 1e-3;
        float3 toward = glowLightAimed(light, from) - from;
        float3 way = toward / max(length(toward), 1e-6);
        float entry = glowLightEntry(light, from, way);
        return entry <= cell * 2.0 ? 1.0 : meshReached(from, way, entry - max(cell, 1e-3));
    }
}

// What a place on the face across axis k of a glow light's box gives a point of a surface that lies
// `offset` from the box's middle, but for the light's glow. The way from the point to the place is
// the root of `distance2` long and rises `rise` over the surface.
float glowPlaceGives(float4 halves[3], int k, float3 offset, float rise, float distance2)
{
    float across = abs(dot(offset, halves[k].xyz)) / halves[k].w - halves[k].w;
    return halves[(k + 1) % 3].w * halves[(k + 2) % 3].w * across * rise / max(distance2 * distance2, 1e-12);
}

// The shadows a point the eye sees takes through the device's rays, a glow light's by rays to
// places on the faces of its box that emit toward the point, so a wide light's shadow has a soft
// edge. A face takes rays by what its middle gives the point and each ray counts by what its
// place gives, so the share let through is one of the light in closed form (glowLightIrradiance).
// The places are drawn in toward the faces' middles by the share of the box its mesh emits from,
// so a round bulb is not seen past a bar by its box's corners and a block keeps its whole faces.
// Each ray ends a thousandth of a unit short of its place, so the bars of a lantern close about
// its bulb shade the room, and passes a leaf's card by the part of it cut away (meshPassed).
// Eight rays go to a light within eight of its box's half diagonals and four to one past them,
// seen small and its shadow's edge narrow (glowLightFar). The places turn by the texel, so the
// square of two texels whose mean a pixel reads (glowGathered in windowgather.slang) holds four
// times as many, dealt evenly over the faces laid side by side by the first two dimensions of
// Sobol's sequence. They are the same in every frame, so a still view holds still.
public struct GlowPointShadows : IHitShadows
{
    public uint2 texel;

    public float sunReached(GiLights lights, float3 p, float3 n, float cell)
    {
        return meshReached(p + n * 1e-3, lights.sunDirection.xyz, 1e5);
    }

    public float glowSeen(GlowLight light, float3 p, float3 n, float cell)
    {
        float3 from = p + n * 1e-3;
        float3 offset = from - light.middleAndReach.xyz;
        float4 halves[3] = { light.halfX, light.halfY, light.halfZ };
        uint faces = glowFaces(light);
        // The way to the middle of the face of each axis on the point's side, and what it gives. A
        // middle low over the surface or under it counts as a tenth up, for the rest of the face
        // may rise higher.
        float3 middles[3] = { float3(0.0), float3(0.0), float3(0.0) };
        float gives[3] = { 0.0, 0.0, 0.0 };
        [unroll]
        for (int k = 0; k < 3; k++)
        {
            float side = dot(offset, halves[k].xyz), squared = halves[k].w * halves[k].w;
            if (squared < 1e-12 || abs(side) <= squared || (faces & (1u << uint(2 * k + (side > 0.0 ? 1 : 0)))) == 0u)
                continue;
            middles[k] = (side > 0.0 ? halves[k].xyz : -halves[k].xyz) - offset;
            float distance2 = dot(middles[k], middles[k]);
            gives[k] = glowPlaceGives(halves, k, offset, max(dot(middles[k], n), 0.1 * sqrt(distance2)), distance2);
        }
        float total = gives[0] + gives[1] + gives[2], drawn = sqrt(saturate(glowShare(light)));
        uint rays = glowLightFar(light, p) ? 4u : 8u;
        uint first = rays * ((texel.x & 1u) + 2u * (texel.y & 1u));
        float given = 0.0, seen = 0.0;
        [loop]
        for (uint i = first; i < first + rays; i++)
        {
            uint second = 0u;
            [unroll]
            for (uint bit = 0u, turned = 0x80000000u; bit < 5u; bit++, turned ^= turned >> 1u)
                if (((i >> bit) & 1u) != 0u)
                    second ^= turned;
            float2 at = float2(float(reversebits(i) >> 8u), float(second >> 8u)) / 16777216.0 + 0.125 / float(rays);
            float along = at.x * total;
            int k = 0;
            [unroll]
            for (int j = 0; j < 2; j++)
                if (k == j && along >= gives[j])
                {
                    along -= gives[j];
                    k = j + 1;
                }
            if (gives[k] <= 0.0)
                continue;
            float3 toward = middles[k] + drawn * ((2.0 * along / gives[k] - 1.0) * halves[(k + 1) % 3].xyz + (2.0 * at.y - 1.0) * halves[(k + 2) % 3].xyz);
            float distance2 = max(dot(toward, toward), 1e-12), rise = dot(toward, n);
            if (rise <= 0.0)
                continue;
            float weight = glowPlaceGives(halves, k, offset, rise, distance2) / gives[k], distance = sqrt(distance2);
            float level = (float((glowLevels[i >> 3u] >> (4u * (i & 7u))) & 15u) + (i < 16u ? 0.25 : 0.75)) / 16.0;
            given += weight;
            seen += weight * (distance <= 2e-3 ? 1.0 : meshPassed(from, toward / distance, distance - 1e-3, level));
        }
        return given > 0.0 ? seen / given : 1.0;
    }
}
#endif

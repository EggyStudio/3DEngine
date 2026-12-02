// The light each cell of the fog's volume scatters toward the eye, a thread a cell. The cell's
// middle is lit by the sun where its shadow map, as the window's shadow pass drew it this frame,
// shows the sun there, scattered toward the eye by Henyey and Greenstein's phase, and by the light
// from all around, the irradiance up and down of the world's probes around it that see it,
// averaged, or under the split cascades the light up and down of their finest probes about it,
// scattered alike every way.
// Written as the light times the fog's extinction there, beside that extinction, for
// fog_integrate.slang to sum from the eye.
import fog;
import scenefield;
import gi;
import probelight;
import gi_split_store;

[[vk::binding(0, 0)]] [format("rgba16f")]
RWTexture3D<float4> scattered;

// The sun's shadow map, read texel for texel.
[[vk::binding(1, 0)]]
Sampler2D sunShadow;

// The world's probes as the model pass reads them (bounced in lights.slang).
[[vk::binding(2, 0)]]
Sampler3D probeLight;

[[vk::binding(3, 0)]]
Sampler3D probeSky;

[[vk::binding(4, 0)]]
Sampler3D probeReach;

[[vk::binding(5, 0)]]
ConstantBuffer<SceneFieldInfo> field;

[[vk::binding(6, 0)]]
ConstantBuffer<FogUniforms> fog;

// The split cascades' store as the window's frame of them left it this frame, its uints, its
// probes' own light and their light merged from the cascades above (StoreLightHalves), read where
// fog.store.w asks.
[[vk::binding(7, 0)]]
RWStructuredBuffer<Atomic<uint>> storeUints;

[[vk::binding(8, 0)]]
RWStructuredBuffer<float4> storeOwn;

[[vk::binding(9, 0)]]
RWStructuredBuffer<float4> storeMerged;

// The share of the sun that reaches p, from the first of the sun's cascades that holds it, its
// depth and the eight around it compared as the probes' hits compare them (SunShadowMap in
// gi.slang), or all of it past the cascades.
float sunReaches(float3 p)
{
    int count = int(fog.sunMap.x);
    float texel = fog.sunMap.y;
    for (int c = 0; c < count; c++)
    {
        float4 clip = mul(fog.sunCascades[c], float4(p, 1.0));
        float3 q = clip.xyz / clip.w;
        if (any(abs(q.xy) > 0.995) || q.z > 1.0 || q.z < 0.0)
            continue;
        float2 uv = (q.xy * 0.5 + 0.5 + float2(c % 2, c / 2)) * 0.5;
        float shown = 0.0;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                shown += q.z - 0.0005 <= sunShadow.SampleLevel(uv + float2(x, y) * texel, 0.0).r ? 1.0 : 0.0;
        return shown / 9.0;
    }
    return 1.0;
}

// The light from all around a point in the air, the mean over the sphere of the irradiance up and
// down of the probes of cascade c around it that see it, by their reach toward the point itself,
// and none where no probe does. Read as a surface's light up and down is read (bouncedAt), the
// point would be taken three tenths of the probes' spacing up and down before the probes were
// judged, 2.4 units where they stand 8 apart, past a room's roof or floor, and weighed by how
// squarely they stood above or below it, so a sealed room's fog would scatter as much light as an
// open one's, the probes outside seeing the sky (VolumetricFogTests). Probes 8 apart see little of
// a small room, which probes 2 apart see from inside.
float3 airAt(float3 p, int c)
{
    float probes = fog.grid.w, spacing = fog.probes.x;
    int cascades = int(fog.probes.y);
    float4 oc = cascadeAt(field, c, cascades);
    float2 span = probeSpan(field, c, probes);
    float3 q = clamp((p - oc.xyz) / (oc.w * spacing) - 0.5, span.x, span.y);
    int3 base = int3(floor(q));
    float3 f = q - float3(base);
    float3 seenSum = float3(0.0);
    float seenWeights = 0.0, weights = 0.0;
    for (int corner = 0; corner < 8; corner++)
    {
        int3 offset = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        int3 at = min(base + offset, int3(int(probes) - 1));
        float3 lerps = lerp(1.0 - f, f, float3(offset));
        float4 up = probeLight.loadAt(int3(2 * int(probes) + at.x, at.y, c * int(probes) + at.z));
        float4 down = probeLight.loadAt(int3(3 * int(probes) + at.x, at.y, c * int(probes) + at.z));
        float3 moved;
        for (int axis = 0; axis < 3; axis++)
            moved[axis] = faceMove(probeLight.loadAt(int3(axis * 2 * int(probes) + at.x, at.y, c * int(probes) + at.z)).a);
        float valid = min(faceHolds(up.a), faceHolds(down.a));
        float3 probe = oc.xyz + (float3(at) + 0.5 + moved) * (oc.w * spacing);
        float weight = lerps.x * lerps.y * lerps.z * valid;
        float sees = probeSees(probeReach, p, float3(0.0), probe, at, c, probes, oc.w * spacing);
        seenSum += (up.rgb + down.rgb) * weight * sees;
        seenWeights += weight * sees;
        weights += weight;
    }
    return seenWeights > 1e-4 ? seenSum / seenWeights / (2.0 * 3.14159265) : float3(0.0);
}

// The light from all around a point in the air at p in the store's places under the split
// cascades, the mean of the light up and down of the finest probes about it, each weighed by the
// share its own rays let through toward the point (splitShareToward), and none where none of them
// stands. A probe's ways are read once for both sides, each side the mean of its merged light along
// the ways toward it by their cosines as splitFinestLight takes it, a way merged to none left out.
// A coarser probe's light starts past its interval, from past a wall near it, and would light a
// sealed room's fog with the light outside it, so the finest probes alone are read. They stand
// only near the points the views see and the points their rays meet, so air away from those
// surfaces takes none of the light from all around and scatters the sun's alone.
float3 splitAirAt(SplitStore shape, float3 p)
{
    StoreUints uints = { storeUints };
    StoreLightHalves light = { storeOwn, storeMerged, splitLightFirst(shape, shape.cascades) };
    float spacing = shape.spacing;
    float3 at = p / spacing;
    int3 base = int3(floor(at));
    float3 f = at - float3(base);
    float3 upSum = float3(0.0), downSum = float3(0.0);
    float upWeights = 0.0, downWeights = 0.0;
    for (int corner = 0; corner < 8; corner++)
    {
        int3 offset = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        float3 lerps = lerp(1.0 - f, f, float3(offset));
        float weight = lerps.x * lerps.y * lerps.z;
        uint entry = findSplitProbe(uints, shape, splitKey(0u, base + offset));
        if (weight <= 0.0 || entry == SplitNone)
            continue;
        weight *= splitShareToward(light, shape, entry, 0u, float3(base + offset) * spacing, p, SeeingSlack * spacing, 1.0);
        if (weight <= 0.0)
            continue;
        float3 up = float3(0.0), down = float3(0.0);
        float upFacing = 0.0, downFacing = 0.0;
        for (uint way = 0u; way < SplitBaseWays; way++)
        {
            float4 merged = light.lightAt(splitLightAt(shape, entry, way, true));
            float rise = splitWay(0u, way).y;
            if (merged.w < 0.0)
                continue;
            up += merged.xyz * max(rise, 0.0);
            upFacing += max(rise, 0.0);
            down += merged.xyz * max(-rise, 0.0);
            downFacing += max(-rise, 0.0);
        }
        if (upFacing > 0.0)
        {
            upSum += up / upFacing * weight;
            upWeights += weight;
        }
        if (downFacing > 0.0)
        {
            downSum += down / downFacing * weight;
            downWeights += weight;
        }
    }
    float standing = (upWeights > 0.0 ? 1.0 : 0.0) + (downWeights > 0.0 ? 1.0 : 0.0);
    float3 sides = (upWeights > 0.0 ? upSum / upWeights : float3(0.0)) + (downWeights > 0.0 ? downSum / downWeights : float3(0.0));
    return standing > 0.0 ? sides / standing : float3(0.0);
}

// Henyey and Greenstein's phase for light turned by an angle of cosine cosAngle, forward where g
// is above 0.
float phase(float g, float cosAngle)
{
    float g2 = g * g;
    return (1.0 - g2) / (4.0 * 3.14159265 * pow(max(1.0 + g2 - 2.0 * g * cosAngle, 1e-4), 1.5));
}

[shader("compute")]
[numthreads(4, 4, 4)]
void computeMain(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= uint(fog.grid.x) || id.y >= uint(fog.grid.y) || id.z >= FogSlices)
        return;
    float start = fog.eye.w, far = fog.density.w;
    float2 uv = (float2(id.xy) + 0.5) / fog.grid.xy / fog.probes.zw;
    float4 along = mul(fog.inverseViewProjection, float4(uv * 2.0 - 1.0, 0.5, 1.0));
    float3 way = normalize(along.xyz / along.w - fog.eye.xyz);
    float d = 0.5 * (sliceEdge(float(id.z), start, far) + sliceEdge(float(id.z) + 1.0, start, far));
    float3 p = fog.eye.xyz + way * d;
    float extinction = fog.density.x * exp(-max(p.y - fog.density.y, 0.0) * fog.density.z);
    if (!(extinction > 0.0))
    {
        scattered[id] = float4(0.0);
        return;
    }

    float3 light = float3(0.0);
    if (fog.toSun.w > 0.5)
        light += fog.sunColor.rgb * sunReaches(p) * phase(fog.sunColor.a, dot(way, fog.toSun.xyz));
    // The light from all around scattered alike every way is its mean over the sphere, the
    // irradiance up and down over two pi, or the mean of the light up and down of the split
    // cascades' finest probes, each the light toward a side over pi, where the store holds the
    // cell.
    float3 around = fog.ambient.rgb;
    if (fog.store.w > 0.5)
    {
        SplitStore shape = { uint(fog.store.x), fog.store.y, uint(fog.store.z) };
        SplitFrame at = { fog.storeEye.xyz, 0u };
        float3 q = p + fog.storeOrigin.xyz;
        if (splitHolds(at, shape, q))
            around = splitAirAt(shape, q);
    }
    else if (fog.ambient.a > 0.5)
    {
        int c = fieldCascade(field, p, 1.0, int(fog.probes.y));
        if (c >= 0 && c < int(fog.probes.y))
            around = airAt(p, c);
    }
    scattered[id] = float4((light + around) * extinction, extinction);
}

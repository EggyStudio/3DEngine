// The light swept through the field's cells, the RadianceCascades module's sweep (rc_sweep.slang)
// bound to the scene's field, its lights and the light from beyond the field. Each kernel is this
// file built with one name or none. SWEEP_WALLS and SWEEP_STOPS read which steps between the cells
// of the turn's cascade a surface stops, SWEEP_LAMPS works out the light the lamps bring straight
// to its cells, SWEEP_SEND the light its surfaces send and SWEEP_WAVE a wave of the light carried,
// and the plain build adds up what a pixel reads.
import scenefield;
import gi;
import probelight;
import rc_sweep;

struct SweepPush
{
    SweepPass pass;
    // How many places of the frame the lamps' light is worked again within, or below 0 for every
    // cell.
    int places;
};

struct SweepFrame
{
    // The least corner of each cascade counted in its cells from the world's origin, and as it lay
    // in the turn it had before.
    int4 corner[4];
    int4 before[4];
    // Where its light lies against the frame's origin, at the corner before where the first one's w
    // says that it moves in the next turn, and the width of a cell in w.
    float4 lies[4];
    // The places the lamps' light is worked again within, how far from each in w.
    float4 places[16];
};

[[vk::push_constant]]
ConstantBuffer<SweepPush> push;

[[vk::binding(0, 0)]]
Sampler3D sceneField;
[[vk::binding(1, 0)]]
ConstantBuffer<SceneFieldInfo> fieldInfo;
[[vk::binding(2, 0)]]
Texture3D<float4> fieldSecond;
[[vk::binding(3, 0)]]
RWStructuredBuffer<uint> stops;
[[vk::binding(4, 0)]]
RWStructuredBuffer<uint> sent;
[[vk::binding(5, 0)]]
RWStructuredBuffer<uint> passed;
[[vk::binding(6, 0)]]
RWStructuredBuffer<uint2> taken;
[[vk::binding(7, 0)]]
Sampler3D fieldAlbedo;
[[vk::binding(8, 0)]]
Sampler3D fieldGlow;
[[vk::binding(9, 0)]]
ConstantBuffer<GiLights> lights;
[[vk::binding(10, 0)]] [format("r32ui")]
Texture3D<uint> fieldFaces;
[[vk::binding(11, 0)]]
RWStructuredBuffer<Atomic<uint>> moved;
[[vk::binding(12, 0)]]
ConstantBuffer<SweepFrame> frame;
[[vk::binding(13, 0)]]
RWStructuredBuffer<uint> total;
// The light the lamps bring straight to each cell toward each of the six axes, and past those of
// every cell the light they bring to the surface beside it.
[[vk::binding(14, 0)]]
RWStructuredBuffer<uint> lampSums;
[[vk::binding(15, 0)]]
SamplerCube environment;

// Where a cell counted from its cascade's corner is kept, its place in the world wrapped at the
// cascade's side as the module keeps it (cellIndex).
int keptAt(int cascade, int3 cell)
{
    int size = push.pass.size;
    cell = (frame.corner[cascade].xyz + cell) & (size - 1);
    return ((cascade * size + cell.z) * size + cell.y) * size + cell.x;
}

// Where the light the lamps bring to the surface beside a cell lies in lampSums.
int besideAt(int at)
{
    int size = push.pass.size;
    return 6 * push.pass.cascades * size * size * size + at;
}

// The light from beyond the field along a way, the environment map's mean over about as wide a cone
// as one way of the sweep stands for, or the ambient lights' where there is no map.
float3 skyFrom(float3 toward)
{
    if (lights.sky.w <= 0.5)
        return lights.sky.rgb;
    uint width, height, levels;
    environment.GetDimensions(0, width, height, levels);
    // Four texels a face's side, 96 of them all around, as many as the ways.
    float lod = clamp(log2(float(width) / 4.0), 0.0, float(levels) - 1.0);
    return environment.SampleLevel(toward, lod).rgb * lights.sky.rgb;
}

struct SceneVolume : ISweepVolume
{
    uint stopsAt(int cell) { return stops[cell]; }
    void keepStops(int cell, uint bits) { stops[cell] = bits; }
    uint sentAt(int at) { return sent[at]; }
    void keepSent(int at, uint light) { sent[at] = light; }
    uint passedAt(int at) { return passed[at]; }
    void keepPassed(int at, uint light) { passed[at] = light; }
    uint2 takenAt(int at) { return taken[at]; }
    void keepTaken(int at, uint2 light) { taken[at] = light; }

    // With the light the lamps bring straight to the cell, which the sweep does not carry.
    uint totalAt(int at) { return total[at]; }
    void keepTotal(int at, uint light)
    {
        uint straight = lampSums[at];
        total[at] = straight == 0u ? light : packLight(lightOf(light) + lightOf(straight));
    }

    float3 entering(float3 way, int3 cell) { return skyFrom(-way); }
    uint movedAt(int cascade) { return moved[cascade].load(); }
    void keepMoved(int cascade, uint turn) { moved[cascade].store(turn); }
    int3 cornerOf(int cascade) { return frame.corner[cascade].xyz; }
    int3 cornerBefore(int cascade) { return frame.before[cascade].xyz; }
}

FieldOf<SheetVolume> fieldRead() { return FieldOf<SheetVolume>(SheetVolume(sceneField, fieldSecond), fieldInfo); }

// Each kernel has its threads in a group and what one of them does, a kernel over cells by the
// cell and one over a block of them by the block and the thread's place in the group.
#if defined(SWEEP_WALLS) || defined(SWEEP_STOPS)
static const int GroupX = 4, GroupY = 4, GroupZ = 4;

void run(int3 cell, int3 block, int lane)
{
    SceneVolume volume;
#if defined(SWEEP_WALLS)
    volume.keepStops(cellIndex(volume, push.pass, cell), sweepWalls(fieldRead(), push.pass, cell));
#else
    sweepStops(volume, push.pass, cell);
#endif
}
#elif defined(SWEEP_LAMPS)
static const int GroupX = 8, GroupY = 8, GroupZ = 8;

// Adds a share of the unhidden light a lamp sends x toward each of the six axes. Far from it the
// lamp is one point, asked once along the way to it and taken by each axis' cosine with that way,
// nearer it is taken by its faces, and within a cell by its mean over the cell's width.
void addLamp(GlowLight light, float3 x, float3 way, float cell, float share, inout float3 sums[6])
{
    if (share <= 0.0)
        return;
    bool beside = glowLightDistance(light, x) < cell, far = !beside && glowLightFar(light, x);
    float3 one = far ? glowLightPoint(light, x, way, 0.5 * cell) : float3(0.0);
    for (int f = 0; f < 6; f++)
    {
        float3 axis = float3(0.0);
        axis[f / 2] = (f & 1) != 0 ? -1.0 : 1.0;
        sums[f] += share * (far ? one * max(dot(way, axis), 0.0)
            : beside ? glowLightBeside(light, x, axis, cell) : glowLightIrradiance(light, x, axis, 0.5 * cell));
    }
}

// A way across the one given.
float3 acrossWay(float3 way)
{
    float3 leans = abs(way);
    float3 axis = leans.y <= max(leans.x, leans.z) ? float3(0, 1, 0) : float3(1, 0, 0);
    return normalize(axis - way * dot(axis, way));
}

// The light the lamps bring straight to a cell's middle, toward each of the six axes, each lamp
// with its shadow found through the field, for the cells that came in since the cascade's last turn
// and those within reach of a lamp that changed. The surface beside the cell stands nearer to a
// lamp or farther than the middle does, so the light it is lit by is worked out at its own point,
// with the shadow of the middle.
void run(int3 cell, int3 block, int lane)
{
    int cascade = push.pass.cascade;
    int3 been = cell + frame.corner[cascade].xyz - frame.before[cascade].xyz;
    float4 lies = frame.lies[cascade];
    float3 p = lies.xyz + (float3(cell) + 0.5) * lies.w;
    bool again = push.places < 0 || any(been < 0) || any(been >= push.pass.size);
    for (int i = 0; i < push.places && !again; i++)
        again = distance(p, frame.places[i].xyz) < frame.places[i].w;
    if (!again)
        return;
    int at = keptAt(cascade, cell);
    uint stopped = stops[at];
    bool sends = stopped != 0u && (stopped & SweepInside) == 0u;
    float3 normal = float3(0.0);
    float3 surface = sends ? surfaceBy(fieldRead(), cascade, cell, stopped, normal) : p;
    float3 sums[6] = { float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0) };
    float3 beside[6] = { float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0), float3(0.0) };
    int count = (stopped & SweepInside) != 0u ? 0 : min(int(lights.glowCounts.x), MostGlowLights);
    [loop]
    for (int i = 0; i < count; i++)
    {
        GlowLight light = lights.glows[i];
        float3 toward = light.middleAndReach.xyz - p;
        float3 way = toward * rsqrt(max(dot(toward, toward), 1e-12));
        float3 towardSurface = light.middleAndReach.xyz - surface;
        float3 waySurface = towardSurface * rsqrt(max(dot(towardSurface, towardSurface), 1e-12));
        float faded = glowLightFade(light, p, way), fadedSurface = sends ? glowLightFade(light, surface, waySurface) : 0.0;
        if (max(faded, fadedSurface) <= 0.0)
            continue;
        // The middle has no surface, so it faces the lamp, and a march inside a wall leaves it
        // across its way, since a step along the way leaves the wall through its thickness.
        float shadow = glowLightSeen(sceneField, fieldInfo, light, p, way, lies.w, acrossWay(way));
        if (shadow <= 0.0)
            continue;
        addLamp(light, p, way, lies.w, shadow * faded, sums);
        addLamp(light, surface, waySurface, lies.w, shadow * fadedSurface, beside);
    }
    float3x3 over = float3x3(beside[0], beside[2], beside[4]), under = float3x3(beside[1], beside[3], beside[5]);
    for (int f = 0; f < 6; f++)
        lampSums[6 * at + f] = packLight(sums[f]);
    lampSums[besideAt(at)] = packLight(sends ? lightOnFace(over, under, normal) : float3(0.0));
}
#else
static const int GroupX = 64, GroupY = 1, GroupZ = 1;

// The field's surfaces lit straight by the sun and the point and spot lights, with their glow less
// a carried emitter's, and by the lamps as SWEEP_LAMPS left their light at the surface beside the
// cell.
struct FieldSurfaces : ISweepSurfaces
{
    float3 ownLight(int cascade, int3 cell, float3 place, float3 normal, out float3 color)
    {
        float2 gloss;
        float3 paint = surfaceFacing(fieldFaces, fieldAlbedo, fieldInfo, place, normal, gloss);
        color = reflectedShare(paint, gloss, 1.0) * lights.counts.z;
        float3 lamps = lightOf(lampSums[besideAt(keptAt(cascade, cell))]);
        float3 diffuse = paint * (1.0 - gloss.y);
        return directReflected(sceneField, fieldInfo, lights, place, normal, normal, diffuse, lerp(float3(0.04), paint, gloss.y), gloss.x, 0.0, FieldShadows())
            + surfaceGlowUncarried(fieldGlow, fieldAlbedo, fieldInfo, place) + diffuse * lamps / Pi;
    }
}

groupshared float groupLight[SweepGroupLight];
groupshared float groupSums[SweepGroupSums];
groupshared uint groupValue;

struct ThreadLane : ISweepGroup
{
    int lane;
    int firstLane() { return lane; }
    int endLane() { return lane + 1; }
    void wait() { GroupMemoryBarrierWithGroupSync(); }
    uint agreed(uint value)
    {
        if (lane == 0)
            groupValue = value;
        GroupMemoryBarrierWithGroupSync();
        return workgroupUniformLoad(groupValue);
    }
    float3 lightAt(int at) { return float3(groupLight[3 * at], groupLight[3 * at + 1], groupLight[3 * at + 2]); }
    void keepLight(int at, float3 light)
    {
        groupLight[3 * at] = light.x;
        groupLight[3 * at + 1] = light.y;
        groupLight[3 * at + 2] = light.z;
    }
    float3 sumAt(int at) { return float3(groupSums[3 * at], groupSums[3 * at + 1], groupSums[3 * at + 2]); }
    void keepSum(int at, float3 light)
    {
        groupSums[3 * at] = light.x;
        groupSums[3 * at + 1] = light.y;
        groupSums[3 * at + 2] = light.z;
    }
}

void run(int3 cell, int3 block, int lane)
{
    SceneVolume volume;
    ThreadLane group = { lane };
#if defined(SWEEP_SEND)
    FieldSurfaces surfaces;
    sendLight(fieldRead(), surfaces, volume, group, push.pass, block);
#elif defined(SWEEP_WAVE)
    sweepBlock(volume, group, push.pass, block);
#else
    sumSets(volume, group, push.pass, block);
#endif
}
#endif

[shader("compute")]
[numthreads(GroupX, GroupY, GroupZ)]
void computeMain(uint3 cell : SV_DispatchThreadID, uint3 block : SV_GroupID, uint lane : SV_GroupIndex)
{
    run(int3(cell), int3(block), int(lane));
}

// The light the voxel store keeps, the passes of the RadianceCascades module's
// rc_voxel_light.slang over the window's depth (GpuVoxelLight), whose last but one gives each
// texel of the depth the light its surface takes and the share of the sky the way the eye's
// reflects sees, where the split cascades' gather writes them. Each pipeline is made for one pass
// by a constant, and a frame binds one set for all. A device takes time and memory for each
// pipeline by the size of the kernel it is made from, so the passes that trace a cell's rays,
// Cast and Shade, stand in the build with CELL_RAYS alone, those that choose the lamps of a cell,
// Renew, Choose and Take, in the one with CELL_LAMPS and the pixels' in the one with CELL_PIXELS,
// and the build without a name holds all the others.
import gi;
import facecode;
import rc_voxel_light;
import rc_voxel_walk;
import rc_voxel_copies;
import rc_probes;
import screenmarch;

// The pass, as the module's VoxelLightPass counts them.
[vk::constant_id(0)]
const uint lightPass = 0;

// Whether the passes read the copies of what moves, which the build with MOVING_COPIES does. It
// has two passes more, which lay the copies into their grids.
#ifdef MOVING_COPIES
static const bool CopiesStand = true;
#else
static const bool CopiesStand = false;
#endif
static const uint GridsEmptied = 23u, CopiesStood = 24u;

// The most levels a store has here.
static const uint MostLevels = 7u;

// A frame's numbers as C# lays them out (VoxelLightFrames), from which the module's own are made.
struct VoxelLightNumbers
{
    // xyz: the corner of each level's box in the world. w: the width of its cells.
    float4 levels[MostLevels];
    // The store's levels, the cells a box is wide, the regions it holds, and whether the turn is
    // the first of several (opens in the module's VoxelLightTurn).
    uint4 store;
    // xyz: the eye in the world. w: how wide a pixel is at a length of 1.
    float4 eye;
    // The way of depth 1 to the corner of the depth's first texel, and the steps from a texel to
    // the next to the right and down. w: the band, the part kept and the noises.
    float4 corner;
    float4 right;
    float4 down;
    // xyz: the way of depth 1 to the middle, along which a texel's depth is measured. w: 1 where
    // the screen's occlusion is bound.
    float4 ahead;
    // The depth's texels across and down, the frames before this one and whether a light or the
    // store changed.
    uint4 size;
    // The cells of the view and of the rays' ends, the table's slots less one and a frame's rays.
    uint4 shape;
    // The asks of a frame, those past which the eye has jumped, the frames after a jump that send
    // all the rays there is room for, and whether a copy moved in the turn.
    uint4 asks;
    // xy: how many texels wide a cell of the view and an end are at least.
    float4 widths;
    // The turn's frame, its boxes and what of the lights changed, 1 where the sun moved, 2 where
    // it came back to its place and 4 where a lamp did either. w: one more than the last lamp's
    // index.
    uint4 turn;
    // xyz: a box's low corner and its high one. w: the low one's margin and in the bits of the
    // high one's the copy whose places it holds (VoxelLightBox).
    float4 boxes[2u * VoxelLightBoxes];
    // The box about all of them, laid as each is.
    float4 about[2];
    // xyz: the way to the sun. w: 1 where there is one.
    float4 sunWay;
    float4 sunLight;
    // The copies, things and entries there is room for, and the rays of a frame that copies which
    // move may ask for.
    uint4 copies;
    // The lamps the model pass lights the pixels by itself, a bit each (VoxelLamps.Drawn).
    uint4 drawn[VoxelLamps / 128u];
    // The lamps' table, two rows each (voxelLampOf).
    float4 lamps[2u * VoxelLamps];
};
[[vk::binding(0, 0)]]
ConstantBuffer<VoxelLightNumbers> numbers;

// The store, which gi_voxel_fill.slang fills.
[[vk::binding(1, 0)]]
StructuredBuffer<uint> tops;

[[vk::binding(2, 0)]]
StructuredBuffer<uint> blocks;

[[vk::binding(3, 0)]]
StructuredBuffer<uint> bricks;

[[vk::binding(4, 0)]]
StructuredBuffer<uint> records;

// The light's cells, their links, what they send and are read by, the table they are found in and
// a frame's lists, which stand from frame to frame.
[[vk::binding(5, 0)]]
RWStructuredBuffer<Atomic<uint>> cells;

[[vk::binding(6, 0)]]
RWStructuredBuffer<Atomic<uint>> links;

[[vk::binding(7, 0)]]
RWStructuredBuffer<Atomic<uint>> light;

[[vk::binding(8, 0)]]
RWStructuredBuffer<Atomic<uint>> table;

[[vk::binding(9, 0)]]
RWStructuredBuffer<Atomic<uint>> lists;

[[vk::binding(10, 0)]]
ConstantBuffer<GiLights> lights;

[[vk::binding(11, 0)]]
SamplerCube environment;

[[vk::binding(12, 0)]]
Sampler2D depth;

// xyz: the normal a surface's normal map leaves it, where w is not 0. w: the way of its face and
// whether it is see-through (facecode).
[[vk::binding(13, 0)]]
Texture2D<float4> surfaceNormals;

// rgb: the light a texel's surface takes over pi, -1 where there is no surface or -2 where the
// store holds no cell of light for it. a: the texel's distance from the eye, below 0 for a
// see-through surface.
[[vk::binding(14, 0)]] [format("rgba16f")]
RWTexture2D<float4> gathered;

// r: the share of the sky the way the eye's reflects sees. gba: the surface's normal.
[[vk::binding(15, 0)]] [format("rgba8")]
RWTexture2D<float4> skies;

[[vk::binding(16, 0)]]
ConstantBuffer<ScreenView> view;

// What moves and where it stands (VoxelMovers), as the rays read it and as the passes that lay it
// into its grids write it.
[[vk::binding(17, 0)]]
StructuredBuffer<uint> movers;

[[vk::binding(18, 0)]]
RWStructuredBuffer<Atomic<uint>> moverGrids;

// How much of the light from all around the screen's occlusion lets through, in red, a texel for
// each of the depth's, or any image where the view has none.
[[vk::binding(19, 0)]]
Texture2D<float4> occlusion;

groupshared Atomic<uint> groupClaims[VoxelLookClaims];
groupshared uint groupNotes[VoxelLookNotes];

struct Read : IVoxelReads
{
    StructuredBuffer<uint> uints;

    uint load(uint index) { return uints[index]; }
};

struct Shared : IVoxelClaims
{
    RWStructuredBuffer<Atomic<uint>> uints;

    uint load(uint index) { return uints[index].load(); }
    void store(uint index, uint value) { uints[index].store(value); }
    uint add(uint index, uint value) { return uints[index].add(value); }
    void join(uint index, uint value) { uints[index].or(value); }
    void most(uint index, uint value) { uints[index].max(value); }
    void least(uint index, uint value) { uints[index].min(value); }
    uint put(uint index, uint value) { return uints[index].exchange(value); }
    uint swap(uint index, uint expected, uint desired) { return uints[index].compareExchange(expected, desired); }
};

struct GroupClaims : IVoxelClaims
{
    uint load(uint index) { return groupClaims[index].load(); }
    void store(uint index, uint value) { groupClaims[index].store(value); }
    uint add(uint index, uint value) { return groupClaims[index].add(value); }
    void join(uint index, uint value) { groupClaims[index].or(value); }
    void most(uint index, uint value) { groupClaims[index].max(value); }
    void least(uint index, uint value) { groupClaims[index].min(value); }
    uint put(uint index, uint value) { return groupClaims[index].exchange(value); }
    uint swap(uint index, uint expected, uint desired) { return groupClaims[index].compareExchange(expected, desired); }
};

struct GroupNotes : IVoxelWrites
{
    uint load(uint index) { return groupNotes[index]; }
    void store(uint index, uint value) { groupNotes[index] = value; }
};

Shared shares(RWStructuredBuffer<Atomic<uint>> uints)
{
    Shared all = { uints };
    return all;
}

struct Store : IVoxelStore
{
    uint levels() { return numbers.store.x; }
    int side() { return int(numbers.store.y); }

    VoxelLevel levelAt(uint level)
    {
        VoxelLevel l;
        l.corner = numbers.levels[level].xyz;
        l.cell = numbers.levels[level].w;
        l.top = level * numbers.store.z;
        return l;
    }

    uint topAt(uint index) { return tops[index]; }
    uint blockAt(uint index) { return blocks[index]; }
    uint brickAt(uint index) { return bricks[index]; }
    uint recordAt(uint index) { return records[index]; }
};

#ifdef MOVING_COPIES
VoxelCopyShape copyShapeOf()
{
    VoxelCopyShape shape;
    shape.copies = numbers.copies.x;
    shape.things = numbers.copies.y;
    shape.entries = numbers.copies.z;
    return shape;
}
Read copyReads()
{
    Read all = { movers };
    return all;
}

// The places of the store's levels and of the copies beside them.
struct Places : IVoxelPlaces
{
    Store store;

    uint levels() { return store.levels(); }
    int side() { return store.side(); }
    VoxelLevel levelAt(uint level) { return store.levelAt(level); }
    bool moves() { return true; }
    VoxelPose poseOf(uint copy) { return voxelPoseOf(copyShapeOf(), copyReads(), copy); }
};

// The rays through the store and the copies.
struct Rays : IVoxelRays
{
    Store store;

    VoxelMet met(float3 origin, float3 way, float to, float3 face, uint seed)
    {
        return walkVoxelsAndCopies(store, copyShapeOf(), copyReads(), origin, way, to, face, true, seed);
    }
};
#else
typealias Places = VoxelStill<Store>;
typealias Rays = VoxelStoreRays<Store>;
#endif

struct Lamps : IVoxelLamps
{
    VoxelLamp lampAt(uint index) { return voxelLampOf(numbers.lamps[2u * index], numbers.lamps[2u * index + 1u]); }
};

// The lamps as the pixels take their own light, which is none from those the model pass lights
// them by itself. The cells ask these as well, since what a surface sends on holds their light.
struct PixelsLamps : IVoxelLamps
{
    VoxelLamp lampAt(uint index)
    {
        VoxelLamp lamp = voxelLampOf(numbers.lamps[2u * index], numbers.lamps[2u * index + 1u]);
        if ((numbers.drawn[index >> 7][index >> 5 & 3u] >> (index & 31u) & 1u) != 0u)
            lamp.light = float3(0.0);
        return lamp;
    }
};

struct Boxes : IVoxelLightBoxes
{
    VoxelLightBox boxAt(uint index) { return boxOf(numbers.boxes[2u * index], numbers.boxes[2u * index + 1u]); }

    VoxelLightBox about() { return boxOf(numbers.about[0], numbers.about[1]); }

    VoxelLightBox boxOf(float4 low, float4 high)
    {
        VoxelLightBox box;
        box.low = low.xyz;
        box.high = high.xyz;
        box.margin = low.w;
        box.copy = CopiesStand ? asuint(high.w) : 0u;
        return box;
    }
};

// The sky as the split cascades' rays take it, its color or the environment map times it.
struct Sky : ISky
{
    float3 skyAlong(float3 way)
    {
        return lights.sky.w > 0.5 ? environment.SampleLevel(way, 0).rgb * lights.sky.rgb : lights.sky.rgb;
    }
};

float depthOf(int2 texel) { return depth.Load(int3(texel, 0)).r; }

// The way from the eye to the point a texel of the depth shows.
float3 fromEyeAt(int2 texel, float d)
{
    float2 uv = (float2(texel) + 0.5) / view.sizes.xy;
    float4 way = mul(view.inverseFromEye, float4(uv * 2.0 - 1.0, d, 1.0));
    return way.xyz / way.w;
}

// The normal of the surface a texel shows toward the eye by the depth's slope, from the nearer of
// the texels on either side along each axis, the one inside alone at the depth's edge.
float3 slopeAt(int2 texel, float3 fromEye)
{
    int2 last = int2(view.sizes.xy) - 1;
    int2 r = min(texel + int2(1, 0), last), l = max(texel - int2(1, 0), int2(0)), d = min(texel + int2(0, 1), last), u = max(texel - int2(0, 1), int2(0));
    float3 right = fromEyeAt(r, depthOf(r)) - fromEye, left = fromEye - fromEyeAt(l, depthOf(l));
    float3 down = fromEyeAt(d, depthOf(d)) - fromEye, up = fromEye - fromEyeAt(u, depthOf(u));
    float3 across = texel.x == last.x ? left : texel.x == 0 || dot(right, right) < dot(left, left) ? right : left;
    float3 along = texel.y == last.y ? up : texel.y == 0 || dot(down, down) < dot(up, up) ? down : up;
    float3 n = surfaceNormal(cross(across, along), -fromEye);
    return dot(n, -fromEye) < 0.0 ? -n : n;
}

// The normal a surface is lit by, its own where the model pass drew it and else the depth's.
float3 normalAt(int2 texel, float3 fromEye)
{
    float4 given = surfaceNormals.Load(int3(texel, 0));
    return isDrawn(given.w) ? normalize(given.xyz) : slopeAt(texel, fromEye);
}

#ifdef MOVING_COPIES
// The width of the finest cells that stand about a place.
float cellAbout(float3 p)
{
    uint level = 0u;
    while (level + 1u < numbers.store.x && (any(p < numbers.levels[level].xyz) || any(p > numbers.levels[level].xyz + numbers.levels[level].w * numbers.store.y)))
        level++;
    return numbers.levels[level].w;
}
#endif

// The window's depth as the light reads it, with the way of each texel's face and that of the
// normal it is shaded by.
struct WindowPicture : IVoxelPicture
{
    float depthAt(uint2 pixel)
    {
        float d = depthOf(int2(pixel));
        return d < 1.0 ? dot(fromEyeAt(int2(pixel), d), numbers.ahead.xyz) : 0.0;
    }

    uint waysAt(uint2 pixel)
    {
        uint way = voxelWayBits(normalAt(int2(pixel), fromEyeAt(int2(pixel), depthOf(int2(pixel)))));
        float held = surfaceNormals.Load(int3(int2(pixel), 0)).w;
        return way << 16 | (isDrawn(held) && !isSeeThrough(held) ? voxelWayBits(faceOfAlpha(held)) : way);
    }

    // The copy is told by what a short ray onto the pixel's face meets, half a cell to either
    // side of it, where a copy stands about the pixel.
    uint copyAt(uint2 pixel)
    {
#ifdef MOVING_COPIES
        int2 texel = int2(pixel);
        float3 fromEye = fromEyeAt(texel, depthOf(texel)), p = numbers.eye.xyz + fromEye;
        if (!voxelCopyAbout(copyShapeOf(), copyReads(), p))
            return 0u;
        float held = surfaceNormals.Load(int3(texel, 0)).w, near = 0.5 * cellAbout(p);
        float3 face = isDrawn(held) && !isSeeThrough(held) ? faceOfAlpha(held) : slopeAt(texel, fromEye);
        Store store;
        VoxelMet met = walkVoxelsAndCopies(store, copyShapeOf(), copyReads(), p + face * near, -face, 2.0 * near, face, false, 0u);
        return met.kind == VoxelMissed ? 0u : met.copy;
#else
        return 0u;
#endif
    }
};

VoxelLightShape shapeOf()
{
    VoxelLightShape shape;
    shape.view = numbers.shape.x;
    shape.ends = numbers.shape.y;
    shape.slots = numbers.shape.z;
    shape.rays = numbers.shape.w;
    shape.asks = numbers.asks.x;
    return shape;
}

VoxelLightFrame frameOf()
{
    VoxelLightFrame frame;
    frame.eye = numbers.eye.xyz;
    frame.pixel = numbers.eye.w;
    frame.corner = numbers.corner.xyz;
    frame.right = numbers.right.xyz;
    frame.down = numbers.down.xyz;
    frame.size = numbers.size.xy;
    frame.number = numbers.size.z;
    frame.changed = numbers.size.w != 0u;
    frame.sun = numbers.sunWay.w > 0.0;
    frame.sunWay = numbers.sunWay.xyz;
    frame.sunLight = numbers.sunLight.xyz;
    frame.cellPixels = numbers.widths.x;
    frame.endPixels = numbers.widths.y;
    frame.band = numbers.corner.w;
    frame.kept = numbers.right.w;
    frame.noises = numbers.down.w;
    frame.jumpAsks = numbers.asks.y;
    frame.jumpFrames = numbers.asks.z;
    frame.movingRays = CopiesStand ? numbers.copies.w : 0u;
    frame.lamps = numbers.turn.w;
    frame.pixelLamps = true;
    frame.slope = false;
    frame.draw = 0u;
    return frame;
}

VoxelLightTurn turnOf()
{
    VoxelLightTurn turn;
    turn.part = numbers.turn.x;
    turn.boxes = numbers.turn.y;
    turn.sun = (numbers.turn.z & 1u) != 0u;
    turn.sunBack = (numbers.turn.z & 2u) != 0u;
    turn.lamps = (numbers.turn.z & 4u) != 0u;
    turn.opens = numbers.store.w != 0u;
    turn.moves = CopiesStand && numbers.asks.w != 0u;
    return turn;
}

// Writes a texel's light, the bounced and the lamps' own, and the share of the sky its reflection
// sees, with the surface's normal beside it. The screen's occlusion darkens the bounced light
// alone, since the rays to the lamps have met what stands near the point, and not that of a
// surface cut out by its alpha, whose rays have met the cards around it.
void putPixel(int2 texel, VoxelPixelLight pixel)
{
    float d = depthOf(texel);
    if (d >= 1.0)
    {
        gathered[texel] = float4(-1.0);
        skies[texel] = float4(1.0, 0.5, 0.5, 0.5);
        return;
    }
    float3 fromEye = fromEyeAt(texel, d);
    float held = surfaceNormals.Load(int3(texel, 0)).w;
    float far = length(fromEye) * (isSeeThrough(held) ? -1.0 : 1.0);
    float open = numbers.ahead.w > 0.5 && !isCutOut(held) ? occlusion.Load(int3(texel, 0)).r : 1.0;
    gathered[texel] = float4(pixel.found ? pixel.light * open + pixel.lamps : float3(-2.0), far);
    skies[texel] = float4(pixel.found ? pixel.sky : 0.0, normalAt(texel, fromEye) * 0.5 + 0.5);
}

[shader("compute")]
[numthreads(64, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID)
{
    uint i = id.x;
    VoxelLightShape shape = shapeOf();
    VoxelLightFrame frame = frameOf();
    Store store;
    Rays rays = { store };
    Places places = { store };
    // A thread's place in a picture read in groups of 8 by 8.
    uint2 at = 8u * group.xy + uint2(local.x & 7u, local.x >> 3);
#ifdef CELL_PIXELS
    // The pixels' pass by itself, since a barrier stands where every thread of a group comes by.
    clearVoxelLooks(GroupClaims(), GroupNotes(), local.x);
    GroupMemoryBarrierWithGroupSync();
    noteVoxelPixel(frame, places, WindowPicture(), GroupClaims(), GroupNotes(), local.x, at);
    GroupMemoryBarrierWithGroupSync();
    loadVoxelLooks(shape, frame, places, PixelsLamps(), shares(cells), shares(light), shares(table), shares(lists), GroupClaims(), GroupNotes(), local.x);
    GroupMemoryBarrierWithGroupSync();
    VoxelPixelLight pixel = lightVoxelPixel(shape, frame, places, PixelsLamps(), shares(cells), shares(light), shares(table), shares(lists), GroupNotes(), local.x);
    if (all(at < frame.size))
        putPixel(int2(at), pixel);
#else
    switch (lightPass)
    {
#ifdef CELL_RAYS
    case 9: castVoxelLinks(shape, frame, places, rays, Lamps(), shares(cells), shares(links), shares(light), shares(lists), i); break;
    case 11: shadeVoxelEnds(shape, frame, places, rays, Lamps(), shares(cells), shares(links), shares(light), shares(lists), i); break;
#elif defined(CELL_LAMPS)
    case 8: chooseVoxelLamps(shape, frame, places, Lamps(), shares(cells), shares(links), shares(light), shares(lists), i); break;
    case 10: takeVoxelAsks(shape, frame, places, Lamps(), shares(cells), shares(links), shares(light), shares(lists), i); break;
    case 4:
        renewVoxelLights(shape, frame, turnOf(), places, Lamps(), Boxes(), shares(cells), shares(links), shares(light), shares(lists), i);
        break;
#else
#ifdef MOVING_COPIES
    case GridsEmptied: emptyVoxelGrids(copyShapeOf(), shares(moverGrids), i); break;
    case CopiesStood: standVoxelCopies(copyShapeOf(), shares(moverGrids), i); break;
    // A copy comes or goes in a frame that reads the copies, so the still build needs no such pass.
    case 22: askVoxelPixel(shape, frame, places, WindowPicture(), shares(cells), shares(table), shares(lists), at); break;
#else
    // The passes that read no copy, which the still build alone holds.
    case 5: wantVoxelLinks(shape, frame, shares(cells), shares(links), shares(lists), i); break;
    case 6:
        if (i == 0u)
            cutVoxelLinks(shape, shares(lists));
        break;
    case 7: sendVoxelLinks(shape, frame, shares(cells), shares(links), shares(lists), i); break;
    case 12: listVoxelEnds(shape, frame, shares(cells), shares(light), shares(lists), i); break;
    case 15: listVoxelViews(shape, frame, shares(cells), shares(lists), i); break;
    case 17: pickVoxelViews(shape, frame, shares(cells), shares(light), shares(lists), i); break;
#endif
    case 0:
        if (i == 0u)
            turnVoxelLight(shape, frame, turnOf(), places, Boxes(), shares(lists));
        break;
    case 1: claimVoxelLights(shape, places, rays, shares(cells), shares(table), shares(lists), i); break;
    case 2: makeVoxelLights(shape, frame, places, rays, shares(cells), shares(light), shares(table), shares(lists), i); break;
    case 3: tieVoxelLights(shape, frame, places, shares(cells), shares(links), shares(table), shares(lists), i); break;
    case 13: lightVoxelEnds(shape, frame, places, Lamps(), Sky(), shares(cells), shares(links), shares(light), shares(lists), false, i); break;
    case 14: lightVoxelEnds(shape, frame, places, Lamps(), Sky(), shares(cells), shares(links), shares(light), shares(lists), true, i); break;
    case 16: gatherVoxelViews(shape, frame, places, Sky(), shares(cells), shares(links), shares(light), shares(lists), i); break;
    case 18: mixVoxelViews(shape, frame, places, rays, shares(cells), shares(light), shares(table), shares(lists), false, i); break;
    case 19: mixVoxelViews(shape, frame, places, rays, shares(cells), shares(light), shares(table), shares(lists), true, i); break;
    case 21: sweepVoxelLights(shape, frame, places, shares(cells), shares(links), shares(table), shares(lists), i); break;
#endif
    }
#endif
}

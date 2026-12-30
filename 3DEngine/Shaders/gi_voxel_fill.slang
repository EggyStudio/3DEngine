// The voxel store's fill, the passes of the RadianceCascades module's rc_voxel_fill.slang over
// the scene's still meshes (GpuVoxelStore), and the step of a level's box by one region. One
// entry holds every pass, and each pipeline is made for one of them by a constant, so a frame
// binds one set for all.
import rc_voxel_store;
import rc_voxel_fill;

// The pass, as the module's VoxelPass counts them, and the two of a box's step after them.
[vk::constant_id(0)]
const uint fillPass = 0;
static const uint StepRead = 19u, StepWritten = 20u;

// What a batch fills, as the module's VoxelBatch lays it out.
[[vk::binding(0, 0)]]
StructuredBuffer<uint> batch;

[[vk::binding(1, 0)]]
StructuredBuffer<uint> chunks;

[[vk::binding(2, 0)]]
StructuredBuffer<uint> entries;

// The corners of the still meshes' triangles in each mesh's own space, three a triangle. xyz: the
// place. w: the vertex's color in the low three bytes, and in the next bit whether the edge from
// this corner to the next is open.
[[vk::binding(3, 0)]]
StructuredBuffer<uint4> corners;

// The copies the meshes are drawn as, four rows each (VoxelScene.WriteCopies), the first three of
// which place a corner in the world. The fourth holds the color the copy sends back in rgb, and
// in w the part of its faces its texture leaves standing, 2 more where both sides of a face are
// drawn.
[[vk::binding(4, 0)]]
StructuredBuffer<float4> copies;

[[vk::binding(5, 0)]]
RWStructuredBuffer<Atomic<uint>> regions;

[[vk::binding(6, 0)]]
RWStructuredBuffer<Atomic<uint>> counts;

[[vk::binding(7, 0)]]
RWStructuredBuffer<Atomic<uint>> touched;

[[vk::binding(8, 0)]]
RWStructuredBuffer<uint> cuts;

[[vk::binding(9, 0)]]
RWStructuredBuffer<uint> pairs;

[[vk::binding(10, 0)]]
RWStructuredBuffer<uint> pieces;

[[vk::binding(11, 0)]]
RWStructuredBuffer<Atomic<uint>> cells;

// The cells again, as the pass that clears them writes them.
[[vk::binding(12, 0)]]
RWStructuredBuffer<uint4> cellRows;

[[vk::binding(13, 0)]]
RWStructuredBuffer<Atomic<uint>> fulls;

[[vk::binding(14, 0)]]
RWStructuredBuffer<uint> list;

[[vk::binding(15, 0)]]
RWStructuredBuffer<uint> picked;

// The store, which stands from frame to frame.
[[vk::binding(16, 0)]]
RWStructuredBuffer<uint> tops;

[[vk::binding(17, 0)]]
RWStructuredBuffer<uint> blocks;

[[vk::binding(18, 0)]]
RWStructuredBuffer<Atomic<uint>> bricks;

[[vk::binding(19, 0)]]
RWStructuredBuffer<uint> records;

[[vk::binding(20, 0)]]
RWStructuredBuffer<uint> held;

[[vk::binding(21, 0)]]
RWStructuredBuffer<uint> pages;

// What the entries of a box and those beside it held before a step, HeldUints of held and the
// entry's uint of tops for each.
[[vk::binding(22, 0)]]
RWStructuredBuffer<uint> kept;

// A step of a level's box. An axis is 0 for x, 1 for y and 2 for z.
struct BoxStep
{
    // The level's first entry, and the first of those the regions that come in were filled at.
    uint top;
    uint beside;

    // The axis it steps along, and 1 where it steps up it and 0 where it steps down.
    uint axis;
    uint up;

    // The regions a box is wide.
    uint across;

    // The first uints of the bricks' and the records' pages, the blocks' at 0.
    uint brickPagesAt;
    uint recordPagesAt;
    uint unused;
};
[[vk::push_constant]]
ConstantBuffer<BoxStep> boxStep;

// The uints of an entry of held, its block and then the pages of its eighths, four an eighth.
static const uint HeldUints = 33u;

struct Read : IVoxelReads
{
    StructuredBuffer<uint> uints;

    uint load(uint index) { return uints[index]; }
};

struct Write : IVoxelWrites
{
    RWStructuredBuffer<uint> uints;

    uint load(uint index) { return uints[index]; }
    void store(uint index, uint value) { uints[index] = value; }
};

struct Shared : IVoxelAtomics
{
    RWStructuredBuffer<Atomic<uint>> uints;

    uint load(uint index) { return uints[index].load(); }
    void store(uint index, uint value) { uints[index].store(value); }
    uint add(uint index, uint value) { return uints[index].add(value); }
    void join(uint index, uint value) { uints[index].or(value); }
    void most(uint index, uint value) { uints[index].max(value); }
};

struct Rows : IVoxelRows
{
    void clear(uint index) { cellRows[index] = uint4(0u); }
};

Read reads(StructuredBuffer<uint> uints)
{
    Read all = { uints };
    return all;
}
Write writes(RWStructuredBuffer<uint> uints)
{
    Write all = { uints };
    return all;
}
Shared shares(RWStructuredBuffer<Atomic<uint>> uints)
{
    Shared all = { uints };
    return all;
}

// The still meshes' triangles where their copies stand.
struct StillTriangles : IVoxelTriangles
{
    VoxelTriangle triangleAt(uint copy, uint triangle)
    {
        uint4 a = corners[3u * triangle], b = corners[3u * triangle + 1u], c = corners[3u * triangle + 2u];
        float4 look = copies[4u * copy + 3u];
        VoxelTriangle t;
        t.a = placed(copy, asfloat(a.xyz));
        t.b = placed(copy, asfloat(b.xyz));
        t.c = placed(copy, asfloat(c.xyz));
        t.openEdges = (a.w >> 24 & 1u) | (b.w >> 24 & 1u) << 1 | (c.w >> 24 & 1u) << 2;
        t.both = look.w > 1.5;
        t.color = look.rgb * (voxelLinear(a.w) + voxelLinear(b.w) + voxelLinear(c.w)) / 3.0;
        t.stands = t.both ? look.w - 2.0 : look.w;
        t.glow = 0.0;
        // A copy mirrored by its place has its fronts on the other side, as the model pass draws
        // it.
        if (dot(cross(copies[4u * copy].xyz, copies[4u * copy + 1u].xyz), copies[4u * copy + 2u].xyz) < 0.0)
        {
            float3 second = t.b;
            t.b = t.c;
            t.c = second;
            t.openEdges = t.openEdges >> 2 | t.openEdges & 2u | (t.openEdges & 1u) << 2;
        }
        return t;
    }

    float3 placed(uint copy, float3 p)
    {
        float4 from = float4(p, 1.0);
        return float3(dot(copies[4u * copy], from), dot(copies[4u * copy + 1u], from), dot(copies[4u * copy + 2u], from));
    }
};

// Gives back the pages from first on, whose bits start at the uint given.
void letGo(uint at, uint first, uint count)
{
    for (uint page = first; page < first + count; page++)
        InterlockedAnd(pages[at + (page >> 5)], ~(1u << (page & 31u)));
}

// The place in a box of its region at index, x first and then y and z.
uint3 placeAt(uint index)
{
    uint across = boxStep.across;
    return uint3(index % across, index / across % across, index / (across * across));
}

// The first pass of a step, a thread an entry, those of the box first and those beside it after
// them. It keeps what each entry holds and gives back the pages of the regions the box leaves.
void readStep(uint index)
{
    uint across = boxStep.across, own = across * across * across;
    if (index >= own + across * across)
        return;
    uint entry = index < own ? boxStep.top + index : boxStep.beside + index - own;
    for (uint k = 0; k < HeldUints; k++)
        kept[(HeldUints + 1u) * index + k] = held[HeldUints * entry + k];
    kept[(HeldUints + 1u) * index + HeldUints] = tops[entry];
    if (index >= own || placeAt(index)[boxStep.axis] != (boxStep.up != 0u ? 0u : across - 1u))
        return;
    uint block = held[HeldUints * entry] & 0xFFFFFFu;
    if (block != 0u)
        letGo(0u, block - 1u, 1u);
    for (uint eighth = 0; eighth < 8u; eighth++)
    {
        uint at = HeldUints * entry + 1u + 4u * eighth;
        letGo(boxStep.brickPagesAt, held[at], held[at + 1u]);
        letGo(boxStep.recordPagesAt, held[at + 2u], held[at + 3u]);
    }
}

// The second pass, which gives each entry of the box what the entry one region along the step
// kept, and those at its edge what was filled beside it. An empty region's count of empty ones
// about it is left 0, and the module's last pass counts it again.
void writeStep(uint index)
{
    uint across = boxStep.across, own = across * across * across;
    if (index >= own + across * across)
        return;
    uint entry = index < own ? boxStep.top + index : boxStep.beside + index - own;
    if (index >= own)
    {
        for (uint k = 0; k < HeldUints; k++)
            held[HeldUints * entry + k] = 0u;
        tops[entry] = 0u;
        return;
    }
    uint3 place = placeAt(index);
    uint from;
    if (place[boxStep.axis] == (boxStep.up != 0u ? across - 1u : 0u))
        from = own + (boxStep.axis == 0u ? place.y : place.x) + across * (boxStep.axis == 2u ? place.y : place.z);
    else
    {
        place[boxStep.axis] += boxStep.up != 0u ? 1u : ~0u;
        from = place.x + across * (place.y + across * place.z);
    }
    for (uint k = 0; k < HeldUints; k++)
        held[HeldUints * entry + k] = kept[(HeldUints + 1u) * from + k];
    uint top = kept[(HeldUints + 1u) * from + HeldUints];
    tops[entry] = (top & VoxelStands) != 0u ? top : 0u;
}

[shader("compute")]
[numthreads(64, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID)
{
    uint i = id.x;
    switch (fillPass)
    {
    case 0:
        cutVoxelTriangles(reads(batch), reads(chunks), StillTriangles(), reads(entries), shares(regions), shares(counts), writes(cuts), writes(pairs),
            shares(touched), group.x, local.x);
        break;
    case 1:
        if (i == 0u)
            openVoxelRegions(reads(batch), shares(regions), shares(touched), writes(held), writes(pages), writes(tops), writes(blocks));
        break;
    case 2: layVoxelSlots(reads(batch), shares(regions), shares(touched), shares(counts), writes(blocks), shares(bricks), writes(list), i); break;
    case 3: markVoxelCells(reads(batch), shares(regions), shares(counts), writes(cuts), writes(pairs), writes(blocks), shares(bricks), i); break;
    case 4: rankVoxelCells(reads(batch), shares(regions), shares(counts), writes(list), shares(bricks), shares(cells), i); break;
    case 5: wipeVoxelCells(reads(batch), shares(counts), Rows(), i); break;
    case 6:
        splitVoxelPieces(reads(batch), shares(regions), shares(counts), writes(cuts), writes(pairs), writes(blocks), shares(bricks), writes(pieces),
            shares(cells), i);
        break;
    case 7: turnVoxelFirst(reads(batch), shares(counts), writes(cuts), writes(pieces), shares(cells), i); break;
    case 8: joinVoxelFirst(reads(batch), shares(counts), writes(cuts), writes(pieces), shares(cells), i); break;
    case 9: turnVoxelSecond(reads(batch), shares(counts), writes(cuts), writes(pieces), shares(cells), i); break;
    case 10: joinVoxelSecond(reads(batch), shares(counts), writes(cuts), writes(pieces), shares(cells), i); break;
    case 11: settleVoxelCells(reads(batch), shares(regions), shares(counts), shares(cells), shares(bricks), shares(fulls), i); break;
    case 12: pickVoxelPieces(reads(batch), shares(counts), writes(pieces), shares(cells), writes(picked), i); break;
    case 13:
        shutVoxelParts(reads(batch), shares(regions), shares(counts), writes(cuts), writes(pieces), shares(cells), writes(picked), shares(fulls), i);
        break;
    case 14: closeVoxelCells(reads(batch), shares(regions), shares(counts), shares(cells), shares(fulls), i); break;
    case 15:
        if (i == 0u)
            seatVoxelRegions(reads(batch), shares(regions), writes(held), writes(pages), writes(tops));
        break;
    case 16: shareVoxelRecords(shares(regions), shares(counts), writes(list), shares(bricks), i); break;
    case 17:
        writeVoxelRecords(reads(batch), shares(regions), shares(counts), shares(cells), shares(fulls), shares(bricks), writes(records), i);
        break;
    case 18: leapVoxelRegions(reads(batch), writes(tops), i); break;
    case StepRead: readStep(i); break;
    case StepWritten: writeStep(i); break;
    }
}

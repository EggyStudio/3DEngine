// The engine's hand to the RadianceCascades module's split cascades (rc_split.slang) over its
// buffers, the store's uints and the rays' sums changed atomically and its light kept, which the
// split passes (gi_split.slang) and the tests' kernels over the store take alike, each binding its
// own buffers.
module gi_split_store;

__exported import rc_split;

// The store's uints over a buffer of atomics, which the module asks of an engine for every target
// it compiles to, where a plain buffer's uint taken atomically compiles for SPIR-V alone.
public struct StoreUints : IStoreUints
{
    public RWStructuredBuffer<Atomic<uint>> uints;

    public uint load(uint index) { return uints[index].load(); }
    public void store(uint index, uint value) { uints[index].store(value); }
    public uint add(uint index, uint value) { return uints[index].add(value); }
    public uint compareExchange(uint index, uint expected, uint desired) { return uints[index].compareExchange(expected, desired); }
}

// The sums the frame's rays add to each probe's ways over two buffers of atomics, the light along
// each way and the share that left the world in the first and the share let through, the count of
// rays, the squares and the share that left the world the way's kept light holds in the second,
// SplitSumUints of each a way, each buffer bound whole, as a store whose halves each bind within a
// range is kept.
public struct StoreSums : IStoreSums
{
    public RWStructuredBuffer<Atomic<uint>> light;
    public RWStructuredBuffer<Atomic<uint>> rays;

    public uint loadLight(uint index) { return light[index].load(); }
    public void storeLight(uint index, uint value) { light[index].store(value); }
    public void addLight(uint index, uint value) { light[index].add(value); }
    public uint loadRays(uint index) { return rays[index].load(); }
    public void storeRays(uint index, uint value) { rays[index].store(value); }
    public void addRays(uint index, uint value) { rays[index].add(value); }
}

// The sums over four buffers of atomics, as the module's IStoreSums lays them out for the least
// device, each half of StoreSums in two parts cut at the own light's cut (splitLightCut), the
// light's below it and from it and the rays' below it and from it, so each part binds whole within
// a range the half may be larger than.
public struct StoreSumsParts : IStoreSums
{
    public RWStructuredBuffer<Atomic<uint>> light;
    public RWStructuredBuffer<Atomic<uint>> lightPast;
    public RWStructuredBuffer<Atomic<uint>> rays;
    public RWStructuredBuffer<Atomic<uint>> raysPast;
    // The uint each half's second part starts at, SplitSumUints of each float4 of the own light
    // below the cut.
    public uint cut;

    public uint loadLight(uint index) { return index < cut ? light[index].load() : lightPast[index - cut].load(); }

    public void storeLight(uint index, uint value)
    {
        if (index < cut)
            light[index].store(value);
        else
            lightPast[index - cut].store(value);
    }

    public void addLight(uint index, uint value)
    {
        if (index < cut)
            light[index].add(value);
        else
            lightPast[index - cut].add(value);
    }

    public uint loadRays(uint index) { return index < cut ? rays[index].load() : raysPast[index - cut].load(); }

    public void storeRays(uint index, uint value)
    {
        if (index < cut)
            rays[index].store(value);
        else
            raysPast[index - cut].store(value);
    }

    public void addRays(uint index, uint value)
    {
        if (index < cut)
            rays[index].add(value);
        else
            raysPast[index - cut].add(value);
    }
}

// The store's light over a buffer of float4, each probe's own along its ways and the merged after.
public struct StoreLight : IStoreLight
{
    public RWStructuredBuffer<float4> light;

    public float4 lightAt(uint index) { return light[index]; }
    public void keepLight(uint index, float4 value) { light[index] = value; }
}

// The store's light over five buffers of float4, as the module's IStoreLight lays it out for the
// least device, the probes' own along their ways in two parts cut at a cascade (splitLightCut),
// the finest probes' merged light whole and the coarser cascades' merged light in two parts cut at
// the same cascade, so each part binds whole within a range the whole may be larger than.
public struct StoreLightParts : IStoreLight
{
    public RWStructuredBuffer<float4> own;
    public RWStructuredBuffer<float4> ownPast;
    public RWStructuredBuffer<float4> finest;
    public RWStructuredBuffer<float4> coarse;
    public RWStructuredBuffer<float4> coarsePast;
    // Where the own light's second part starts, splitLightFirst at the cut, where the own light
    // ends, splitLightFirst over every cascade, where the finest's merged light ends past it, the
    // merged light's start at cascade 1 (splitMergedFirst), and where the coarser cascades' second
    // part starts, the merged light's start at the cut past the own light.
    public uint ownCut;
    public uint first;
    public uint coarser;
    public uint coarseCut;

    public float4 lightAt(uint index)
    {
        return index < ownCut ? own[index] : index < first ? ownPast[index - ownCut] : index < coarser ? finest[index - first]
            : index < coarseCut ? coarse[index - coarser] : coarsePast[index - coarseCut];
    }

    public void keepLight(uint index, float4 value)
    {
        if (index < ownCut)
            own[index] = value;
        else if (index < first)
            ownPast[index - ownCut] = value;
        else if (index < coarser)
            finest[index - first] = value;
        else if (index < coarseCut)
            coarse[index - coarser] = value;
        else
            coarsePast[index - coarseCut] = value;
    }
}

// The store's light over the five buffers StoreLightParts reads, cut where SplitStoreShape gives
// on the CPU, the own light's second part from ownCut (LightFirst at LightCut), the own light
// ending at first (OwnLights), the finest probes' merged light at coarser (OwnLights with
// FinestMergedLights added) and the coarser cascades' first part at coarseCut (OwnLights with
// MergedFirst at LightCut added).
public StoreLightParts splitLightParts(RWStructuredBuffer<float4> own, RWStructuredBuffer<float4> ownPast, RWStructuredBuffer<float4> finest,
    RWStructuredBuffer<float4> coarse, RWStructuredBuffer<float4> coarsePast, uint ownCut, uint first, uint coarser, uint coarseCut)
{
    StoreLightParts parts = { own, ownPast, finest, coarse, coarsePast, ownCut, first, coarser, coarseCut };
    return parts;
}

// The store's light over the own light's first part and the finest probes' merged light of
// StoreLightParts' buffers, for a pass that reads the finest probes' light alone and binds no
// other. The cut falls at cascade 1 or above where the store has two cascades or more, so the own
// light's first part holds every finest probe's own light. An index past the finest's own light
// below the own light's end, or past the finest's merged light, lies outside both.
public struct StoreFinestLight : IStoreLight
{
    public RWStructuredBuffer<float4> own;
    public RWStructuredBuffer<float4> finest;
    // The float4 of the probes' own light, splitLightFirst over every cascade, where the finest's
    // merged light starts.
    public uint first;

    public float4 lightAt(uint index) { return index < first ? own[index] : finest[index - first]; }

    public void keepLight(uint index, float4 value)
    {
        if (index < first)
            own[index] = value;
        else
            finest[index - first] = value;
    }
}

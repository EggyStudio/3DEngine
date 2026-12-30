// The RadianceCascades module's split cascades over the window, the store's probes asked for by the
// points the eye sees, one at each texel of the view's depth, their light traced by rays from those
// points and gathered back at them, every pass of a frame one dispatch of this kernel picked by the
// push (rc_split.slang), in one of its four builds. Its build with
// SEEN_HITS traces the seen points' rays and lights their hits, its build with SEED_HITS takes the
// seeds and traces their rays, lighting their hits, its build with GLOW_SHARES finds the share of
// the glow lights' light let through to each point, and its plain build runs the passes that read
// where a ray ends alone, so each holds a part of what the compiler is given, the hits' shading
// written once in each of the first two and nowhere else. The rays meet the window's meshes where
// the device traces rays and the field's march where it does not, and a face they meet is shaded by
// its own light and the light the store's probes give it (litBy). The store's places are the
// frame's taken against an origin of the store's own, which follows the eye by whole repeats of the
// probes' keys, the probes the store keeps moved to it before the frame's other passes where it
// steps, so a probe keeps its key and its light as the eye moves on (GpuSplitStore). The eye alone
// is handed in the store's places, and every other place the passes take stands against the eye, so
// a place near the eye rounds as one near the frame's origin however far the store's origin lies. A
// render target or a probe's face drawn through a camera of its own has its pixels gathered from
// the same store by the gather's pass alone, run over its depth after the window's frame, and its
// points ask for probes and trace their rays beside the window's the frame after.
import gi;
import facecode;
import probelight;
import scenefield;
import screenmarch;
import meshrays;
import gi_split_store;

[[vk::binding(0, 0)]]
Sampler2D depth;

[[vk::binding(1, 0)]]
Sampler3D sceneField;

[[vk::binding(2, 0)]]
ConstantBuffer<SceneFieldInfo> fieldInfo;

[[vk::binding(3, 0)]]
Sampler3D fieldAlbedo;

[[vk::binding(4, 0)]]
Sampler3D fieldGlow;

// The window's lights (GlobalIlluminationRenderer.Lights).
[[vk::binding(5, 0)]]
ConstantBuffer<GiLights> lights;

// The rays' sums along each way, laid out by the store's shape (splitSums), the light's and the
// rays' below the cut, their parts from it standing past the coarser cascades' merged light
// (StoreSumsParts).
[[vk::binding(6, 0)]]
RWStructuredBuffer<Atomic<uint>> sumsLight;

[[vk::binding(7, 0)]]
RWStructuredBuffer<Atomic<uint>> sumsRays;

// The camera of the view whose points a pass runs over and its eye, and its depth's size and its
// own, the window's or a view's drawn beside it (GlobalIlluminationRenderer.ViewBytes).
[[vk::binding(8, 0)]]
ConstantBuffer<ScreenView> view;

[[vk::binding(9, 0)]]
SamplerCube environment;

[[vk::binding(10, 0)]]
Texture3D<float4> fieldSecond;

[[vk::binding(11, 0)]] [format("r32ui")]
Texture3D<uint> fieldFaces;

// The store's uints and its light, laid out by its shape (splitUints, splitLights), the probes'
// own light below the cut here, the finest's merged at binding 16, the coarser cascades' merged
// below the cut past the sky's shares and the parts from the cut past that (StoreLightParts).
[[vk::binding(12, 0)]]
RWStructuredBuffer<Atomic<uint>> uints;

[[vk::binding(13, 0)]]
RWStructuredBuffer<float4> lightOwn;

// rgb: the light the point at each of the depth's texels takes over pi, as the model pass reads it,
// or -1 where the depth holds no surface, the store does not hold the point or none of its probes
// stands. a: the point's distance from the eye, by which the model pass tells the gather of its own
// surface at an edge (windowGathered in windowgather.slang), below 0 for a see-through surface, or
// -1 where the depth holds none.
[[vk::binding(14, 0)]] [format("rgba16f")]
RWTexture2D<float4> gathered;

// What each point's gather is read by where gi.split_cause asks (splitGatherCause), the weights by
// how much of each of its probes its point sees and by their trilinear weights alone, the share
// of the first lent from behind its plane and the frames since its youngest probe was taken, 0, 0,
// 0 and -1 where the store does not hold the point or none of its probes stands, and -1 throughout
// where the depth holds no surface.
[[vk::binding(15, 0)]] [format("rgba16f")]
RWTexture2D<float4> causes;

// The finest probes' light merged from the cascades above (StoreLightParts).
[[vk::binding(16, 0)]]
RWStructuredBuffer<float4> lightMerged;

// The normal the model pass shades the surface at each texel of the depth with, and in alpha its
// face's way or that it is see-through (facecode.slang), or nothing where the depth shows no
// surface the model pass's own shader draws, as surface_normals.slang draws them.
[[vk::binding(17, 0)]]
Texture2D<float4> surfaceNormals;

// The most boxes of changes a frame gives the store, as GpuSplitStore.MostChanges.
static const uint MostSplitChanges = 16u;

// The boxes of the world whose surfaces or light changed at the frame, against the eye, x of
// count how many, the least corner of each in low and the greatest in high
// (GlobalIlluminationRenderer.TakeSplitChanges).
struct SplitChangeBoxes
{
    uint4 count;
    float4 low[MostSplitChanges];
    float4 high[MostSplitChanges];
};

// It stands past the ray scene's three bindings in the build that reads it.
#if defined(RAY_QUERY)
[[vk::binding(21, 0)]]
#else
[[vk::binding(18, 0)]]
#endif
ConstantBuffer<SplitChangeBoxes> changed;

// r: the share of the sky the store lets through along the way each of those points reflects the
// eye's way, by which the model pass weighs the environment's reflection (splitSkyAlong), 1 where
// the depth holds no surface or the store does not hold the point. gba: the point's normal, each
// axis halved and raised by a half, by which the model pass tells the gather of its own surface
// where two faces meet at one distance (windowGathered), the normal of none where the depth holds
// no surface. It stands past the boxes.
#if defined(RAY_QUERY)
[[vk::binding(22, 0)]]
#else
[[vk::binding(19, 0)]]
#endif
[format("rgba8")]
RWTexture2D<float4> skyShares;

// The coarser cascades' light merged from those above them below the cut (StoreLightParts). It
// stands past the sky's shares.
#if defined(RAY_QUERY)
[[vk::binding(23, 0)]]
#else
[[vk::binding(20, 0)]]
#endif
RWStructuredBuffer<float4> lightCoarse;

// The parts from the cut of the rays' sums of the light and of the rays, of the probes' own light
// and of the coarser cascades' merged light, past the coarser cascades' merged light below it
// (StoreSumsParts, StoreLightParts).
#if defined(RAY_QUERY)
[[vk::binding(24, 0)]]
#else
[[vk::binding(21, 0)]]
#endif
RWStructuredBuffer<Atomic<uint>> sumsLightPast;

#if defined(RAY_QUERY)
[[vk::binding(25, 0)]]
#else
[[vk::binding(22, 0)]]
#endif
RWStructuredBuffer<Atomic<uint>> sumsRaysPast;

#if defined(RAY_QUERY)
[[vk::binding(26, 0)]]
#else
[[vk::binding(23, 0)]]
#endif
RWStructuredBuffer<float4> lightOwnPast;

#if defined(RAY_QUERY)
[[vk::binding(27, 0)]]
#else
[[vk::binding(24, 0)]]
#endif
RWStructuredBuffer<float4> lightCoarsePast;

// The corner of the finest cascade's eight probes about each point that the ask keeps for the trace
// in the frame, a byte a point and four points to a uint, the view's own (DepthPoints).
// It stands past the parts from the cut.
#if defined(RAY_QUERY)
[[vk::binding(28, 0)]]
#else
[[vk::binding(25, 0)]]
#endif
RWStructuredBuffer<Atomic<uint>> corners;

// rgb: the share of the glow lights' light at each point let through, each color's its own, or -1
// where the lights send it none or the depth holds no surface. a: the point's distance from the
// eye as gathered holds it, by which the model pass tells the points of its own surface
// (glowGathered in windowgather.slang). It stands past the corners.
#if defined(RAY_QUERY)
[[vk::binding(29, 0)]]
#else
[[vk::binding(26, 0)]]
#endif
[format("rgba16f")]
RWTexture2D<float4> glowShares;

// The frame's changes as the store takes them, each way at rest whose rays may cross a box taking
// them at the frame (traceSeenRays, traceSeedRays) and each way whose rays may cross one letting
// what it kept go (keepSplitLight).
struct FrameChanges : ISplitChanges
{
    uint changes() { return min(changed.count.x, MostSplitChanges); }

    float3 changeLow(uint k) { return changed.low[k].xyz; }

    float3 changeHigh(uint k) { return changed.high[k].xyz; }
}

struct SplitPush
{
    // x: the pass, as computeMain numbers them. y: the cascade the pass runs over. z: where the
    // probes' own light ends in the store's light (SplitStoreShape.OwnLights). w: where the finest
    // probes' merged light ends past it (OwnLights with FinestMergedLights added).
    uint4 pass;
    // x: the most probes of the finest cascade the store holds. y: its cascades. z: 1 where a
    // store whose light has settled rests (gi.split_rest). w: the probes along a side of the
    // square the finest pool's slots cover (SplitStoreShape.PoolSide).
    uint4 shape;
    // x: the finest cascade's spacing. yzw: the window's eye in the store's places, about which the
    // store holds its probes whichever view's points a pass runs over.
    float4 spacing;
    // xyz: the frame's origin against the eye, added to a place of the frame to give it against
    // the eye, as every place but the eye is taken. In the pass that moves the store's probes the
    // whole steps the store's origin took along each axis instead.
    float4 origin;
    // x: where the probes' own light's part from the cut starts in the store's light
    // (SplitStoreShape.LightFirst at LightCut). y: where the coarser cascades' merged light's part
    // from the cut starts (OwnLights with MergedFirst at LightCut added). z: the frame's whole
    // count from the engine's start, which the ways of a point's rays turn by and a probe's ages
    // count from (GlobalIlluminationRenderer.Frame).
    uint4 cuts;
    // The first entries of the pools of cascades 1 to 4 in low and of 5 to 8 in high
    // (SplitStoreShape.PoolFirst), laid out once by the CPU, from which each pass works out where
    // the store's light starts for each cascade.
    uint4 low;
    uint4 high;
};

[[vk::push_constant]]
ConstantBuffer<SplitPush> push;

// The store's light over the buffers that hold its parts.
StoreLightParts storeLight()
{
    return splitLightParts(lightOwn, lightOwnPast, lightMerged, lightCoarse, lightCoarsePast, push.cuts.x, push.pass.z, push.pass.w,
        push.cuts.y);
}

// The frames from a change, or from a probe's taking, after which a way whose light holds enough
// rays takes none, or 0 where every way takes its rays at every frame.
uint restingAfter() { return push.shape.z != 0u ? SplitRestFrames : 0u; }

#if defined(RAY_QUERY)
// A field that holds no place, for rays that meet the window's meshes, whose light no cell's width
// bends, so no probe wakes as finer cells come to hold it.
struct NoField : IFieldVolume
{
    int cascadeOf(float3 p, float margin) { return -1; }

    float4 cornerAndCell(int cascade) { return float4(0.0); }

    int size() { return 0; }

    float4 between(int cascade, float3 cells) { return float4(0.0); }

    float4 cellAt(int cascade, int3 cell) { return float4(0.0); }

    float3 secondAt(int cascade, int3 cell) { return float3(0.0); }
}
#endif

// The rays a view sends a frame where its points are fewer than that, the points of a view of 1280
// by 720. A smaller view has few points for each of its probes, so each point sends more than one.
static const uint ViewRays = 640u * 360u;

// How many rays each of a view's points sends a frame, as many as bring the view to ViewRays and
// no more than the pixels a point stands for.
uint raysEach(uint points)
{
    uint pixels = uint(view.sizes.z) * uint(view.sizes.w), asking = max(points, 1u);
    return clamp(ViewRays / asking, 1u, max(pixels / asking, 1u));
}

// The view's points as the module's passes take them, a texel of the view's depth an index, row by
// row, and the same points over again past the last for the further rays each sends (raysEach).
// The trace sends its rays from the points that asked, and a point may send more than one. The
// module parts its limit of a probe's rays a frame among the points that asked for the probe, and
// each turn of the points takes its share of that limit, so the limit holds as it stands.
struct DepthPoints : IVisiblePoints
{
    uint pointOf(uint index) { return index % (uint(view.sizes.x) * uint(view.sizes.y)); }

    uint2 texelOf(uint index)
    {
        uint at = pointOf(index);
        return uint2(at % uint(view.sizes.x), at / uint(view.sizes.x));
    }

    // The middle of the point's texel.
    float2 uvOf(uint index) { return (float2(texelOf(index)) + 0.5) / view.sizes.xy; }

    float depthOf(uint index) { return depth.SampleLevel(uvOf(index), 0).r; }

    bool seenAt(uint index) { return depthOf(index) < 1.0; }

    // The place of the point at index against the eye.
    float3 placeAt(uint index) { return screenWorld(camera(), uvOf(index), depthOf(index)) + push.origin.xyz; }

    float4 givenAt(uint index) { return surfaceNormals.Load(int3(int2(texelOf(index)), 0)); }

    // The surface's own normal where the model pass drew it, and else the depth's.
    float3 normalAt(uint index)
    {
        float4 given = givenAt(index);
        return isDrawn(given.w) ? normalize(given.xyz) : depthNormal(uvOf(index), fromEyeAt(uvOf(index), depthOf(index)));
    }

    // The point's distance from the eye, kept beside its light, below 0 on a see-through surface.
    float distanceAt(uint index) { return length(fromEyeAt(uvOf(index), depthOf(index))) * (isSeeThrough(givenAt(index).w) ? -1.0 : 1.0); }

    // The way the eye's way to the point leaves it, reflected about its normal.
    float3 mirrorAt(uint index) { return reflect(normalize(fromEyeAt(uvOf(index), depthOf(index))), normalAt(index)); }

    // The split gather keeps the light the point takes, the irradiance, as the dense gather does,
    // and the model pass reads it over pi.
    void keepTaken(uint index, float3 taken) { gathered[texelOf(index)] = float4(taken / Pi, distanceAt(index)); }

    // The ask keeps the corner in the point's byte for the trace, cleared and set by atomics since
    // the three points beside it share its uint.
    void keepProbeCorner(uint index, uint corner)
    {
        uint shift = 8u * (index & 3u);
        corners[index >> 2u].and(~(255u << shift));
        corners[index >> 2u].or((corner & 255u) << shift);
    }

    uint probeCornerAt(uint index)
    {
        uint at = pointOf(index);
        return (corners[at >> 2u].load() >> (8u * (at & 3u))) & 255u;
    }
}

// A seen point as the split gather takes it, its place and normal read once from the view's depth
// and kept, so the corner sights, the gather and the share of the sky find the same cell and weigh
// its corners alike. Two reads of the same place may round a step apart on a device whose compiler
// orders the read's sums its own way, and a wall lying on a cell's face would then take its probes
// from one cell and their weights from the next. A point none of whose finest probes stands takes
// the light of the probes above that it sees, and where those give it none it is kept untaken, as a
// point past the store is, for the model pass to light from about it or from beyond the probes.
struct HeldPoint : ISurfacePoints
{
    DepthPoints points;
    float3 place;
    float3 normal;
    bool alone;

    float3 placeAt(uint index) { return place; }

    float3 normalAt(uint index) { return normal; }

    void keepTaken(uint index, float3 taken) { points.keepTaken(index, alone && all(taken <= 0.0) ? float3(-Pi) : taken); }
}

ScreenCamera camera()
{
    ScreenCamera c;
    c.viewProjection = view.viewProjection;
    c.inverseViewProjection = view.inverseViewProjection;
    c.eye = view.eye.xyz;
    return c;
}

// The point at uv of the depth d as its way from the eye.
float3 fromEyeAt(float2 uv, float d)
{
    float4 way = mul(view.inverseFromEye, float4(uv * 2.0 - 1.0, d, 1.0));
    return way.xyz / way.w;
}

// The same way with its end moved toward the eye by the step of the depth there and the rounding of
// the matrix, so a ray that leaves the point starts before the surface. The depth is kept as a
// float whose steps far from the eye are longer than the thousandth of a unit a ray starts off its
// surface by, and a start behind the surface meets that surface at once and shades it.
float3 fromEyeBefore(float2 uv, float d)
{
    float4 way = mul(view.inverseFromEye, float4(uv * 2.0 - 1.0, d, 1.0));
    float2 last = abs(view.inverseFromEye[3].zw);
    float slack = 5.9604645e-8 * (last.x * (1.0 + d) + last.y) / abs(way.w);
    return way.xyz / way.w * (1.0 - min(slack, 0.01));
}

// The normal of the surface the depth holds at uv toward the eye, from the nearer of the texels on
// either side along each axis, the texel inside alone at the depth's edge, where the one past it is
// the texel itself.
float3 depthNormal(float2 uv, float3 fromEye)
{
    float2 texel = 1.0 / view.sizes.xy;
    float3 right = fromEyeAt(uv + float2(texel.x, 0), depth.SampleLevel(uv + float2(texel.x, 0), 0).r) - fromEye;
    float3 left = fromEye - fromEyeAt(uv - float2(texel.x, 0), depth.SampleLevel(uv - float2(texel.x, 0), 0).r);
    float3 down = fromEyeAt(uv + float2(0, texel.y), depth.SampleLevel(uv + float2(0, texel.y), 0).r) - fromEye;
    float3 up = fromEye - fromEyeAt(uv - float2(0, texel.y), depth.SampleLevel(uv - float2(0, texel.y), 0).r);
    float3 across = uv.x + texel.x > 1.0 ? left : uv.x - texel.x < 0.0 || dot(right, right) < dot(left, left) ? right : left;
    float3 along = uv.y + texel.y > 1.0 ? up : uv.y - texel.y < 0.0 || dot(down, down) < dot(up, up) ? down : up;
    float3 n = surfaceNormal(cross(across, along), -fromEye);
    return dot(n, -fromEye) < 0.0 ? -n : n;
}

// The count of a march's steps through the field and where its last one stood, which tells a march
// the module's MarchSteps cut short of its end from one that left the field.
struct CountedSteps : IMarchSteps
{
    float t;
    int taken;
    [mutating]
    void at(float at, float d)
    {
        t = at;
        taken++;
    }
}

// The band a seen point's start lies within about its face, MarchHit of the field's cell at
// origin, the band the field's march reads a face within, and past every cascade of the field
// MarchHit of its last cascade's cell, so the band does not fall to nothing at the field's end.
float leavingBand(float3 origin)
{
    int last = int(fieldInfo.counts.x) - 1;
    float cell = fieldCell(fieldInfo, origin);
    return MarchHit * (cell > 0.0 || last < 0 ? cell : cascadeAt(fieldInfo, last).w);
}

// A part of a point's ray, or a ray by which a point or a probe sees a probe about it, the first of
// the window's meshes it meets where the device traces rays and else the first surface of the field
// it marches to, the face shaded by its own normal, color and gloss or by the field's. Through the
// meshes a part that meets none passes, as the coarsest cascade's sky stands past its last
// interval. Through the field a part that meets none and ends past every cascade of the field has
// left the world, the field's march not saying where, and a part whose march the module's count of
// steps cuts short of its end ends where its last step stood (RayCapped), as the module's own march
// ends a ray it caps. Lit says whether a hit's light is read, as the passes that trace rays read it
// (addSeenRay). A pass that reads where a ray ends alone takes the host unlit, so its hits are
// neither shaded nor ask for a probe. Lit is a parameter of the type rather than a field, so the
// shading is compiled only into the places the module's passes ask for a ray whose light they read.
struct WindowHits<let Lit : bool> : IRayHits
{
    SplitFrame frame;
    SplitStore shape;
    // Whether a lit hit asks for the probe it reads (splitHitLight), as the seen points' rays'
    // hits do and a seeded probe's own rays' hits (traceSeedRays) do not.
    bool asks;

    // The light a hit at the frame's place p on a face facing n of a paint and a gloss sends back
    // along way, its own (hitOwnLight) and what it reflects by reflectedShare of the light the
    // store's probes give it (splitHitLight), which asks for the probe it reads that light from
    // for the frame after where it asks.
    float3 litBy(float3 own, float3 p, float3 n, float3 paint, float2 gloss, float3 way)
    {
        StoreUints store = { uints };
        StoreLightParts kept = storeLight();
        float3 q = p + push.origin.xyz;
        float3 taken = splitHitLight(store, kept, frame, shape, q, n, asks);
        return own + reflectedShare(paint, gloss, dot(n, -way)) * taken / Pi * lights.counts.z;
    }

    ProbeRay along(float3 from, float3 way, float start, float end) { return part(from, way, start, end, false); }

    // A seen point's ray from its start off its face, the face read as no hit. The device's rays
    // skip a face they leave through whose plane lies within the band the field's march reads a
    // face within behind the start (leavingBand, meshLeaving), and the field's march steps past
    // that band (traceLeavingSheets). A ray that goes into the face meets
    // it in both, and through the device's rays a face whose plane lies within the band before
    // the start sends back no light, since a plane lights no point of its own. Begun the band
    // along the way, the device's rays a normal map bent into the face passed through it, and a
    // floor whose normals lean 60 degrees gathered 0.957 of the sky where its plane leaves it
    // 0.75. Lit by the face they met, a slab whose normal map leans 35 degrees read 0.0315 of its
    // light above its direct light alone.
    ProbeRay offFace(float3 from, float3 way, float end) { return part(from, way, 0.0, end, true); }

    // The parts along and offFace give with no light read, for the marches whose end alone the
    // module reads, so their hits are neither shaded nor ask for a probe.
    ProbeRay alongUnlit(float3 from, float3 way, float start, float end)
    {
        WindowHits<false> unlit = { frame, shape, false };
        return unlit.part(from, way, start, end, false);
    }

    ProbeRay offFaceUnlit(float3 from, float3 way, float end)
    {
        WindowHits<false> unlit = { frame, shape, false };
        return unlit.part(from, way, 0.0, end, true);
    }

    // The part of the ray as along and offFace give it, from a seen point's face where leaving.
    ProbeRay part(float3 from, float3 way, float start, float end, bool leaving)
    {
        // The ray's start in the frame's places, as the meshes and the field stand in them.
        float3 origin = from - push.origin.xyz;
        ProbeRay ray;
        ray.ended = RayPast;
        ray.t = end;
        ray.carried = 1.0;
        ray.light = float3(0.0);
#if defined(RAY_QUERY)
        float3 n, color, glow;
        float2 gloss;
        bool own = false;
        float t = leaving ? meshLeaving(origin, way, leavingBand(origin), end, n, color, gloss, glow, own)
            : meshHit(origin, way, start, end, n, color, gloss, glow);
        if (t >= 0.0)
        {
            ray.ended = RayMet;
            ray.t = t;
            if (Lit && !own)
            {
                float3 p = origin + way * ray.t;
                float3 own = hitOwnLight(sceneField, fieldInfo, fieldAlbedo, fieldGlow, lights, p, n, color, gloss, way, MeshShadows(),
                    float4(glow, 0.0));
                ray.light = litBy(own, p, n, color, gloss, way);
            }
        }
#else
        // The field's march meets the surface a ray leaves within a band of the field's own about
        // it, so a ray from elsewhere than a seen point's face begins half a cell of the field
        // along the way at least. From a whole cell along it passed a wall that stood within a
        // cell of where the ray began, and the floor behind the wall took the light of the lamp
        // the wall hid from it.
        CountedSteps steps;
        steps.t = -1.0;
        steps.taken = 0;
        let field = FieldOf<SheetVolume>(SheetVolume(sceneField, fieldSecond), fieldInfo);
        float t = leaving ? traceLeavingSheets(field, origin, way, end, steps)
            : traceFieldSheets(field, origin, way, max(start, 0.5 * fieldCell(fieldInfo, origin)), end, steps);
        // A later part may lie within the band of a face beside it that its ray leaves, as one low
        // over a floor does or one that comes into wider cells with a wider band. It goes on past
        // that face a quarter of a cell at a time, each place within the band judged anew
        // (fieldLeaves), where the face would else end it as one met from behind. A part from the
        // ray's own start is not asked, so its passes hold no such march.
        for (int again = 0; again < 16 && start > 0.0 && t >= 0.0 && fieldLeaves(SheetVolume(sceneField, fieldSecond), fieldInfo, origin, way, t); again++)
        {
            steps.taken = 0;
            t = traceFieldSheets(field, origin, way, t + MarchStep * fieldCell(fieldInfo, origin + way * t), end, steps);
        }
        if (t >= 0.0)
        {
            ray.ended = RayMet;
            ray.t = t;
            if (Lit)
            {
                float3 p = origin + way * t;
                float3 n = fieldNormalSheet(SheetVolume(sceneField, fieldSecond), fieldInfo, p);
                // A ray off a seen point's face marches on through the band about its start
                // (traceLeavingSheets), so where it meets a second face within that band it ends
                // past it, inside a solid where two blocks meet along an edge or beyond a sheet,
                // and the field's way out there faces along the ray. Lit by that way, the hit takes
                // the light on the face's far side. A face met from behind sends back no light, as
                // a solid lets none through.
                if (dot(n, way) > 0.0)
                    return ray;
                float2 gloss;
                float3 paint = surfaceFacing(fieldFaces, fieldAlbedo, fieldInfo, p, n, gloss);
                float3 own = hitOwnLight(sceneField, fieldInfo, fieldAlbedo, fieldGlow, lights, p, n, paint, gloss, way, FieldShadows());
                ray.light = litBy(own, p, n, paint, gloss, way);
            }
        }
        // A march cut short within the field is no ray that left it, and read as one it lit the
        // foot of a closed room's wall with the sky.
        else if (steps.taken >= MarchSteps)
        {
            ray.ended = RayCapped;
            ray.t = steps.t;
        }
        else if (fieldCascade(fieldInfo, origin + way * end, 0.0) < 0)
            ray.ended = RayLeft;
#endif
        return ray;
    }
}

// The window's sky along a way, its environment map times the sky's color where the map stands in
// for it.
struct WindowSky : ISky
{
    float3 skyAlong(float3 way) { return lights.sky.w > 0.5 ? environment.SampleLevel(way, 0).rgb * lights.sky.rgb : lights.sky.rgb; }
}

// A mean of shares by weight, of those a point sees where it sees any and else of all of them.
struct SeenShares
{
    float2 seen;
    float2 all;

    [mutating]
    void take(float share, float weight, float sight)
    {
        all += float2(share, 1.0) * weight;
        seen += float2(share, 1.0) * (weight * sight);
    }
}

// Takes into shares the share of the sky at slot of the merged light of each of the finest probes
// about a point, by its trilinear weight at f times weight and by how much of it the point sees, a
// probe whose rays reached none of the slot's ways left out.
void takeSkyShares(inout SeenShares shares, StoreLightParts kept, SplitStore shape, SplitCornerSights sights, float3 f, uint slot,
    float weight)
{
    for (int corner = 0; corner < 8; corner++)
    {
        uint entry = sights.entryAt(corner);
        if (entry == SplitNone)
            continue;
        float through = kept.lightAt(splitLightAt(shape, entry, slot, true)).w;
        if (through < 0.0)
            continue;
        float3 lerps = lerp(1.0 - f, f, float3(int3(corner & 1, (corner >> 1) & 1, corner >> 2)));
        shares.take(through, weight * lerps.x * lerps.y * lerps.z, sights.sightAt(corner));
    }
}

// The share of the sky the store lets through along the way the point at index reflects the eye's
// way, read of the finest probes about it as the module's gather reads their light
// (splitSeenLight), each probe's merged share along the way of cascade 1 the mirror falls in, the
// finest probes keeping their merged light along cascade 1's ways (splitMergedWays), the share of
// the sky's light along that way that left the world within each cascade's interval or passed
// every cascade (mergeSplitCascade), weighed by its trilinear weight times how much of it the point
// sees, and where the point sees none by its trilinear weight alone. A change lets go the ways
// whose rays may cross it, and none of the probes tells the share along such a way until a ray is
// sent along it again. The share is then the mean over the finest's own ways, which lie past the
// merged ones, by the eighth power of the cosine of each off the mirror, so a sealed room reflects
// none of the sky meanwhile and a floor under it goes on reflecting it. It is all of it where no
// probe holds a ray facing the mirror at all. Each probe's entry and how much of it the point sees
// come from the corner sights the gather was handed (splitCornerSights), so the pass finds each
// probe in the table and marches toward it once for the gather and the share together, and the
// weights come from place, the point's place against the eye the sights were taken at (HeldPoint),
// within its finest cell of the frame at (splitFinestCell).
float splitSkyAlong(StoreLightParts kept, SplitFrame at, SplitStore shape, DepthPoints points,
    uint index, float3 place, SplitCornerSights sights)
{
    float3 mirror = points.mirrorAt(index);
    float3 f;
    splitFinestCell(at, shape, place, f);
    SeenShares shares = { float2(0.0), float2(0.0) };
    takeSkyShares(shares, kept, shape, sights, f, splitWayOf(1u, mirror), 1.0);
    if (shares.all.y <= 0.0)
        for (uint way = 0u; way < splitWays(0u); way++)
        {
            float cosine = dot(mirror, splitWay(0u, way));
            if (cosine > 0.0)
                takeSkyShares(shares, kept, shape, sights, f, splitMergedWays(0u) + way, pow(cosine, 8.0));
        }
    return shares.seen.y > 0.0 ? shares.seen.x / shares.seen.y : shares.all.y > 0.0 ? shares.all.x / shares.all.y : 1.0;
}

// The passes of a frame in the order the module runs them, each a thread an index of what it runs
// over, 1024 groups of 64 a row of the dispatch. Pass 0 empties the table over four slots a probe
// and counts the probes by how long ago each was asked for, 1 keeps those asked for within the
// frames their pool has room for over the entries, 2 asks for the finest probe each seen point
// adds its rays to over the points, 15 gives those that lack one their entries, nearest the eye
// first, once the points of every view have asked, 3 asks for a cascade's probes from the one
// below over that cascade's entries, 4 traces the seen points' rays over the points, those of a
// way at rest where they may cross a box the frame changed, 5 keeps the ways' light over every
// cascade's ways, letting go the light of each whose rays may cross such a box, 6 merges a
// cascade's light over its ways from the coarsest down, marching the field across the gap to each
// probe above, 7 gathers at the points from the finest probes with the sky's share along each
// one's mirror way, and 8 reads each point's gather by its causes where gi.split_cause asks. Pass
// 12 runs after 6 merges the finest cascade and keeps each finest probe's light facing each of the
// facing normals over the finest pool's entries times those normals, which a ray's hit reads.
// Passes 10 and 11 run after 4 over the table's slots, 10 counting the seeds the hits of the seen
// points' rays asked for by their order and 11 taking an entry of the finest pool for each it has
// room for, so the same seeds are taken in any order the threads run. Pass 9 runs after them and
// traces the rays of the finest probes holding a seed over their ways, their own hits seeding
// none. Pass 13 runs before them all over the entries in a frame whose store's origin stepped,
// moving each probe the store keeps by the steps the push hands in the origin's place
// (moveSplitOrigin). Pass 14 runs after them all over the points where the frame holds glow lights
// and finds the share of their light let through to each (glowLightsShare). Pass 4 runs in the
// build with SEEN_HITS, passes 13, 10, 11 and 9 in the build with SEED_HITS, pass 14 in the build
// with GLOW_SHARES and the rest in the plain build, each build's other passes doing nothing.
[shader("compute")]
[numthreads(64, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID)
{
    uint index = id.y * 65536u + id.x;
    uint pass = push.pass.x, cascade = push.pass.y;
    SplitFrame at = { push.spacing.yzw, push.cuts.z };
    SplitStore shape = SplitStore(push.shape.x, push.spacing.x, push.shape.y, push.shape.w, push.low, push.high);
    StoreUints store = { uints };
    StoreSumsParts sums = { sumsLight, sumsLightPast, sumsRays, sumsRaysPast, SplitSumUints * push.cuts.x };
    DepthPoints points;
    uint seenPoints = uint(view.sizes.x) * uint(view.sizes.y);
    bool seenHere = index < seenPoints;
#if defined(SEEN_HITS)
    if (pass == 4u && seenHere)
    {
        WindowHits<true> seen = { at, shape, true };
        // A way at rest whose rays may cross a box of the frame's changes takes rays at the frame,
        // which pass 5 then keeps alone.
        FrameChanges changes;
        uint turns = raysEach(seenPoints);
        [loop]
        for (uint turn = 0u; turn < turns; turn++)
            traceSeenRays(points, seen, store, sums, storeLight(), at, shape, index + turn * seenPoints, SplitFreshFrames,
                max(SplitProbeRays / turns, 1u), max(SplitLetGoRays / turns, 1u), restingAfter(), changes);
    }
#elif defined(SEED_HITS)
    if (pass == 13u)
        moveSplitOrigin(store, shape, int3(round(push.origin.xyz)), index);
    else if (pass == 10u)
        countSeedAsks(store, at, shape, index);
    else if (pass == 11u)
        takeSeedAsks(store, at, shape, index);
    else if (pass == 9u)
    {
        WindowHits<true> seeded = { at, shape, false };
        FrameChanges changes;
        traceSeedRays(seeded, store, sums, storeLight(), at, shape, index, restingAfter(), changes);
    }
#elif defined(GLOW_SHARES)
    if (pass == 14u && seenHere)
    {
        uint2 texel = points.texelOf(index);
        float4 share = float4(-1.0);
        if (points.seenAt(index))
        {
            // The frame's places are the lights' own, so the point is taken against the frame's
            // origin and not the store's.
            float3 p = view.eye.xyz + fromEyeBefore(points.uvOf(index), points.depthOf(index));
#if defined(RAY_QUERY)
            GlowPointShadows shadows = { texel };
#else
            FieldShadows shadows;
#endif
            share = float4(glowLightsShare(sceneField, fieldInfo, lights, p, points.normalAt(index), shadows), points.distanceAt(index));
        }
        glowShares[texel] = share;
    }
#else
    StoreLightParts kept = storeLight();
    WindowHits<false> hits = { at, shape, false };
    WindowSky sky;
    if (pass == 0u)
        clearSplitTable(store, at, shape, index);
    else if (pass == 1u)
    {
#if defined(RAY_QUERY)
        NoField field;
#else
        // The rays march the field, so a probe lets the rays go that it took through cells much
        // coarser than its spacing as finer cells of the field come to hold it.
        let field = FieldOf<SheetVolume>(SheetVolume(sceneField, fieldSecond), fieldInfo);
#endif
        keepSplitProbes(field, store, at, shape, index);
    }
    else if (pass == 2u && seenHere)
        askSeenProbes(points, hits, store, at, shape, index);
    else if (pass == 15u && seenHere)
        takeSeenProbes(points, store, at, shape, index);
    else if (pass == 3u)
        askCascadeProbes(store, at, shape, cascade, index);
    else if (pass == 5u)
    {
        // A spread of 0, so a way keeps the mean of its last rays until a change lets it go.
        FrameChanges changes;
        keepSplitLight(store, sums, kept, at, shape, index, 0.0, changes);
    }
    else if (pass == 6u)
        mergeSplitCascade(hits, store, sums, kept, sky, at, shape, cascade, index);
    else if (pass == 12u)
        keepSplitFacings(store, kept, shape, index);
    else if (pass == 7u && seenHere)
    {
        float sky = 1.0;
        float3 normal = float3(0.0);
        if (!points.seenAt(index))
            gathered[points.texelOf(index)] = float4(-1.0);
        else
        {
            normal = points.normalAt(index);
            float3 place = points.placeAt(index);
            if (!splitHolds(at, shape, place))
                gathered[points.texelOf(index)] = float4(float3(-1.0), points.distanceAt(index));
            else
            {
                SplitCornerSights sights = splitCornerSights(hits, store, at, shape, place, normal);
                HeldPoint held = { points, place, normal, all(sights.entriesLow == SplitNone) && all(sights.entriesHigh == SplitNone) };
                gatherSurface(hits, store, kept, at, shape, held, index, sights);
                sky = splitSkyAlong(kept, at, splitLaidOut(shape), points, index, place, sights);
            }
        }
        skyShares[points.texelOf(index)] = float4(sky, normal * 0.5 + 0.5);
    }
    else if (pass == 8u && seenHere)
        causes[points.texelOf(index)] = points.seenAt(index)
            ? splitGatherCause(hits, store, kept, at, splitLaidOut(shape), points.placeAt(index), points.normalAt(index))
            : float4(-1.0);
#endif
}

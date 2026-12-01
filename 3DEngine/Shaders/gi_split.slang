// The RadianceCascades module's split cascades over the window, the store's probes asked for by
// the points the eye sees, each pixel at full size, their light traced by a ray a point a frame and
// gathered back onto the pixels, every pass of a frame one dispatch of this kernel picked by the
// push (rc_split.slang). The rays meet the window's meshes where the device traces rays and the
// field's march where it does not, and a face they meet is shaded as the screen's probes shade it
// (gi_screen_cascades.slang). The store's places are the frame's taken against an origin of the
// store's own, which moves by whole repeats of the probes' keys, so a probe keeps its key and its
// light as the frame's origin moves with the eye (GpuSplitStore).
import gi;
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

// The window's lights, and in y of their counts the frame's whole count from the engine's start,
// which the ways of a point's rays turn by (GlobalIlluminationRenderer.Lights).
[[vk::binding(5, 0)]]
ConstantBuffer<GiLights> lights;

// The light the field's cells bounce back, and their light at the surface, which the shading of a
// face a ray meets takes at a share of zero, the store's probes giving it its bounce (litBy).
[[vk::binding(6, 0)]]
Sampler3D bounced;

[[vk::binding(7, 0)]]
Sampler3D bouncedAtSurface;

// The window's camera and its eye, its depth's size and the window's, and the world's probes as a
// face's shading reads them (GlobalIlluminationRenderer.ViewBytes).
[[vk::binding(8, 0)]]
ConstantBuffer<ScreenView> view;

[[vk::binding(9, 0)]]
SamplerCube environment;

[[vk::binding(10, 0)]]
Texture3D<float4> fieldSecond;

[[vk::binding(11, 0)]] [format("r32ui")]
Texture3D<uint> fieldFaces;

// The store's uints and its light, laid out by its shape (splitUints, splitLights), the probes'
// own light here and the merged at binding 16 (StoreLightHalves), and the rays' sums at the two
// bindings after the boxes of changes (StoreSums).
[[vk::binding(12, 0)]]
RWStructuredBuffer<Atomic<uint>> uints;

[[vk::binding(13, 0)]]
RWStructuredBuffer<float4> lightOwn;

// rgb: the light each pixel's point takes over pi, as gi_surface.slang writes it for the model
// pass, or -1 where the depth holds no surface or the store holds no probe about the point. a: the
// point's distance from the eye, by which the model pass tells the gather of its own surface at an
// edge (windowGathered in windowgather.slang), or -1 where the depth holds no surface.
[[vk::binding(14, 0)]] [format("rgba16f")]
RWTexture2D<float4> gathered;

// What each pixel's gather is read by where gi.split_cause asks (splitGatherCause), the weights by
// how much of each of its probes its point sees and by their trilinear weights alone, the share
// of the first lent from behind its plane and the frames since its youngest probe was taken, 0, 0,
// 0 and -1 where the store does not hold the point or none of its probes stands, and -1 throughout
// where the depth holds no surface.
[[vk::binding(15, 0)]] [format("rgba16f")]
RWTexture2D<float4> causes;

// The store's light merged from the cascades above (StoreLightHalves).
[[vk::binding(16, 0)]]
RWStructuredBuffer<float4> lightMerged;

// The normal the model pass shades the surface at each texel of the depth with and 1 in alpha, or
// nothing where the depth shows no surface the model pass's own shader draws, as
// surface_normals.slang draws them.
[[vk::binding(17, 0)]]
Texture2D<float4> surfaceNormals;

// The most boxes of changes a frame gives the store, as GpuSplitStore.MostChanges.
static const uint MostSplitChanges = 16u;

// The boxes of the world whose surfaces or light changed at the frame, in the store's places, x of
// count how many, the least corner of each in low and the greatest in high
// (GlobalIlluminationRenderer.SplitChanges).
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

// The rays' sums along each way, laid out by the store's shape (splitSums), the light's after the
// boxes of changes and the rays' after them (StoreSums).
#if defined(RAY_QUERY)
[[vk::binding(22, 0)]]
#else
[[vk::binding(19, 0)]]
#endif
RWStructuredBuffer<Atomic<uint>> sumsLight;

#if defined(RAY_QUERY)
[[vk::binding(23, 0)]]
#else
[[vk::binding(20, 0)]]
#endif
RWStructuredBuffer<Atomic<uint>> sumsRays;

// The frame's changes as the store's light takes them, each way whose rays may cross a box letting
// what it kept go (keepSplitLight).
struct FrameChanges : ISplitChanges
{
    uint changes() { return min(changed.count.x, MostSplitChanges); }

    float3 changeLow(uint k) { return changed.low[k].xyz; }

    float3 changeHigh(uint k) { return changed.high[k].xyz; }
}

struct SplitPush
{
    // x: the pass, as computeMain numbers them. y: the cascade the pass runs over.
    uint4 pass;
    // x: the most probes of the finest cascade the store holds. y: its cascades. z: 1 where each
    // way starts again from the frame once its frames disagree with its light (gi.split_agree).
    uint4 shape;
    // x: the finest cascade's spacing.
    float4 spacing;
    // xyz: the frame's origin against the store's, added to a place of the frame to give the
    // store's place.
    float4 origin;
};

[[vk::push_constant]]
ConstantBuffer<SplitPush> push;

// The window's pixels' points as the module's passes take them, a pixel an index, row by row,
// each read from the window's depth as gi_surface.slang reads its own (WindowPoints).
struct DepthPoints : IVisiblePoints
{
    uint2 pixelOf(uint index) { return uint2(index % uint(view.sizes.z), index / uint(view.sizes.z)); }

    // The middle of the depth's texel the pixel's middle falls in.
    float2 uvOf(uint index)
    {
        float2 pixel = float2(pixelOf(index)) + 0.5;
        return (floor(pixel / view.sizes.zw * view.sizes.xy) + 0.5) / view.sizes.xy;
    }

    float depthOf(uint index) { return depth.SampleLevel(uvOf(index), 0).r; }

    bool seenAt(uint index) { return depthOf(index) < 1.0; }

    float3 placeAt(uint index) { return screenWorld(camera(), uvOf(index), depthOf(index)) + push.origin.xyz; }

    // The surface's own normal where the model pass drew it, and else the depth's.
    float3 normalAt(uint index)
    {
        float2 uv = uvOf(index);
        float4 given = surfaceNormals.Load(int3(int2(uv * view.sizes.xy), 0));
        return given.w > 0.5 ? normalize(given.xyz) : depthNormal(uv, fromEyeAt(uv, depthOf(index)));
    }

    // The point's distance from the eye, which the gather keeps beside its light.
    float distanceAt(uint index) { return length(fromEyeAt(uvOf(index), depthOf(index))); }

    // The split gather keeps the light the point takes, the irradiance, as the dense gather does,
    // and the model pass reads it over pi.
    void keepTaken(uint index, float3 taken) { gathered[pixelOf(index)] = float4(taken / Pi, distanceAt(index)); }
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

// A part of a point's ray, or a ray by which a point or a probe sees a probe about it, the first of
// the window's meshes it meets where the device traces rays and else the first surface of the field
// it marches to, the face shaded by its own normal, color and gloss or by the field's. Through the
// meshes a part that meets none passes, as the coarsest cascade's sky stands past its last
// interval. Through the field a part that meets none and ends past every cascade of the field has
// left the world, the field's march not saying where, and a part whose march the module's count of
// steps cuts short of its end ends where its last step stood (RayCapped), as the module's own march
// ends a ray it caps.
struct WindowHits : IRayHits
{
    SplitFrame frame;
    SplitStore shape;
    // Whether a hit's light is read, as the passes that trace rays read it (addSeenRay). A pass
    // that reads where a ray ends alone leaves it unset, so its hits are neither shaded nor ask
    // for a probe.
    bool lit;
    // Whether a lit hit asks for the probe it reads (askHitProbe), as the seen points' rays' hits
    // do and a seeded probe's own rays' hits (traceSeedRays) do not.
    bool asks;

    // The light a hit at the frame's place p on a face facing n of a paint and a gloss sends back
    // along way, its own and what it reflects by reflectedShare of the light the store's probes
    // give it (splitHitLight), the grid's bounce at zero, the probe it reads that light from asked
    // for the frame after where it asks (askHitProbe).
    float3 litBy(float3 own, float3 p, float3 n, float3 paint, float2 gloss, float3 way)
    {
        StoreUints store = { uints };
        StoreLightHalves kept = { lightOwn, lightMerged, splitLightFirst(shape, shape.cascades) };
        float3 q = p + push.origin.xyz;
        if (asks)
            askHitProbe(store, frame, shape, q, n);
        float3 taken = splitHitLight(store, kept, frame, shape, q, n);
        return own + reflectedShare(paint, gloss, dot(n, -way)) * taken / Pi * lights.counts.z;
    }

    ProbeRay along(float3 from, float3 way, float start, float end)
    {
        // The ray's start in the frame's places, as the meshes and the field stand in them.
        float3 origin = from - push.origin.xyz;
        ProbeRay ray;
        ray.ended = RayPast;
        ray.t = end;
        ray.carried = 1.0;
        ray.light = float3(0.0);
        float3 own;
#if defined(RAY_QUERY)
        float3 n, color;
        float2 gloss;
        float t = meshHit(origin + way * start, way, end - start, n, color, gloss);
        if (t >= 0.0)
        {
            ray.ended = RayMet;
            ray.t = start + t;
            if (lit)
            {
                float3 p = origin + way * ray.t;
                shadeProbeHitAt(sceneField, fieldInfo, fieldInfo, fieldAlbedo, fieldGlow, lights, bounced, bouncedAtSurface, p, n, color, gloss, way,
                    view.trace.y, view.trace.z, view.trace.w, float3(0.0), MeshSun(), own);
                ray.light = litBy(own, p, n, color, gloss, way);
            }
        }
#else
        // The field's march meets the surface a ray leaves within a band of the field's own about
        // it, which the module's start off the surface does not know, so the march begins half a
        // cell of the field along the way at least. From a whole cell along it passed a wall that
        // stood within a cell of where the ray began, and the floor behind the wall took the light
        // of the lamp the wall hid from it.
        CountedSteps steps;
        steps.t = -1.0;
        steps.taken = 0;
        float t = traceFieldSheets(FieldOf<SheetVolume>(SheetVolume(sceneField, fieldSecond), fieldInfo), origin, way,
            max(start, 0.5 * fieldCell(fieldInfo, origin)), end, steps);
        if (t >= 0.0)
        {
            ray.ended = RayMet;
            ray.t = t;
            if (lit)
            {
                float3 p = origin + way * t, n;
                shadeProbeHitN(sceneField, SheetVolume(sceneField, fieldSecond), fieldInfo, fieldInfo, fieldAlbedo, fieldFaces, fieldGlow, lights,
                    bounced, bouncedAtSurface, bounced, p, way, view.trace.y, view.trace.z, view.trace.w, true, float3(0.0), FieldSun(), own, n);
                float2 gloss;
                float3 paint = surfaceFacing(fieldFaces, fieldAlbedo, fieldInfo, p, n, gloss);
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
// for it, as the screen's probes take it.
struct WindowSky : ISky
{
    float3 skyAlong(float3 way) { return lights.sky.w > 0.5 ? environment.SampleLevel(way, 0).rgb * lights.sky.rgb : lights.sky.rgb; }
}

// The passes of a frame in the order the module runs them, each a thread an index of what it runs
// over, 1024 groups of 64 a row of the dispatch. Pass 0 empties the table over four slots a probe
// and counts the probes by how long ago each was asked for, 1 keeps those asked for within the
// frames their pool has room for over the entries, 2 asks for the finest probe each seen point adds
// its rays to over the pixels, 3 asks for a cascade's probes from the one below over that cascade's
// entries, 4 traces the seen points' rays over the pixels, 5 keeps the ways' light over every
// cascade's ways, letting go the light of each whose rays may cross a box the frame changed, 6
// merges a cascade's light over its ways from the coarsest down, marching the field across the gap
// to each probe above, 7 gathers onto the pixels from the finest probes, and 8 reads each pixel's
// gather by its causes where gi.split_cause asks. Passes 10 and 11 run after 4 over the table's
// slots, 10 counting the seeds the hits of the seen points' rays asked for by their order and 11
// taking an entry of the finest pool for each it has room for, so the same seeds are taken in any
// order the threads run. Pass 9 runs after them and traces the rays of the finest probes holding a
// seed over their ways, their own hits seeding none.
[shader("compute")]
[numthreads(64, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID)
{
    uint index = id.y * 65536u + id.x;
    uint pass = push.pass.x, cascade = push.pass.y;
    SplitFrame at = { view.eye.xyz + push.origin.xyz, uint(lights.counts.y) };
    SplitStore shape = { push.shape.x, push.spacing.x, push.shape.y };
    StoreUints store = { uints };
    StoreSums sums = { sumsLight, sumsRays };
    StoreLightHalves kept = { lightOwn, lightMerged, splitLightFirst(shape, shape.cascades) };
    DepthPoints points;
    WindowHits hits = { at, shape, pass == 4u || pass == 9u, pass == 4u };
    WindowSky sky;
    bool pixel = index < uint(view.sizes.z) * uint(view.sizes.w);
    if (pass == 0u)
        clearSplitTable(store, at, shape, index);
    else if (pass == 1u)
        keepSplitProbes(store, at, shape, index);
    else if (pass == 2u && pixel)
        askSeenProbes(points, hits, store, at, shape, index);
    else if (pass == 3u)
        askCascadeProbes(store, at, shape, cascade, index);
    else if (pass == 4u && pixel)
        traceSeenRays(points, hits, sky, store, sums, at, shape, index);
    else if (pass == 10u)
        countSeedAsks(store, at, shape, index);
    else if (pass == 11u)
        takeSeedAsks(store, at, shape, index);
    else if (pass == 9u)
        traceSeedRays(hits, sky, store, sums, at, shape, index);
    else if (pass == 5u)
    {
        FrameChanges changes;
        keepSplitLight(store, sums, kept, at, shape, index, push.shape.z != 0u ? SplitAgreeSpread : 0.0, changes);
    }
    else if (pass == 6u)
        mergeSplitCascade(hits, store, kept, sky, at, shape, cascade, index);
    else if (pass == 7u && pixel)
    {
        if (!points.seenAt(index))
            gathered[points.pixelOf(index)] = float4(-1.0);
        else if (!splitHolds(at, shape, points.placeAt(index)))
            gathered[points.pixelOf(index)] = float4(float3(-1.0), points.distanceAt(index));
        else
            gatherSurface(hits, store, kept, at, shape, points, index);
    }
    else if (pass == 8u && pixel)
        causes[points.pixelOf(index)] = points.seenAt(index)
            ? splitGatherCause(hits, store, kept, at, shape, points.placeAt(index), points.normalAt(index)) : float4(-1.0);
}

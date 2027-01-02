using System.Numerics;
using RadianceCascades;
using static Engine.Illumination;

namespace Engine;

internal sealed partial class GlobalIlluminationRenderer
{
    // The window's surfaces lit by the split cascades, or none.
    private GpuSurfaceGather? _surface;

    // The split cascades' store, kept from frame to frame, or none.
    private GpuSplitStore? _split;

    // The store's origin in the numbers of the world before every step a program moved it by,
    // which follows the eye the store's frames run about while the store is kept, or none before
    // its first frame.
    private FrameOrigin? _splitOrigin;

    /// <summary>The split cascades' store's shape, the module's defaults.</summary>
    internal static readonly SplitStoreShape SplitShape = new();

    /// <summary>The window's surfaces' gathered light, or none where no gather runs.</summary>
    internal GpuSurfaceGather? Surface => _surface;

    /// <summary>
    /// The split cascades' store, or none where the device makes no stage for it or the field is
    /// not yet whole.
    /// </summary>
    internal GpuSplitStore? Split => _split;

    /// <summary>
    /// The split cascades' store's origin in the numbers of the world before every step a program
    /// moved it by, or none before the store's first frame.
    /// </summary>
    internal FrameOrigin? SplitOrigin => _splitOrigin;

    // The views drawn beside the window through cameras of their own whose pixels the split
    // cascades' store gathers, a render target's or a reflection probe's face's, by id, each kept
    // from the frame it was drawn in, so its points ask for probes and trace their rays in the
    // window's frame after, and let go once a frame passes it is not drawn in.
    private readonly Dictionary<int, SplitViewState> _splitViews = [];

    // What the window's frame of the split cascades ran with, the frame, the window's eye and the
    // frame's origin in the store's places, the frame's origin against the eye, which the passes
    // take every place but the eye against, the field and the environment, which a view gathered
    // after it reads the store through, or none where it did not run.
    private (long Frame, Vector3 Eye, Vector3 Origin, Vector3 FromEye, GpuSceneField Field, IImageView Environment, ISampler EnvironmentSampler)? _splitRan;

    // The frame the split's frame ran or was ready to run in, its store made or the field whole,
    // whose views drawn after are kept for the frame after.
    private long _splitHoldsAt = -1;

    // A view the split's store, the swept light or the voxels light, its gathered light, the
    // depth with its normals its pass was drawn over, its camera with its inverse and eye, its
    // pixels and the frame it was drawn in.
    private sealed class SplitViewState(GpuSurfaceGather surface) : IDisposable
    {
        public GpuSurfaceGather Surface { get; } = surface;
        public required WindowDepth Depth { get; set; }
        public Matrix4x4 Camera { get; set; }
        public Matrix4x4 Inverse { get; set; }
        public Vector3 Eye { get; set; }
        public ViewEye? Seen { get; set; }
        public long Drawn { get; set; }

        public void Dispose() => Surface.Dispose();
    }

    /// <inheritdoc />
    public float SplitReach(RenderWorld renderWorld, IGraphicsDevice device) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is null || device is not GraphicsDevice made || Sweeps(renderWorld, made) ? 0
        : LightsVoxels(renderWorld, made) ? Engine.VoxelBoxes.Reach(GpuVoxelStore.Form)
        : GlobalIlluminationStages.Of(made).SplitsCascades ? (float)GpuSplitStore.Reach(SplitShape) : 0;

    /// <inheritdoc />
    public bool OccludesGathered(RenderWorld renderWorld, IGraphicsDevice device) => device is GraphicsDevice made && LightsVoxels(renderWorld, made);

    /// <inheritdoc />
    public bool GathersViews => GathersSwept || GathersSplit || GathersVoxels;

    private bool GathersSplit => _splitRan?.Frame == _frame && _split is not null;

    /// <inheritdoc />
    public SplitStoreRead? StoreRead => GathersSplit && _splitRan is { } ran && _split is { } store
        ? new SplitStoreRead(store.Uints, store.Light, store.Merged, store.Shape.Slots, store.Shape.Spacing, store.Shape.Cascades, ran.Eye, ran.Origin)
        : null;

    /// <inheritdoc />
    public void GatherView(RenderContext renderContext, RenderWorld renderWorld, int id, int lights, WindowDepth depth, Extent2D size, Matrix4x4 camera,
        bool gather)
    {
        if (renderContext.Device is not GraphicsDevice device || _lights is null) return;
        if (HoldView(renderContext, renderWorld, device, id, depth, size, camera, gather) is not { } surface) return;
        var targets = renderWorld.TryGet<TargetIllumination>();
        if (targets is null) renderWorld.Set(targets = new TargetIllumination());
        var field = GathersSwept ? _sweptRan!.Value.Scene.Field : GathersVoxels ? _voxelRan!.Value.Field : _splitRan!.Value.Field;
        targets.ByTarget[lights] = new IlluminationBinding(_lights, field, _glowInGather ? 0 : _glowMarched, surface);
    }

    // Keeps view id, drawn this frame through camera over depth, size of its pixels, for its points
    // to ask for the split store's probes and trace their rays in the window's frame after, and
    // where gather asks gathers its points from the store as the window's frame of it left it,
    // returning its gathered light, or none where it gathered none, the window's frame not run. The
    // swept light is read for a view as it is drawn. The voxels' light is read for it whether or
    // not gather asks, since its points ask for their cells as they are read, and its occlusion
    // darkens what bounced.
    private GpuSurfaceGather? HoldView(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, int id, WindowDepth depth,
        Extent2D size, Matrix4x4 camera, bool gather, IImageView? occlusion = null)
    {
        var (swept, voxels) = (GathersSwept, _voxelFrames is not null);
        var split = !swept && !voxels;
        if (!swept && _splitHoldsAt != _frame || !Matrix4x4.Invert(camera, out var inverse)) return null;
        if (!split) size = depth.Extent;
        if (!_splitViews.TryGetValue(id, out var state) || !Fits(state.Surface, depth.Extent, size, split))
        {
            if (state is not null) _retired.Add((_frame, state));
            // Cleared by the frame's own commands, as a probe's faces are each made again in every
            // capture, so none waits on the device.
            state = _splitViews[id] = new SplitViewState(GpuSurfaceGather.Create(device, depth.Extent.Width, depth.Extent.Height, size, causes: false,
                renderContext.CommandBuffer, split)) { Depth = depth };
        }
        // The eye the frame noted the camera with, or the middle of its near plane.
        var seen = renderWorld.TryGet<ModelDrawList>()?.EyeOf(camera);
        var near = Vector4.Transform(new Vector4(0, 0, 0, 1), inverse);
        (state.Depth, state.Camera, state.Inverse, state.Seen, state.Drawn) = (depth, camera, inverse, seen, _frame);
        state.Eye = seen?.Eye ?? new Vector3(near.X, near.Y, near.Z) / near.W;
        if (!gather && !voxels || !GathersViews) return null;
        var origin = renderWorld.TryGet<RenderOrigin>();
        var bytes = ViewBytes(camera, inverse, state.Eye, seen, depth.Extent, size, origin);
        if (voxels)
        {
            LightView(renderContext, device, new GlobalIlluminationStages.SplitView(state.Surface, depth.View, depth.Sampler, depth.Normals, bytes), state.Eye,
                occlusion, counts: id >= ModelRenderer.ProbeFaceViews && id < ModelRenderer.ProbeFaceViews + 6);
            return gather ? state.Surface : null;
        }
        if (swept)
        {
            _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordSweptView(renderContext.CommandBuffer, _sweep!, _sweptRan!.Value.Scene,
                new GlobalIlluminationStages.SplitView(state.Surface, depth.View, depth.Sampler, depth.Normals, bytes), "gi_sweep_view")));
            return state.Surface;
        }
        var ran = _splitRan!.Value;
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordSplitView(renderContext.CommandBuffer, _lights!, state.Surface, _split!, ran.Field,
            depth.View, depth.Sampler, depth.Normals, bytes, ran.Environment, ran.EnvironmentSampler, _rays, _frame, ran.FromEye, ran.Eye, glowing: _glowMarched > 0)));
        return state.Surface;
    }

    // Whether a gather is of that size for a view of those pixels and holds what the method that
    // gathers it writes.
    private static bool Fits(GpuSurfaceGather surface, Extent2D size, Extent2D pixels, bool split, bool causes = false) =>
        (surface.Width, surface.Height, surface.Pixels, surface.Corners is not null, surface.Causes is not null) == (size.Width, size.Height, pixels, split, causes);

    // Lets the views go that were drawn longer ago than the frame before.
    private void DropViews()
    {
        foreach (var (id, state) in _splitViews)
            if (state.Drawn < _frame - 1)
            {
                _retired.Add((_frame, state));
                _splitViews.Remove(id);
            }
    }

    // The views kept the frame before, each with its camera's bytes made again against this
    // frame's origin, whose points ask for the split store's probes and trace their rays in this
    // frame's window's frame of them, those drawn longer ago let go.
    private List<GlobalIlluminationStages.SplitView> HeldSplitViews(RenderOrigin origin)
    {
        DropViews();
        var held = new List<GlobalIlluminationStages.SplitView>();
        foreach (var state in _splitViews.Values) held.Add(Held(state, origin));
        return held;
    }

    // A view kept the frame before, its camera's bytes made again against this frame's origin.
    private GlobalIlluminationStages.SplitView Held(SplitViewState state, RenderOrigin origin) => new(state.Surface, state.Depth.View, state.Depth.Sampler,
        state.Depth.Normals, ViewBytes(state.Camera, state.Inverse, state.Eye, state.Seen, state.Depth.Extent, state.Surface.Pixels, origin));

    // The window as a view the split, the swept light or the light in the voxels gathers, its
    // gather made anew where the one it has does not fit, each point read from the window's depth
    // through its camera without temporal antialiasing's move, as the occlusion reads it, or
    // none, its gather let go, where the window has no depth or no camera of its own.
    private GlobalIlluminationStages.SplitView? WindowGather(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, bool split,
        bool causes = false)
    {
        if (renderWorld.TryGet<WindowDepth>() is not { } depth || renderWorld.TryGet<WindowView>() is not { } window
            || renderWorld.TryGet<SwapchainTarget>() is not { } swapchain || !Matrix4x4.Invert(window.Unjittered, out var inverse))
        {
            if (_surface is not null) _retired.Add((_frame, _surface));
            _surface = null;
            return null;
        }
        var pixels = split ? swapchain.Extent : depth.Extent;
        if (_surface is null || !Fits(_surface, depth.Extent, pixels, split, causes))
        {
            if (_surface is not null) _retired.Add((_frame, _surface));
            // Cleared by the frame's own commands, as the views' gathers are, so the frame that
            // first gathers the window or meets it resized waits on no submit of its own.
            _surface = GpuSurfaceGather.Create(device, depth.Extent.Width, depth.Extent.Height, pixels, causes, renderContext.CommandBuffer, split);
        }
        var seen = window.Turned is { } turned ? new ViewEye(window.Eye, turned * window.Back) : (ViewEye?)null;
        return new GlobalIlluminationStages.SplitView(_surface, depth.View, depth.Sampler, depth.Normals,
            ViewBytes(window.Unjittered, inverse, window.Eye, seen, depth.Extent, pixels, renderWorld.TryGet<RenderOrigin>()));
    }

    // Runs the split cascades over the window where it has a depth, and lets the gather go
    // otherwise. Where the window has no camera of its own the split's frame runs over the first
    // view kept the frame before in its place, as where a program draws its scene into a render
    // texture alone. A device that makes no split stage gathers nothing, its frames lit by the
    // light from beyond the probes alone.
    private void GatherSurfaces(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, GpuSceneField field, IImageView environment,
        ISampler environmentSampler)
    {
        // The light swept through the field takes the split's place.
        if (Sweeps(renderWorld, device))
        {
            if (_split is not null) RetireSplit();
            RetireVoxels();
            DropViews();
            RunSweep(renderContext, renderWorld, device, field, environment, environmentSampler);
            return;
        }
        RetireSweep(renderWorld.TryGet<SceneFieldRenderer>()?.Plan);
        // And so does the light in the voxels.
        if (LightsVoxels(renderWorld, device))
        {
            if (_split is not null) RetireSplit();
            DropViews();
            RunVoxels(renderContext, renderWorld, device, field, environment, environmentSampler);
            return;
        }
        RetireVoxels();
        var settings = renderWorld.TryGet<GlobalIlluminationSettings>()!;
        if (settings.SplitEmptied)
        {
            settings.SplitEmptied = false;
            // Emptied where it stands, since a store let go keeps its memory until no frame in
            // flight reads it and the one made in its place would stand beside it until then.
            if (_split is { } store && renderWorld.TryGet<SceneFieldRenderer>()?.Plan is { Whole: true })
            {
                ForgetSplit();
                store.Empty(device, renderContext.CommandBuffer);
            }
            else RetireSplit();
        }
        // A way of the split's keeps the mean of its rays, and a ray marched through a field that
        // does not yet hold the scene meets none of it, so the store is made once the field is
        // whole, every view taking the light from beyond the probes alone until then.
        var waits = _split is null && renderWorld.TryGet<SceneFieldRenderer>()?.Plan is not { Whole: true };
        if (!GlobalIlluminationStages.Of(device).SplitsCascades || waits)
        {
            if (_surface is not null) _retired.Add((_frame, _surface));
            _surface = null;
            RetireSplit();
            return;
        }
        // The views drawn this frame are kept for the split's frame after.
        _splitHoldsAt = _frame;
        var origin = renderWorld.TryGet<RenderOrigin>();
        if (WindowGather(renderContext, renderWorld, device, split: true, settings.SplitCauseRead) is { } first)
        {
            RunSplit(renderContext, renderWorld, device, field, environment, environmentSampler, origin, renderWorld.TryGet<WindowView>()!.Eye, first,
                HeldSplitViews(origin));
            return;
        }
        // No window's points, the first view kept takes their place, its gather made again over
        // its own depth as it is drawn after, and the store is kept while no view is.
        var held = HeldSplitViews(origin);
        if (held.Count > 0 && SplitEyeIn(renderWorld) is { } eye)
            RunSplit(renderContext, renderWorld, device, field, environment, environmentSampler, origin, eye, held[0], held[1..]);
    }

    // Records the split cascades' frame about eye over the points of first and of others.
    private void RunSplit(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, GpuSceneField field, IImageView environment,
        ISampler environmentSampler, RenderOrigin origin, Vector3 eye, GlobalIlluminationStages.SplitView first, List<GlobalIlluminationStages.SplitView> others)
    {
        _split ??= GpuSplitStore.Create(device, SplitShape, renderContext.CommandBuffer);
        // The store's origin follows the eye in the numbers of the world before every step a
        // program moved it by (WorldMoved), so a moved world keeps its probes in place. The store
        // holds its probes about the eye, which the views drawn after it gather about too.
        var before = renderWorld.TryGet<WorldMoved>() is { Total: var total } ? origin.Less(total) : origin;
        var near = origin.Against(eye);
        var (storeAt, steps) = GpuSplitStore.OriginFollowing(SplitShape, _splitOrigin, before.X + near.X, before.Y + near.Y, before.Z + near.Z);
        _splitOrigin = storeAt;
        var storeOrigin = storeAt.Against(before.X, before.Y, before.Z);
        var storeEye = near + storeOrigin;
        // Every place but the eye goes to the passes against the store's origin moved to the eye
        // (FrameOrigin.AtEye), so a place near the eye rounds as one near the frame's origin
        // however far the store's origin lies.
        var fromEye = storeAt.AtEye(storeEye).Against(before.X, before.Y, before.Z);
        if (GlobalIlluminationStages.Of(device).TakeBehind(_rays is not null) is { } behind) _retired.Add((_frame, behind));
        // A hit takes the glow lights in closed form where the pixels march to them, so with none
        // marched to, the rays are traced by the kernels built without them.
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordSplitGather(renderContext.CommandBuffer, _lights!, first.Surface, _split, field, first.Depth,
            first.DepthSampler, first.Normals, first.View, environment, environmentSampler, _rays, _frame, fromEye, storeEye,
            GpuSplitStore.ChangesOf(TakeSplitChanges(renderWorld, origin), fromEye), others,
            glowing: _glowMarched > 0, steps: steps, rest: renderWorld.TryGet<GlobalIlluminationSettings>()!.SplitRest)));
        _splitRan = (_frame, storeEye, storeOrigin, fromEye, field, environment, environmentSampler);
    }

    // Lets the split cascades' store go once no frame in flight reads it, with the views it
    // gathered.
    private void RetireSplit()
    {
        if (_split is not null) _retired.Add((_frame, _split));
        _split = null;
        ForgetSplit();
    }

    // Forgets where the split cascades' store stood and what it was told, and lets go the views it
    // gathered once no frame in flight reads them.
    private void ForgetSplit()
    {
        _splitOrigin = null;
        _splitRan = null;
        ForgetSplitChanges();
        ForgetViews();
    }

    // Lets go the views drawn beside the window once no frame in flight reads them.
    private void ForgetViews()
    {
        foreach (var state in _splitViews.Values) _retired.Add((_frame, state));
        _splitViews.Clear();
    }
}

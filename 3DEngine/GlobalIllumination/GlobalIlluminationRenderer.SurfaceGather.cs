using System.Numerics;
using RadianceCascades;
using static Engine.Illumination;

namespace Engine;

internal sealed partial class GlobalIlluminationRenderer
{
    // The window's surfaces lit by the module's gather where gi.surface asks, or by its split
    // cascades where gi.layout split asks, or none.
    private GpuSurfaceGather? _surface;

    // The split cascades' store where gi.layout split asks, kept from frame to frame, or none.
    private GpuSplitStore? _split;

    /// <summary>The split cascades' store's shape, the module's defaults.</summary>
    internal static readonly SplitStoreShape SplitShape = new();

    /// <summary>The window's surfaces' gathered light, or none where no gather runs.</summary>
    internal GpuSurfaceGather? Surface => _surface;

    /// <summary>The split cascades' store, or none where the probes are not split.</summary>
    internal GpuSplitStore? Split => _split;

    // The views drawn beside the window through cameras of their own whose pixels the split
    // cascades' store gathers, a render target's or a reflection probe's face's, by id, each kept
    // from the frame it was drawn in, so its points ask for probes and trace their rays in the
    // window's frame after, and let go once a frame passes it is not drawn in.
    private readonly Dictionary<int, SplitViewState> _splitViews = [];

    // What the window's frame of the split cascades ran with, the frame, the window's eye and the
    // frame's origin in the store's places, the field and the environment, which a view gathered
    // after it reads the store through, or none where it did not run.
    private (long Frame, Vector3 Eye, Vector3 Origin, GpuSceneField Field, IImageView Environment, ISampler EnvironmentSampler)? _splitRan;

    // The frame the split's frame ran or was ready to run in, its store made or the field whole,
    // whose views drawn after are kept for the frame after.
    private long _splitHoldsAt = -1;

    // A view the split's store gathers, its gathered light, the depth with its normals its pass was
    // drawn over, its camera with its inverse and eye, its pixels and the frame it was drawn in.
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
        renderWorld.TryGet<GlobalIlluminationSettings>() is { Layout: ProbeLayout.Split } && device is GraphicsDevice made
        && GlobalIlluminationStages.Of(made).SplitsCascades ? (float)GpuSplitStore.Reach(SplitShape) : 0;

    /// <inheritdoc />
    public bool GathersViews => _splitRan?.Frame == _frame && _split is not null;

    /// <inheritdoc />
    public SplitStoreRead? StoreRead => GathersViews && _splitRan is { } ran && _split is { } store
        ? new SplitStoreRead(store.Uints, store.Light, store.Merged, store.Shape.Slots, store.Shape.Spacing, store.Shape.Cascades, ran.Eye, ran.Origin)
        : null;

    /// <inheritdoc />
    public void GatherView(RenderContext renderContext, RenderWorld renderWorld, int id, int lights, WindowDepth depth, Extent2D size, Matrix4x4 camera,
        bool gather)
    {
        if (renderContext.Device is not GraphicsDevice device || _gi is null || _lights is null) return;
        if (HoldSplitView(renderContext, renderWorld, device, id, depth, size, camera, gather) is not { } surface) return;
        var targets = renderWorld.TryGet<TargetIllumination>();
        if (targets is null) renderWorld.Set(targets = new TargetIllumination());
        targets.ByTarget[lights] = new IlluminationBinding(_gi, _lights, _splitRan!.Value.Field, null, depth, GlowLights: _glowCount, Surface: surface);
    }

    // Keeps view id, drawn this frame through camera over depth, size of its pixels, for its points
    // to ask for the split store's probes and trace their rays in the window's frame after, and
    // where gather asks gathers its pixels from the store as the window's frame of it left it,
    // returning its gathered light, or none where it gathered none, the window's frame not run.
    private GpuSurfaceGather? HoldSplitView(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, int id, WindowDepth depth,
        Extent2D size, Matrix4x4 camera, bool gather)
    {
        if (_splitHoldsAt != _frame || !Matrix4x4.Invert(camera, out var inverse)) return null;
        if (!_splitViews.TryGetValue(id, out var state) || state.Surface.Width != size.Width || state.Surface.Height != size.Height)
        {
            if (state is not null) _retired.Add((_frame, state));
            // Cleared by the frame's own commands, as a probe's faces are each made again in every
            // capture, so none waits on the device.
            state = _splitViews[id] = new SplitViewState(GpuSurfaceGather.Create(device, size.Width, size.Height, causes: false,
                renderContext.CommandBuffer)) { Depth = depth };
        }
        // The eye the frame noted the camera with, or the middle of its near plane.
        var seen = renderWorld.TryGet<ModelDrawList>()?.EyeOf(camera);
        var near = Vector4.Transform(new Vector4(0, 0, 0, 1), inverse);
        (state.Depth, state.Camera, state.Inverse, state.Seen, state.Drawn) = (depth, camera, inverse, seen, _frame);
        state.Eye = seen?.Eye ?? new Vector3(near.X, near.Y, near.Z) / near.W;
        if (!gather || !GathersViews || _splitRan is not { } ran) return null;
        var origin = renderWorld.TryGet<RenderOrigin>();
        var bytes = ViewBytes(camera, inverse, state.Eye, seen, null, depth.Extent, size, Vector2.Zero, null, origin, renderWorld.TryGet<GlobalIlluminationSettings>());
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordSplitView(renderContext.CommandBuffer, _lights!, state.Surface, _split!, ran.Field,
            depth.View, depth.Sampler, depth.Normals, bytes, ran.Environment, ran.EnvironmentSampler, _rays, ran.Origin, ran.Eye)));
        return state.Surface;
    }

    // The views kept the frame before, each with its camera's bytes made again against this
    // frame's origin, whose points ask for the split store's probes and trace their rays in this
    // frame's window's frame of them, those drawn longer ago let go.
    private List<GlobalIlluminationStages.SplitView> HeldSplitViews(RenderOrigin origin, GlobalIlluminationSettings? settings)
    {
        var held = new List<GlobalIlluminationStages.SplitView>();
        foreach (var (id, state) in _splitViews)
        {
            if (state.Drawn < _frame - 1)
            {
                _retired.Add((_frame, state));
                _splitViews.Remove(id);
                continue;
            }
            var size = new Extent2D(state.Surface.Width, state.Surface.Height);
            var bytes = ViewBytes(state.Camera, state.Inverse, state.Eye, state.Seen, null, state.Depth.Extent, size, Vector2.Zero, null, origin, settings);
            held.Add(new GlobalIlluminationStages.SplitView(state.Surface, state.Depth.View, state.Depth.Sampler, state.Depth.Normals, bytes));
        }
        return held;
    }

    /// <summary>
    /// Whether the window's surfaces are gathered, by the split cascades where the layout is split
    /// and the device makes their stage (split), by the module's gather where gi.surface asks and
    /// the device makes its stage (gathersSurfaces), and else not, the grid's probes lighting the
    /// window as <see cref="GlobalIlluminationSettings.Layout"/>'s remarks say they do under the
    /// split layout on a device that makes no split stage.
    /// </summary>
    /// <remarks>
    /// The split layout on such a device took the module's gather, which gi.surface had not asked
    /// for, and the tests of the grid's light there read the gather's past their bounds.
    /// </remarks>
    internal static bool GathersWindow(GlobalIlluminationSettings? settings, bool split, bool gathersSurfaces) =>
        split || settings is { SurfaceGather: true } && gathersSurfaces;

    // Lights the window's surfaces by the module's gather after the world's probes are traced and
    // merged, or runs its split cascades over the window where the layout is split, the grid's
    // probes lighting what their rays meet, each pixel's point read from the window's depth
    // through its camera without temporal antialiasing's move, as the screen's probes read it,
    // where the window has a depth, and lets the gather go otherwise. Where the window has no
    // camera of its own the split's frame runs over the first view kept the frame before in its
    // place, as where a program draws its scene into a render texture alone.
    private void GatherSurfaces(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, GpuSceneField field, IImageView environment,
        ISampler environmentSampler)
    {
        var stages = GlobalIlluminationStages.Of(device);
        var settings = renderWorld.TryGet<GlobalIlluminationSettings>();
        var split = settings is { Layout: ProbeLayout.Split } && stages.SplitsCascades;
        if (!split) RetireSplit();
        // A way of the split's keeps the mean of its rays, and a ray marched through a field that
        // does not yet hold the scene meets none of it, so the store is made once the field is
        // whole, every view taking the light from beyond the probes alone until then.
        var waits = split && _split is null && renderWorld.TryGet<SceneFieldRenderer>()?.Plan is not { Whole: true };
        if (_gi is null || !SurfaceGatherOn(renderWorld) || !GathersWindow(settings, split, stages.GathersSurfaces) || waits)
        {
            if (_surface is not null) _retired.Add((_frame, _surface));
            _surface = null;
            RetireSplit();
            return;
        }
        // The views drawn this frame are kept for the split's frame after.
        if (split) _splitHoldsAt = _frame;
        var origin = renderWorld.TryGet<RenderOrigin>();
        if (renderWorld.TryGet<WindowDepth>() is { } depth && renderWorld.TryGet<WindowView>() is { } window
            && renderWorld.TryGet<SwapchainTarget>() is { } swapchain && Matrix4x4.Invert(window.Unjittered, out var inverse))
        {
            var (width, height) = (swapchain.Extent.Width, swapchain.Extent.Height);
            var causes = split && settings!.SplitCauseRead;
            if (_surface is null || _surface.Width != width || _surface.Height != height || (_surface.Causes is not null) != causes)
            {
                if (_surface is not null) _retired.Add((_frame, _surface));
                _surface = GpuSurfaceGather.Create(device, width, height, causes);
            }
            var seen = window.Turned is { } turned ? new ViewEye(window.Eye, turned * window.Back) : (ViewEye?)null;
            var bytes = ViewBytes(window.Unjittered, inverse, window.Eye, seen, null, depth.Extent, swapchain.Extent, Vector2.Zero, null, origin, settings);
            if (split)
                RunSplit(renderContext, renderWorld, device, field, environment, environmentSampler, origin, window.Eye,
                    new GlobalIlluminationStages.SplitView(_surface, depth.View, depth.Sampler, depth.Normals, bytes), HeldSplitViews(origin, settings));
            else
                _retired.Add((_frame, stages.RecordSurfaceGather(renderContext.CommandBuffer, _gi, _surface, field, depth.View, depth.Sampler, bytes)));
            return;
        }
        if (_surface is not null) _retired.Add((_frame, _surface));
        _surface = null;
        if (!split) return;
        // No window's points, the first view kept takes their place, its gather made again over
        // its own depth as it is drawn after, and the store is kept while no view is.
        var held = HeldSplitViews(origin, settings);
        if (held.Count > 0 && SplitEyeIn(renderWorld) is { } eye)
            RunSplit(renderContext, renderWorld, device, field, environment, environmentSampler, origin, eye, held[0], held[1..]);
    }

    // Records the split cascades' frame about eye over the points of first and of others.
    private void RunSplit(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, GpuSceneField field, IImageView environment,
        ISampler environmentSampler, RenderOrigin origin, Vector3 eye, GlobalIlluminationStages.SplitView first, List<GlobalIlluminationStages.SplitView> others)
    {
        _split ??= GpuSplitStore.Create(device, SplitShape);
        // The store holds its probes about the eye, which the views drawn after it gather about
        // too.
        var storeOrigin = GpuSplitStore.OriginAgainst(SplitShape, origin);
        var storeEye = origin.Against(eye) + storeOrigin;
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordSplitGather(renderContext.CommandBuffer, _lights!, first.Surface, _split, field, first.Depth,
            first.DepthSampler, first.Normals, first.View, environment, environmentSampler, _rays, storeOrigin, storeEye,
            GpuSplitStore.ChangesOf(SplitChanges(renderWorld, origin), storeOrigin), renderWorld.TryGet<GlobalIlluminationSettings>()!.SplitAgree, others)));
        _splitRan = (_frame, storeEye, storeOrigin, field, environment, environmentSampler);
    }

    // Lets the split cascades' store go once no frame in flight reads it, with the views it
    // gathered.
    private void RetireSplit()
    {
        if (_split is not null) _retired.Add((_frame, _split));
        _split = null;
        _splitRan = null;
        foreach (var state in _splitViews.Values) _retired.Add((_frame, state));
        _splitViews.Clear();
    }
}

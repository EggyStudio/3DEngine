using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using static Engine.Illumination;

namespace Engine;

/// <summary>
/// Global illumination, as cascades of light probes over the scene's distance field (Radiance
/// Cascades), traced, merged and gathered on the GPU each frame
/// (<see cref="GlobalIlluminationStages.RecordGlobalIllumination"/>), which the model pass adds to
/// the window's light from all around.
/// </summary>
/// <remarks>
/// <para>
/// A cascade's probes lie every <see cref="ProbeSpacing"/> cells of the field's cascade of the same
/// number, as many along each side as <c>gi.side</c> holds for it, eight for the first two and
/// twelve past them unless set, in a box around the field's cascade's middle, so each cascade's
/// probes are twice as far apart as the one before's, and of as many probes cover eight times the
/// room. Each probe's rays cover an interval from as far as the
/// probes are apart to four times that, the first cascade's from the probe itself, so it reaches as
/// far again as the next cascade's interval begins, and each cascade has
/// four times the directions of the one before up to 256, so the far light, which changes slowly
/// across space and quickly across directions, is sampled as it changes.
/// </para>
/// <para>
/// A ray that meets a surface brings back the light the surface sends along it, its color, which
/// the field paints, times the sun's light where the field lets the sun through to it, the point
/// and spot lights', each that casts shadows where the field lets it through too, and the indirect
/// light that reached it the frame before, so each frame adds a bounce, with its emission. A ray of
/// the last cascade that meets nothing brings back the environment map's light, or the ambient
/// lights' where there is none.
/// </para>
/// </remarks>
internal sealed partial class GlobalIlluminationRenderer : IIlluminationPasses, IDisposable
{
    private static readonly ILogger Logger = Log.Category("Engine.GlobalIllumination");

    private GpuIllumination? _gi;
    // The lights the probes' rays and the split cascades' light what they meet by, made with the
    // probes and let go with them.
    private GpuGiLights? _lights;
    private GpuScreenProbes? _screen;
    // Whether the window's screen probes stand for the glow lights alone.
    private bool _screenGlowOnly;

    // The window's camera the screen's probes were last placed through, which their blend finds a
    // probe's place in the frame before by, or null where the probes were laid out again since.
    private (Matrix4x4 ViewProjection, Vector3 Eye, ViewEye? Seen)? _lastScreen;
    // The places the glow lights were written in, kept from frame to frame, and how many there were.
    private readonly GlowPlaces _glowPlaces = new();
    private int _glowCount;
    // Whether some surface drawn this frame lets light through (ModelMaterial.LightThrough), where a
    // frame of none traces the probes' rays with the build that leaves the crossing out.
    private bool _lightThrough;
    // The window's shadow as this frame's shadow pass draws it after the probes' rays, which the
    // frame after's rays read the sun through.
    private FrameShadow? _sunBefore;

    /// <summary>How many emitters are carried as glow lights this frame, and how many of them, those that send the most about the eye, are lit.</summary>
    internal (int Carried, int Lit) Glow => (_glowFound, _glowCount);

    private int _glowFound;
    // The field's cascades built this frame as meshes came or went within them or for the first
    // time, a bit a cascade, and the box around what came or went, where the glow lights' young
    // blends start again.
    private uint _fieldRebuilt;
    private SceneFieldPlan.Box _fieldChanged;
    // How far the screen's probes trace, the first cascade's probes' spacing, this frame.
    private float _screenReach;
    // The frame's settings, whose switches the screen's blend reads.
    private GlobalIlluminationSettings? _switches;

    // A render target's screen probes, its camera the frame before and the frame it was last drawn in.
    private sealed class TargetScreen(GpuScreenProbes screen) : IDisposable
    {
        public GpuScreenProbes Screen { get; } = screen;
        public (Matrix4x4 ViewProjection, Vector3 Eye, ViewEye? Seen)? Last { get; set; }
        public long Drawn { get; set; }
        public bool GlowOnly { get; init; }

        public void Dispose() => Screen.Dispose();
    }

    private readonly Dictionary<int, TargetScreen> _targets = [];
    private GpuReflectionHistory? _history;
    private GpuRayScene? _rays;
    private (GpuSceneField Field, GlobalIllumination Quality, int Cascades, string Sides) _made;
    private CubeMap? _black;
    private long _frame;
    // Where each cascade of the field lay the frame before, which says whether the probes' own light
    // of the frame before is the same probes'.
    private Vector3?[] _origins = [];
    private readonly List<(long Frame, IDisposable Disposable)> _retired = [];

    /// <summary>The probes being traced, or null where light does not bounce.</summary>
    internal GpuIllumination? Probes => _gi;

    /// <summary>The lights the frame's passes read, or null where light does not bounce.</summary>
    internal GpuGiLights? GiLights => _lights;

    /// <summary>Whether each cascade traced half its probes the last frame (<see cref="GlobalIlluminationStages.Halved"/>), which gi.state says.</summary>
    internal IReadOnlyList<bool> Halved => _halved;
    private bool[] _halved = [];

    /// <summary>The screen's probes being placed, or null where none are.</summary>
    internal GpuScreenProbes? Screen => _screen;

    /// <summary>
    /// The window's camera the frame <see cref="KeepFrame"/> last kept the scene of, which a
    /// reflection looks a surface up in that picture by, or null where none is kept.
    /// </summary>
    public Matrix4x4? HistoryViewProjection => HistoryView?.Unjittered;

    /// <inheritdoc />
    public WindowView? HistoryView { get; private set; }

    /// <summary>
    /// The window's meshes for the device's ray tracing, built each frame at the top quality where
    /// the device and the model pass trace rays, or null where none are.
    /// </summary>
    internal GpuRayScene? Rays => _rays;

    /// <inheritdoc />
    public bool TracesRays => _rays is not null;

    // The window's meshes the gather by pixel's rays meet through the device's rays where
    // gi.gather_rays asks and they are built, or null for the field.
    private GpuRayScene? GatherRays(RenderWorld renderWorld) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is { GatherRays: true } ? _rays : null;

    /// <summary>
    /// Whether the screen's probes stand for the glow lights alone this frame, which they do where
    /// they are put in at <see cref="GlobalIllumination.Low"/>, while some glow light is lit.
    /// </summary>
    /// <remarks>
    /// Without them each pixel marches to every glow light in view itself, the model pass's cost
    /// growing with the lights in view, so they are marched to once a tile, as the screen's probes
    /// march to them, and a pixel reads the texels around it, its cost the same however many lights
    /// there are. Unless put in for debugging
    /// (<see cref="GlobalIlluminationSettings.ScreenProbes"/>), they stand for nothing, and each
    /// pixel marches.
    /// </remarks>
    public bool GlowOnly(RenderWorld renderWorld) =>
        _glowCount > 0 && renderWorld.TryGet<GlobalIlluminationSettings>() is { ScreenProbes: true, Quality: GlobalIllumination.Low };

    /// <summary>Traces, merges and gathers the frame's probes, binding them for the model pass, or lets them go where light does not bounce.</summary>
    public void Draw(RenderContext renderContext, RenderWorld renderWorld)
    {
        _frame++;
        for (int i = _retired.Count - 1; i >= 0; i--)
            if (_frame - _retired[i].Frame >= GpuTextures.RetireFrames)
            {
                _retired[i].Disposable.Dispose();
                _retired.RemoveAt(i);
            }
        renderWorld.TryGet<TargetIllumination>()?.ByTarget.Clear();
        _switches = renderWorld.TryGet<GlobalIlluminationSettings>();
        // A target's probes not drawn the frame before are let go, since its history is not the
        // frame before's. A dictionary's entries may be removed while it is read.
        foreach (var (id, state) in _targets)
        {
            if (state.Drawn >= _frame - 1) continue;
            _retired.Add((_frame, state));
            _targets.Remove(id);
        }
        var cascades = CascadesIn(renderWorld);
        if (cascades == 0 || renderContext.Device is not GraphicsDevice device || !GlobalIlluminationStages.Of(device).CanBounceLight
            || renderWorld.TryGet<SceneFieldBinding>() is not { On: true } field || renderWorld.TryGet<SceneFieldSettings>() is not { } fieldSettings)
        {
            Release();
            renderWorld.Remove<IlluminationBinding>();
            return;
        }

        var wanted = renderWorld.TryGet<GlobalIlluminationSettings>()!.Quality;
        var plan = renderWorld.TryGet<SceneFieldRenderer>()?.Plan;
        var origin = renderWorld.TryGet<RenderOrigin>();
        var far = FarIn(renderWorld);
        // The probes a side of each cascade, made again where they change, so a cascade's probes
        // newly held start from none rather than from what a run before left in them.
        var lit = renderWorld.TryGet<GlobalIlluminationSettings>()!;
        var sides = GlobalIlluminationSettings.SidesText(Enumerable.Range(0, cascades).Select(lit.SideOf));
        if (_gi is null || !ReferenceEquals(_made.Field, field.Field) || _made.Quality != wanted || _made.Cascades != cascades || _made.Sides != sides)
        {
            Release();
            var making = Stopwatch.GetTimestamp();
            _gi = GlobalIlluminationStages.Of(device).CreateGlobalIllumination(lit.GridSide(cascades), TexelsFor(wanted, cascades, far), far,
                cycle: wanted == GlobalIllumination.High && device.CanQueryRays);
            _lights = GlobalIlluminationStages.Of(device).CreateLights();
            _made = (field.Field, wanted, cascades, sides);
            Logger.Info($"Global illumination's probes made at {wanted}, {cascades} cascades of {sides} probes a side in a grid of {_gi.Probes}, "
                + $"in {Stopwatch.GetElapsedTime(making).TotalMilliseconds:0} ms.");
        }

        // Each cascade's interval, from its probes' spacing to four times that, the first's from
        // the probe, so a ray reaches as far again as the next cascade's begin. Ending at twice the
        // spacing, where the next cascade's begin, a ray meets nothing short of a surface that the
        // probes of the next cascade nearer it meet before their own interval begins, which the
        // merge takes as dark, and the room loses part of the light the sun's patch on its floor
        // gives it.
        //
        // The last cascade's interval ends at the field's edge, the diagonal of its coarsest
        // cascade, since past it no cascade takes over. Ending at four times its spacing, a ray
        // across a room wider than that ends in mid-air and brings nothing, and at Low, whose last
        // cascade reaches 9.6 units, a probe at the far wall of a room 12 wide reads its face toward
        // the room dimmer than at High, which has a third cascade past it. Its rays go on
        // until they meet a surface or leave the field, and read the sky there as a ray leaving the
        // field does.
        //
        // The far cascade's probes stand in the field's far cascade, their spacing that of its
        // cells, and its interval begins half way along the one before's, as each cascade's does.
        // The cascade before it traces as the last does, on to the far cascade's edge, meeting the
        // far cascade's cells only once its ray has left the counted ones, and bringing the sky
        // where it meets nothing, so it takes no light from the far cascade's probes. Those stand
        // eight of its cells apart, in cells that hold the ground near them as a slab, and merged
        // into the cascade before at four times its spacing they would draw the color out of a pane
        // of colored glass and of a red wall. The far cascade's probes give their light to the
        // pixels past the counted cascades alone.
        var fieldEdge = SceneFieldPlan.Resolution * (plan?.CellOf(plan.Cascades - 1)
            ?? fieldSettings.CellSize * (1 << (Math.Clamp(fieldSettings.Cascades, 1, 8) - 1))) * MathF.Sqrt(3);
        var intervals = new (float Start, float End)[cascades];
        for (int c = 0; c < cascades; c++)
        {
            var spacing = ProbeSpacing * fieldSettings.CellSize * (1 << c);
            var start = c == 0 ? 0 : far && c == cascades - 1 ? 2 * ProbeSpacing * fieldSettings.CellSize * (1 << (c - 1)) : spacing;
            intervals[c] = (start, c == cascades - 1 || far && c == cascades - 2 ? fieldEdge : 4 * spacing);
        }
        // The screen's probes' rays reach twice as far as the world's probes are apart before they
        // take the light from beyond from them, where they end in the finest cascade
        // (gi_screen.slang), so a wall two units before a pillar sees the pillar and the floor lit
        // around it itself where those probes, standing at the pillar's dark face, see the face
        // alone. Reaching as far as the probes are apart, the rays leave the wall behind a pillar
        // beside a lamp too dark, and three and four times as far leave the wall past the pillar
        // too bright.
        _screenReach = 2 * ProbeSpacing * fieldSettings.CellSize;

        var environment = renderWorld.TryGet<EnvironmentMap>() is not null ? renderWorld.TryGet<ModelRenderer>()?.Environment : null;
        _black ??= device.CreateCubeMap(1, 1, new Half[6 * 4]);
        var (view, sampler) = environment is not null ? (environment.View, environment.Sampler) : (_black.View, _black.Sampler);
        var (sunMap, sunSampler, sunShadow) = SunMap(renderWorld, device);
        var lights = Lights(renderWorld, environment is not null, sunShadow);
        // Whether the sun, the sky or a light differs from the frame before's by more than a
        // hundredth, which with a build of the field begins every screen probe's cycle of places
        // again (gi_screen_filter.slang).
        NoteLights(lights);
        _sunBefore = renderWorld.TryGet<FrameShadow>();
        var switches = renderWorld.TryGet<GlobalIlluminationSettings>()!;
        NoteSwitches(switches);

        // Each cascade lying where it lay the frame before, its probes the same, so a probe's own
        // light of the frame before is its own.
        _fieldRebuilt = 0;
        foreach (var build in plan?.Builds ?? [])
            if (build.Changed is { } changed)
            {
                _fieldChanged = _fieldRebuilt == 0 ? changed : _fieldChanged.With(changed);
                _fieldRebuilt |= 1u << build.Cascade;
                _splitChanges.Add(changed.Grown(build.Cell));
            }
        NoteChanged();
        var origins = new Vector3?[cascades];
        var lying = new bool[cascades];
        // And where each lay the frame before, which the rays read the faces of the light that
        // bounced at, since they were gathered there.
        var corners = MemoryMarshal.Cast<byte, Vector4>(lights.AsSpan(64 + 16 * 64, MostCascades * 16));
        for (int c = 0; c < cascades; c++)
        {
            origins[c] = plan?.BuiltOrigin(plan.CascadeOfProbes(c, cascades));
            lying[c] = origins[c] is not null && c < _origins.Length && _origins[c] == origins[c];
            if (c < corners.Length && ((c < _origins.Length ? _origins[c] : null) ?? origins[c]) is { } then)
                corners[c] = new Vector4(then, 0);
        }
        var shifts = Shifts(origins, plan, cascades);
        _origins = origins;
        // The far cascade's probes trace a part of them a frame, and all on a frame it moved, whose
        // probes' light of the frames before lay elsewhere (RecordGlobalIllumination).
        var farPart = far && lying[cascades - 1] ? (int)(_frame % GlobalIlluminationStages.FarParts) : -1;
        _lightThrough = false;
        foreach (var (instance, _) in renderWorld.TryGet<SceneFieldRenderer>()?.Drawn ?? [])
            _lightThrough |= instance.LightThrough > 0 && !switches.ThroughOff;
        GlobalIlluminationStages.Of(device).GlobalIlluminationPassesTimed = switches.PassesTimed;
        RecordRays(renderContext, renderWorld, device, plan);
        // A carried probe's rays move within their texels and meet the meshes through the device's
        // rays at High where it traces them, the field's finest cells missing an arch's edge thinner
        // than they are, which moving rays traced through the field alone pass beside, and
        // elsewhere keep their middles.
        var moving = _gi.CycleOn && _rays is not null && !_lightThrough;
        // A carried probe's cycle is begun again on the frame its rays begin or stop moving, since
        // the merge leaves the cycle as it was while they stand still, holding the light of when
        // they last moved (gi_merge.slang).
        if (_movingBefore is { } was && was != moving) _changedAt = _frame;
        _movingBefore = moving;
        // The coarser cascades trace in halves once a change of the lights or the field has
        // settled, and whole until then, since a half keeping its light of before a light went out
        // hands it back to the traced half through the light past the first bounce, and a room
        // whose panel goes dark at Low keeps a tenth of its light ten frames on.
        var spread = !switches.SpreadOff && !Settling;
        // In a loop, since a lambda reading the frame's locals would be made in every frame,
        // global illumination on or off.
        if (_halved.Length != cascades) _halved = new bool[cascades];
        for (int c = 0; c < cascades; c++)
            _halved[c] = GlobalIlluminationStages.Halved(c, cascades, far ? cascades - 2 : -1, switches.FollowOff ? null : lying, spread);
        PlaceLights(lights, origin, sunShadow?.Origin ?? origin);
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordLights(renderContext.CommandBuffer, _lights!, field.Field, lights, _fieldRebuilt,
            origin.Against(_fieldChanged.Min), origin.Against(_fieldChanged.Max))));
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordGlobalIllumination(renderContext.CommandBuffer, _gi, field.Field, view, sampler, sunMap, sunSampler, _lights!, intervals, ProbeSpacing,
            switches.MergeOff, switches.Alone, switches.Shown is BounceView.Rays or BounceView.Merged, _frame, switches.FollowOff ? null : lying,
            far ? cascades - 2 : -1, _lightThrough, plan is { Whole: true }, farPart, switches.MeshesTraced || moving ? _rays : null, shifts, CarriedShare, CarriedSince, CarriedPhase,
            (moving ? 1u : 0) | (switches.MeshesTraced ? 2u : 0) | (switches.OwnFieldMarched ? 4u : 0) | (switches.OwnPlaceOff ? 0 : 8u) | (switches.FootprintOff ? 16u : 0), spread,
            lit.ShellParts)));

        // The screen's probes, where the window has a depth to stand them on, the first interval
        // theirs. Put in at Low, they stand for the glow lights alone while some are lit, each
        // marching to the lights once a tile and tracing no ray (GlowOnly).
        var quality = renderWorld.TryGet<GlobalIlluminationSettings>()!.Quality;
        var glowOnly = GlowOnly(renderWorld);
        if ((ScreenProbesOn(renderWorld) || glowOnly) && renderWorld.TryGet<WindowDepth>() is { } depth
            && renderWorld.TryGet<WindowView>() is { } window && renderWorld.TryGet<SwapchainTarget>() is { } swapchain
            && Matrix4x4.Invert(window.Unjittered, out var inverse))
        {
            var (width, height, tile) = (swapchain.Extent.Width, swapchain.Extent.Height, TileAt(quality, swapchain.Extent.Height));
            var glowTexel = GpuScreenProbes.GlowTexelAt(height);
            var gather = glowOnly ? 0 : GatherAt(renderWorld);
            if (_screen is null || _screen.Tile != tile || _screen.Across != (width + tile - 1) / tile || _screen.Down != (height + tile - 1) / tile
                || _screenGlowOnly != glowOnly || _screen.GlowTexel != glowTexel || (_screen.Gathered?.Size ?? 0) != gather)
            {
                if (_screen is not null) _retired.Add((_frame, _screen));
                _screen = GpuScreenProbes.Create(device, width, height, tile, glowTexel, gather);
                _screenGlowOnly = glowOnly;
                _lastScreen = null;
            }
            var jitter = JitterAt(_frame, tile);
            // The window's camera without its move, with its eye where the frame noted it.
            var seen = window.Turned is { } turned ? new ViewEye(window.Eye, turned * window.Back) : (ViewEye?)null;
            var bytes = ViewBytes(window.Unjittered, inverse, window.Eye, seen, _screen, depth.Extent, swapchain.Extent, jitter, _lastScreen, origin,
                renderWorld.TryGet<GlobalIlluminationSettings>());
            var screenCascades = ScreenCascades(renderWorld, device, !glowOnly && gather == 0, width, height, tile, view, sampler);
            _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordScreenProbes(renderContext.CommandBuffer, _gi, _lights!, _screen, field.Field, depth.View, depth.Sampler, bytes, _glowCount > 0,
                renderWorld.TryGet<GlobalIlluminationSettings>()?.LoggedScreenProbe ?? -1, glowOnly,
                renderWorld.TryGet<GlobalIlluminationSettings>()?.LoggedScreenProbeNotANumber ?? false, _lightThrough, GatherRays(renderWorld), screenCascades)));
            _lastScreen = (window.Unjittered, window.Eye, seen);
        }
        else
        {
            if (_screen is not null) _retired.Add((_frame, _screen));
            _screen = null;
            _lastScreen = null;
            RetireScreenCascades();
        }

        GatherSurfaces(renderContext, renderWorld, device, field.Field, view, sampler);
        renderWorld.Set(new IlluminationBinding(_gi, _lights!, field.Field, _screen, renderWorld.TryGet<WindowDepth>(), _history, _rays, _glowCount, _surface));
    }

    /// <summary>
    /// Traces, blends and holds the screen's probes of render target <paramref name="id"/>, of
    /// <paramref name="size"/>, as the window's are, stood on the depth at half its size of the
    /// meshes it draws through <paramref name="camera"/> that its occlusion was worked out from
    /// (<see cref="AmbientOcclusionRenderer.DrawTarget"/>), after this frame's world probes and
    /// ahead of its pass, which reads them first as the window's model pass reads its own.
    /// </summary>
    /// <remarks>
    /// Each target has probes and a history of its own, let go the frame after one it is not drawn
    /// in. Where the window's frame of the split cascades ran, the target's pixels are gathered
    /// from their store over its depth, its points asking for probes and tracing their rays in the
    /// window's frame after (<see cref="IIlluminationPasses.GatherView"/>).
    /// </remarks>
    public void DrawTarget(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera)
    {
        if (_gi is null || _lights is null || renderContext.Device is not GraphicsDevice device || renderWorld.TryGet<SceneFieldBinding>() is not { On: true } field
            || renderWorld.TryGet<GlobalIlluminationSettings>() is not { } settings
            || renderWorld.TryGet<TargetOcclusion>()?.Depths.GetValueOrDefault(id) is not { } depth
            || !Matrix4x4.Invert(camera, out var inverse)) return;
        var targets = renderWorld.TryGet<TargetIllumination>();
        if (targets is null) renderWorld.Set(targets = new TargetIllumination());
        var surface = HoldSplitView(renderContext, renderWorld, device, id, depth, size, camera, gather: true);
        // Where the screen's probes are left out the target reads the world's probes alone, and at
        // Low its glow lights from probes standing for them alone while some are lit, as the window.
        var glowOnly = GlowOnly(renderWorld);
        if (!ScreenProbesOn(renderWorld) && !glowOnly)
        {
            if (_targets.Remove(id, out var left)) _retired.Add((_frame, left));
            targets.ByTarget[id] = new IlluminationBinding(_gi, _lights, field.Field, null, depth, GlowLights: _glowCount, Surface: surface);
            return;
        }
        var tile = TileAt(settings.Quality, renderWorld.TryGet<SwapchainTarget>()?.Extent.Height ?? size.Height);
        // A target's glow texels the window's, as its tile is, since the model pass reads one ratio.
        var glowTexel = GpuScreenProbes.GlowTexelAt(renderWorld.TryGet<SwapchainTarget>()?.Extent.Height ?? size.Height);
        var gather = glowOnly ? 0 : GatherAt(renderWorld);
        if (!_targets.TryGetValue(id, out var state) || state.Screen.Tile != tile || state.GlowOnly != glowOnly || state.Screen.GlowTexel != glowTexel
            || state.Screen.Across != (size.Width + tile - 1) / tile || state.Screen.Down != (size.Height + tile - 1) / tile
            || (state.Screen.Gathered?.Size ?? 0) != gather)
        {
            if (state is not null) _retired.Add((_frame, state));
            state = _targets[id] = new TargetScreen(GpuScreenProbes.Create(device, size.Width, size.Height, tile, glowTexel, gather)) { GlowOnly = glowOnly };
        }
        state.Drawn = _frame;
        // The eye the frame noted the camera with, or the middle of its near plane.
        var eye = Vector4.Transform(new Vector4(0, 0, 0, 1), inverse);
        var seen = renderWorld.TryGet<ModelDrawList>()?.EyeOf(camera);
        var at = seen?.Eye ?? new Vector3(eye.X, eye.Y, eye.Z) / eye.W;
        var jitter = JitterAt(_frame, tile);
        var bytes = ViewBytes(camera, inverse, at, seen, state.Screen, depth.Extent, size, jitter, state.Last, renderWorld.TryGet<RenderOrigin>(), settings);
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordScreenProbes(renderContext.CommandBuffer, _gi, _lights, state.Screen, field.Field, depth.View, depth.Sampler, bytes, _glowCount > 0,
            glowOnly: glowOnly, lightThrough: _lightThrough, rays: GatherRays(renderWorld))));
        state.Last = (camera, at, seen);
        targets.ByTarget[id] = new IlluminationBinding(_gi, _lights, field.Field, state.Screen, depth, GlowLights: _glowCount, Surface: surface);
    }

    /// <summary>
    /// Moves what global illumination keeps by place by a whole step a program moved its world by:
    /// the world probes' corners with the field's cascades, so the probes and their light are kept,
    /// the box of what changed in the field, the lights' places the frame before, so the step is no
    /// change of the lights, the glow lights' places, the cameras the screen's probes, the views
    /// the split's store gathers and the reflections' history were made through, and the sun's
    /// map the frame before.
    /// </summary>
    public void Move(WorldStep step)
    {
        for (int c = 0; c < _origins.Length; c++)
            if (_origins[c] is { } corner) _origins[c] = step.Moved(corner);
        _fieldChanged = new SceneFieldPlan.Box(step.Moved(_fieldChanged.Min), step.Moved(_fieldChanged.Max));
        MoveLightSignature(step);
        _glowPlaces.Move(step);
        static (Matrix4x4, Vector3, ViewEye?)? Moved((Matrix4x4 ViewProjection, Vector3 Eye, ViewEye? Seen)? last, WorldStep step) =>
            last is var (viewProjection, eye, seen) ? (step.MovedView(viewProjection), step.Moved(eye), seen is { } noted ? step.Moved(noted) : null) : null;
        _lastScreen = Moved(_lastScreen, step);
        foreach (var state in _targets.Values) state.Last = Moved(state.Last, step);
        foreach (var state in _splitViews.Values)
        {
            (state.Camera, state.Eye, state.Seen) = (step.MovedView(state.Camera), step.Moved(state.Eye), state.Seen is { } noted ? step.Moved(noted) : null);
            if (Matrix4x4.Invert(state.Camera, out var inverse)) state.Inverse = inverse;
        }
        HistoryView = HistoryView?.Moved(step);
        if (_sunBefore is { } sun) _sunBefore = sun with { Origin = new RenderOrigin(sun.Origin.X + step.X, sun.Origin.Y + step.Y, sun.Origin.Z + step.Z) };
    }

    // A view's buffer for the screen's probes, as gi_screen.slang reads it, with its camera both
    // ways and its eye, the probes' tile and how many lie across and down, the first interval's
    // half, the world's probes, their spacing and cascades, the depth's size and the view's, its
    // camera and eye the frame before where the probes were placed then, how far from their tiles'
    // middles the probes march to the glow lights from, how many glow lights there are with the
    // places whose light the frame before had there, and the field's cascades built this frame as
    // meshes came or went within them with the box around those meshes. The matrices lie as they do
    // in memory, which the shaders, reading them column-major, multiply a point by as the CPU does.
    // Each place and matrix is handed against the frame's origin, the frame before's against this
    // frame's, since the passes read them with this frame's places, and a camera whose eye the frame
    // noted (seen) from its eye, so no float of the world's size is in it.
    private byte[] ViewBytes(Matrix4x4 viewProjection, Matrix4x4 inverse, Vector3 eye, ViewEye? seen, GpuScreenProbes? screen, Extent2D depth,
        Extent2D size, Vector2 jitter, (Matrix4x4 ViewProjection, Vector3 Eye, ViewEye? Seen)? last, RenderOrigin origin, GlobalIlluminationSettings? settings)
    {
        var bytes = new byte[GpuScreenProbes.ViewBytes];
        var placedView = origin.Seen(viewProjection, seen);
        MemoryMarshal.Write(bytes, placedView);
        MemoryMarshal.Write(bytes.AsSpan(64), Matrix4x4.Invert(placedView, out var placedInverse) ? placedInverse : origin.Inverse(inverse));
        var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        var placed = origin.Against(eye);
        (floats[32], floats[33], floats[34], floats[35]) = (placed.X, placed.Y, placed.Z, settings?.GatherReach ?? 0);
        // A texel a pixel for the module's gather of the window's surfaces, which has no probes.
        (floats[36], floats[37], floats[38]) = screen is null ? (1f, size.Width, size.Height) : ((float)screen.Tile, (float)screen.Across, (float)screen.Down);
        // What of the screen's blend is left out, the frame before's light and the neighbors'.
        floats[39] = _switches is { } off ? (off.HistoryOff ? 1 : 0) + (off.FilterOff ? 2 : 0) : 0;
        (floats[40], floats[41], floats[42], floats[43]) = (_screenReach, _gi!.Probes, ProbeSpacing, _made.Cascades);
        (floats[44], floats[45], floats[46], floats[47]) = (depth.Width, depth.Height, size.Width, size.Height);
        (floats[68], floats[69], floats[70], floats[71]) = (jitter.X, jitter.Y, _frame % 16, Settling ? 1 : 0);
        if (last is { } then)
        {
            MemoryMarshal.Write(bytes.AsSpan(192), origin.Seen(then.ViewProjection, then.Seen));
            // 2 where the view is the frame before's, which the filter reads each probe where it
            // stands by, as the frame before's matrices put it back off its place far from the origin.
            var still = then.ViewProjection == viewProjection && then.Eye == eye;
            var thenPlaced = origin.Against(then.Eye);
            (floats[64], floats[65], floats[66], floats[67]) = (thenPlaced.X, thenPlaced.Y, thenPlaced.Z, still ? 2 : 1);
        }
        (floats[72], floats[73]) = (_glowCount, settings?.GatherGuide == GatherGuide.Cascades ? 1 : 0);
        var uints = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
        uints[75] = _fieldRebuilt;
        var (changedLow, changedHigh) = (origin.Against(_fieldChanged.Min), origin.Against(_fieldChanged.Max));
        (floats[76], floats[77], floats[78]) = (changedLow.X, changedLow.Y, changedLow.Z);
        (floats[80], floats[81], floats[82]) = (changedHigh.X, changedHigh.Y, changedHigh.Z);
        // Clip space back to the way from the eye, the inverse of the camera made at the world's
        // origin where the frame noted it, else worked out in doubles, so the eye's place cancels
        // out of the translation. It is always found here, since both callers write a view only
        // once its floats' inverse is, and the eye's translation has an inverse of its own, so the
        // block is never left at zeros.
        if (seen is { } noted && Matrix4x4.Invert(noted.Turned, out var turnedInverse))
            MemoryMarshal.Write(bytes.AsSpan(336), turnedInverse);
        else if (InverseFromEye(viewProjection, eye) is { } fromEye)
            MemoryMarshal.Write(bytes.AsSpan(336), fromEye);
        return bytes;
    }

    // The inverse of the eye's translation times the view-projection, in doubles, or none where it
    // has none: clip space back to a point's way from the eye.
    internal static Matrix4x4? InverseFromEye(Matrix4x4 viewProjection, Vector3 eye)
    {
        var m = new double[4, 8];
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
                m[r, c] = viewProjection[r, c];
        // A row vector times the translation adds the eye times the vector's w to its xyz, so the
        // product's last row is the view-projection's last row plus the eye's rows weighed by it.
        for (int c = 0; c < 4; c++)
            m[3, c] += eye.X * m[0, c] + eye.Y * m[1, c] + eye.Z * m[2, c];
        for (int r = 0; r < 4; r++) m[r, 4 + r] = 1;
        for (int col = 0; col < 4; col++)
        {
            var pivot = col;
            for (int r = col + 1; r < 4; r++)
                if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
            if (Math.Abs(m[pivot, col]) < 1e-300) return null;
            if (pivot != col)
                for (int c = 0; c < 8; c++) (m[col, c], m[pivot, c]) = (m[pivot, c], m[col, c]);
            var scale = 1 / m[col, col];
            for (int c = 0; c < 8; c++) m[col, c] *= scale;
            for (int r = 0; r < 4; r++)
            {
                if (r == col || m[r, col] == 0) continue;
                var factor = m[r, col];
                for (int c = 0; c < 8; c++) m[r, c] -= factor * m[col, c];
            }
        }
        var inverse = new Matrix4x4();
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
                inverse[r, c] = (float)m[r, 4 + c];
        return inverse;
    }

    /// <summary>
    /// Keeps <paramref name="scene"/>, the window's scene the HDR frame drew this frame at
    /// <paramref name="extent"/>, for the reflections of the frame after, once the model pass has
    /// read the frame before's, with the window's depth beside it, made again where the window's size
    /// changed, and none kept where the reflections march the field alone
    /// (<see cref="GlobalIlluminationSettings.ReflectionOnScreen"/>).
    /// </summary>
    public void KeepFrame(RenderContext renderContext, RenderWorld renderWorld, IImageView scene, Extent2D extent)
    {
        if (renderWorld.TryGet<GlobalIlluminationSettings>() is not { ReflectionOnScreen: true })
        {
            if (_history is not null) _retired.Add((_frame, _history));
            (_history, HistoryView) = (null, null);
            return;
        }
        if (_gi is null || renderContext.Device is not GraphicsDevice device || renderWorld.TryGet<WindowView>() is not { } window
            || renderWorld.TryGet<WindowDepth>() is not { } depth) return;
        if (_history is null || _history.Window != extent)
        {
            if (_history is not null) _retired.Add((_frame, _history));
            _history = device.CreateReflectionHistory(extent.Width, extent.Height);
        }
        device.RecordKeepFrame(renderContext.CommandBuffer, scene, depth.View, _history);
        HistoryView = window;
    }

    // The window's shadow map as the frame before's shadow pass drew it and the shadow it drew it
    // for, where that shadow was the sun's, a directional light's, and the map is of its size, or a
    // white texture and none.
    private (IImageView Map, ISampler Sampler, FrameShadow? Shadow) SunMap(RenderWorld renderWorld, GraphicsDevice device)
    {
        var lights = renderWorld.TryGet<RenderLights>()?.All ?? [];
        if (_sunBefore is { } before && before.Light >= 0 && before.Light < lights.Count && lights[before.Light].Kind == LightKind.Directional
            && renderWorld.TryGet<ModelRenderer>()?.DrawnShadowMap is { } map && map.Extent.Width == 2 * before.TileSize)
            return (map.DepthView, map.Sampler, before);
        var (white, whiteSampler) = renderWorld.TryGet<GpuTextures>()!.ViewFor(device, 0);
        return (white, whiteSampler, null);
    }

    // The lights' places taken against the frame's origin as the passes read them, written in world
    // numbers to be compared with the frame before's (NoteLights): the point and spot lights', the
    // corners the cascades lay at the frame before and the glow lights'. The sun's cascades, fitted
    // the frame before against that frame's origin (shadowOrigin), are moved to this frame's.
    private void PlaceLights(byte[] lights, RenderOrigin origin, RenderOrigin shadowOrigin)
    {
        var floats = MemoryMarshal.Cast<byte, float>(lights.AsSpan());
        var entries = MemoryMarshal.Cast<byte, LightUboEntry>(lights.AsSpan(64, 16 * 64));
        for (int i = 0; i < (int)floats[12]; i++)
            entries[i].PositionAndKind = origin.Against(entries[i].PositionAndKind);
        var corners = MemoryMarshal.Cast<byte, Vector4>(lights.AsSpan(64 + 16 * 64, MostCascades * 16));
        for (int c = 0; c < corners.Length; c++) corners[c] = origin.Against(corners[c]);
        var sun = lights.AsSpan(GpuGiLights.SunMapOffset, GpuGiLights.SunMapBytes);
        var counted = (int)MemoryMarshal.Cast<byte, float>(sun)[68];
        for (int c = 0; c < counted; c++)
            MemoryMarshal.Write(sun[(c * 64)..], origin.Moved(MemoryMarshal.Read<Matrix4x4>(sun[(c * 64)..]), shadowOrigin));
        GlowLights.Place(lights.AsSpan(GlowLights.Offset, GlowLights.Size), origin, _glowPlaces);
    }

    // The lights as gi.slang's GiLights, the sun, the first directional light, the shadowed one
    // where it is one; the light from all around a ray meets where it meets nothing; the point
    // and spot lights, sixteen at most; and the counted cascades of the sun's shadow the frame
    // before drew its map for, where there is one.
    /// <summary>
    /// Writes the lamps of <paramref name="all"/> into global illumination's lights after the sun and
    /// the sky, the point and spot lights among the first sixteen lights, which the model pass
    /// lights (<see cref="LightingUboPacker.MaxLights"/>), into the sixteen entries the kernels' array
    /// holds, and says how many, so a lamp past them bounces no light it does not give and no entry
    /// is written over the corners and the glow lights after them.
    /// </summary>
    internal static int WriteLamps(Span<byte> bytes, IReadOnlyList<RenderLight> all)
    {
        var entries = MemoryMarshal.Cast<byte, LightUboEntry>(bytes.Slice(64, LightingUboPacker.MaxLights * Marshal.SizeOf<LightUboEntry>()));
        var count = 0;
        for (int i = 0; i < Math.Min(all.Count, LightingUboPacker.MaxLights); i++)
        {
            var light = all[i];
            if (light.Kind is not (LightKind.Point or LightKind.Spot)) continue;
            entries[count++] = new LightUboEntry
            {
                PositionAndKind = new Vector4(light.Position, (int)light.Kind),
                DirectionAndRange = new Vector4(light.Direction, light.Range),
                // w: 1 for a light that casts shadows, which the probes' rays march toward.
                ColorAndShadow = new Vector4(light.EmittedColor, light.CastsShadows ? 1 : 0),
                Cone = new Vector4(light.CosInner, light.CosOuter, 0, 0),
            };
        }
        return count;
    }

    private byte[] Lights(RenderWorld renderWorld, bool environment, FrameShadow? sunShadow)
    {
        var bytes = new byte[GpuGiLights.LightsBytes];
        var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        var all = renderWorld.TryGet<RenderLights>()?.All ?? [];
        var sun = SunOf(renderWorld);
        if (sun >= 0)
        {
            var towardSun = -all[sun].Direction;
            (floats[0], floats[1], floats[2], floats[3]) = (towardSun.X, towardSun.Y, towardSun.Z, 1);
            (floats[4], floats[5], floats[6]) = (all[sun].EmittedColor.X, all[sun].EmittedColor.Y, all[sun].EmittedColor.Z);
        }
        var sky = Vector3.Zero;
        if (environment && renderWorld.TryGet<EnvironmentMap>() is { } map)
        {
            // The map's light on the scene, at the share and tint the program set for it.
            sky = map.Intensity * EnvironmentLight.In(renderWorld);
            floats[11] = 1;
        }
        else
            foreach (var light in all.Where(light => light.Kind == LightKind.Ambient)) sky += light.EmittedColor;
        (floats[8], floats[9], floats[10]) = (sky.X, sky.Y, sky.Z);

        var count = WriteLamps(bytes, all);
        var settings = renderWorld.TryGet<GlobalIlluminationSettings>();
        (floats[12], floats[13], floats[14]) = (count, _frame, settings is null ? 1 : settings.AgainOff ? 0 : settings.BounceGain);
        // The sun's map is read for its own light alone, so a shadow drawn for another light is not.
        if (sunShadow is { } drawn && drawn.Light == sun)
        {
            var mapped = MemoryMarshal.Cast<byte, float>(bytes.AsSpan(GpuGiLights.SunMapOffset, GpuGiLights.SunMapBytes));
            var counted = Math.Min(drawn.Cascades.Count, 4);
            for (int c = 0; c < counted; c++)
            {
                MemoryMarshal.Write(bytes.AsSpan(GpuGiLights.SunMapOffset + c * 64), drawn.Cascades[c].ViewProjection);
                mapped[64 + c] = drawn.Cascades[c].Texel;
            }
            (mapped[68], mapped[69]) = (counted, 1f / (2 * drawn.TileSize));
        }
        // The small emitters carried as lights, those that send the most about the eye the field
        // lies around, which where the window draws no mesh is the first render target's camera's.
        if (renderWorld.TryGet<GlobalIlluminationSettings>() is not { GlowOff: true }
            && renderWorld.TryGet<SceneFieldRenderer>() is { Plan: { } plan, Eye: { } eye } field)
        {
            _glowFound = GlowLights.Write(bytes.AsSpan(GlowLights.Offset, GlowLights.Size), field.Drawn, eye, plan.CellSize, field.BoundsOf, field.ShareOf,
                _glowPlaces, field.GlowPartsOf, renderWorld.TryGet<RenderOrigin>());
            _glowCount = (int)MemoryMarshal.Cast<byte, float>(bytes.AsSpan(GlowLights.Offset, 4))[0];
        }
        else
        {
            _glowPlaces.Forget();
            (_glowCount, _glowFound) = (0, 0);
        }
        // 1 in the counts' w where a probe's ray's hit takes every glow light by its own form
        // (gi.points), a value the lights' signature leaves out, so the switch is no change
        // of the lights that would begin the carried probes' cycles again.
        MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, 64))[15] = (renderWorld.TryGet<GlobalIlluminationSettings>() is { PointsOff: true }) ? 1 : 0;
        return bytes;
    }

    // Lets the probes go, once no frame in flight reads them.
    private void Release()
    {
        if (_gi is not null) _retired.Add((_frame, _gi));
        if (_lights is not null) _retired.Add((_frame, _lights));
        if (_screen is not null) _retired.Add((_frame, _screen));
        if (_history is not null) _retired.Add((_frame, _history));
        if (_rays is not null) _retired.Add((_frame, _rays));
        if (_surface is not null) _retired.Add((_frame, _surface));
        RetireScreenCascades();
        RetireSplit();
        foreach (var state in _targets.Values) _retired.Add((_frame, state));
        _targets.Clear();
        (_gi, _lights, _screen, _history, _rays, _lastScreen, _surface) = (null, null, null, null, null, null, null);
        _origins = [];
        HistoryView = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, disposable) in _retired) disposable.Dispose();
        _retired.Clear();
        _gi?.Dispose();
        _lights?.Dispose();
        _screen?.Dispose();
        _history?.Dispose();
        _rays?.Dispose();
        _surface?.Dispose();
        _split?.Dispose();
        _cascades?.Dispose();
        foreach (var state in _targets.Values) state.Dispose();
        foreach (var state in _splitViews.Values) state.Dispose();
        _black?.Dispose();
    }
}

/// <summary>Render graph node that traces global illumination, after the scene's distance field is built and before the passes that light the window.</summary>
internal sealed class GlobalIlluminationNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld) =>
        renderWorld.TryGet<GlobalIlluminationRenderer>()?.Draw(renderContext, renderWorld);
}

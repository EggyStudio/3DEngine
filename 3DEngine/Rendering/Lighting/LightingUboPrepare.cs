using System.Runtime.InteropServices;

namespace Engine;

/// <summary>
/// Per-frame upload of <see cref="RenderLights"/> into a transient uniform buffer
/// allocated through <see cref="DynamicBufferAllocator"/>. Stores the resulting
/// <see cref="UniformBufferBinding"/> as <see cref="FrameLightingBinding"/> on the
/// render world so downstream nodes can write it into the lighting descriptor set
/// of the mesh pipeline.
/// </summary>
internal sealed class LightingUboPrepare : IPrepareSystem
{
    private static readonly ILogger Logger = Log.Category("Engine.Lighting");

    /// <inheritdoc />
    public void Run(RenderWorld renderWorld, RenderContext renderContext)
    {
        var lights = renderWorld.TryGet<RenderLights>();
        var allocator = renderContext.DynamicAllocator;
        var origin = renderWorld.TryGet<RenderOrigin>();
        if (allocator is null)
            return;

        // Always upload (even with zero lights) so the shader can rely on the binding
        // existing, since the shader iterates against the count.
        var ubo = LightingUboPacker.Pack(lights?.All ?? (IReadOnlyList<RenderLight>)System.Array.Empty<RenderLight>());
        // A render texture's light is bent and encoded by the model pass, its highlights by the
        // frame effects' highlight knee and strength.
        var effects = renderWorld.TryGet<FrameEffects>() ?? FrameEffects.Unset;
        ubo.Output = new System.Numerics.Vector4(0, 0, effects.HighlightKnee, effects.HighlightStrength);
        // How wide the sun's shadow's edge spreads per unit of a caster's height over a point.
        var softness = renderWorld.TryGet<ShadowSettings>()?.Softness ?? 0;
        ubo.ShadowSoftness = new System.Numerics.Vector4(2 * MathF.Tan(float.DegreesToRadians(softness) / 2), 0, 0, 0);
        var environment = renderWorld.TryGet<EnvironmentMap>();
        if (environment is not null)
        {
            ubo.Environment = new System.Numerics.Vector4(environment.Intensity, environment.MipLevels - 1, 1, 0);
            ubo.EnvironmentLight = new System.Numerics.Vector4(EnvironmentLight.In(renderWorld), 0);
        }

        var draws = renderWorld.TryGet<ModelDrawList>();
        // The window's camera without temporal antialiasing's move, which its shadow's cascades are
        // fitted to, so they hold still under it.
        var windowCamera = draws?.WindowViewProjection * (renderWorld.TryGet<WindowView>()?.Back ?? System.Numerics.Matrix4x4.Identity);
        var first = windowCamera ?? (draws?.Targets() is [var t, ..] ? draws!.ViewProjectionOf(t) : null);
        var eye = draws?.WindowViewProjection is { } windowed0 ? EyeOf(windowed0, draws) : first is { } camera0 ? EyeOf(camera0, draws) : null;
        BindProbes(renderWorld, ref ubo, eye);

        // The lights without their shadows, which each view's buffer starts from. The spot and
        // point lights that cast them are ranked for every view the frame draws meshes through,
        // the window's and each render target's, since their maps serve all of them, and each
        // view's shadow, shared by views near enough to read one set of cascades alike, is fitted
        // to its camera as it is pushed.
        var unshadowed = ubo;
        var placed = _placed;
        PlaceViews(draws, renderWorld.TryGet<WindowView>()?.Back ?? System.Numerics.Matrix4x4.Identity, origin, placed);
        var casters = Casters(renderWorld, lights, ubo.LightCount, placed, origin);
        var shared = casters is null ? NoShadows : SharedShadows(casters, [.. placed.Select(view => (view.View, view.Camera))]);
        var shadow = shared.GetValueOrDefault(0);
        if (shadow is null) renderWorld.Remove<FrameShadow>();
        else
        {
            renderWorld.Set(shadow);
            Apply(ref ubo, shadow);
        }
        // The window's view is drawn into the HDR frame, which holds its light encoded on past 1 for
        // the pass after the scene to bend.
        var windowUbo = ubo;
        windowUbo.Output.Y = 1;
        // The window's view is darkened by its occlusion.
        if (renderWorld.TryGet<AmbientOcclusionSettings>() is { On: true }) windowUbo.AmbientOcclusion.X = 1;
        // And the sun's contact shadows through the scene's distance field, which that pass traces,
        // 2 where they are kept past the shadow map's reach alone, the default.
        if (AmbientOcclusionRenderer.ContactShadows(renderWorld) is not null)
            windowUbo.AmbientOcclusion.Y = (renderWorld.TryGet<ShadowSettings>()?.Contact ?? ContactShadows.PastShadowMap) == ContactShadows.PastShadowMap ? 2 : 1;
        // And the pixels temporal antialiasing moved the frame by, as the occlusion, the screen's
        // probes and their glow are worked out through the camera without the move.
        if (renderWorld.TryGet<WindowView>() is { } moved && renderWorld.TryGet<SwapchainTarget>() is { } shown)
        {
            windowUbo.AmbientOcclusion.Z = moved.Jitter.M41 * shown.Extent.Width / 2;
            windowUbo.AmbientOcclusion.W = moved.Jitter.M42 * shown.Extent.Height / 2;
        }
        // And its light from all around the indirect light the probes hold.
        if (Illumination.CascadesIn(renderWorld) is > 0 and var cascades)
        {
            // z: the probes a side of the grid the probes' images hold, the most any cascade holds.
            windowUbo.Indirect = new System.Numerics.Vector4(1, Illumination.ProbeSpacing,
                renderWorld.TryGet<GlobalIlluminationSettings>()!.GridSide(cascades), cascades);
            var quality = renderWorld.TryGet<GlobalIlluminationSettings>()!.Quality;
            var settings = renderWorld.TryGet<GlobalIlluminationSettings>()!;
            // z: 1 where the screen's probes are put in at Low and stand for the glow lights alone,
            // whose texels are read.
            var glowOnly = renderWorld.TryGet<IIlluminationPasses>()?.GlowOnly(renderWorld) == true;
            var tall = renderWorld.TryGet<SwapchainTarget>()?.Extent.Height ?? 1080;
            // The pixels along each side of the texel the model pass reads the screen's light from
            // first, the gather by pixel's grid's where it gathers so and the probes' tile
            // otherwise, and 16 among the switches where the texels are the gather's, and 128 where
            // the window's pixels take the probes' light as the module gathers their points.
            var gather = Illumination.GatherAt(renderWorld);
            windowUbo.Screen = new System.Numerics.Vector4(gather > 0 ? gather : Illumination.TileAt(quality, tall),
                Illumination.ScreenProbesOn(renderWorld) ? 1 : 0, glowOnly ? 1 : 0,
                (settings.AlbedoOff ? 1 : 0) + (settings.SpecularOff ? 2 : 0) + (gather > 0 ? 16 : 0) + (settings.FacesMovedToward ? 32 : 0) + (settings.UnderOff ? 64 : 0)
                + (Illumination.SurfaceGatherOn(renderWorld) ? 128 : 0) + settings.Term * 256);
            windowUbo.ScreenGlow = new System.Numerics.Vector4(GpuScreenProbes.GlowTexelAt(tall), 0, 0, 0);
            // And how far from the window's eye the split cascades' store holds a point, past which
            // a view's pixels take the light from beyond the probes alone, and that eye, which
            // every view's fade is about.
            var splitReach = Illumination.SurfaceGatherOn(renderWorld) ? renderWorld.TryGet<IIlluminationPasses>()?.SplitReach(renderWorld, renderContext.Device) ?? 0 : 0;
            var storeEye = Illumination.SplitEyeIn(renderWorld) is { } splitEye ? origin.Against(splitEye) : System.Numerics.Vector3.Zero;
            windowUbo.Split = new System.Numerics.Vector4(splitReach, storeEye.X, storeEye.Y, storeEye.Z);
            // And a glossy surface's reflection traced through the field, and through its depth
            // first and looked up in the frame before's picture where the renderer kept it, where
            // gi.screen_reflection is on.
            // Both through the camera without temporal antialiasing's move, the camera the window's
            // depth and the frame kept are taken through, and both against the frame's origin from
            // their eyes, the frame before's as this frame's.
            if (renderWorld.TryGet<WindowView>() is { } view && System.Numerics.Matrix4x4.Invert(view.UnjitteredAgainst(origin), out var inverse)
                && renderWorld.TryGet<IIlluminationPasses>() is { } gi)
            {
                var (steps, reach) = Illumination.ReflectionStepsAt(quality);
                windowUbo.ReflectViewProjection = view.UnjitteredAgainst(origin);
                windowUbo.ReflectInverseViewProjection = inverse;
                windowUbo.ReflectLastViewProjection = (gi.HistoryView ?? view).UnjitteredAgainst(origin);
                windowUbo.ReflectLastInverseViewProjection = System.Numerics.Matrix4x4.Invert(windowUbo.ReflectLastViewProjection, out var lastInverse)
                    ? lastInverse : inverse;
                windowUbo.Reflection = new System.Numerics.Vector4(1, Illumination.GlossyRoughness, steps, gi.HistoryViewProjection is null ? 0 : 1);
                windowUbo.ReflectionReach = new System.Numerics.Vector4(reach, gi.TracesRays ? 1 : 0, settings.ReflectionOnScreen ? 1 : 0, 0);
            }
        }
        // And the materials' normal maps left out for a reading, with global illumination on or off.
        if (renderWorld.TryGet<GlobalIlluminationSettings>() is { NormalMapsOff: true })
            windowUbo.Screen.W += 4;
        // And the surfaces' roughness left as the materials give it, where specular antialiasing is
        // off.
        if (!effects.SpecularAntialiasing)
            windowUbo.Screen.W += 8;
        // And the scene mirrored in the program's plane, which a glossy surface lying in it reads.
        if (MirrorRenderer.Shows(renderWorld)
            && renderWorld.TryGet<ReflectionPlane>() is { } mirrorPlane && renderWorld.TryGet<SwapchainTarget>() is { } swapchain)
        {
            var half = (Width: Math.Max(1u, swapchain.Extent.Width / 2), Height: Math.Max(1u, swapchain.Extent.Height / 2));
            windowUbo.MirrorPlane = new System.Numerics.Vector4(mirrorPlane.Normal, mirrorPlane.Height);
            windowUbo.Mirror = new System.Numerics.Vector4(1, ImageDesc.FullMipChain(half.Width, half.Height) - 1, MirrorRenderer.Reach, 0);
            windowUbo.MirrorScreen = new System.Numerics.Vector4(1f / swapchain.Extent.Width, 1f / swapchain.Extent.Height, 0, 0);
        }
        var binding = Upload(allocator, in windowUbo, origin);
        renderWorld.Set(_frameBinding.Fill(binding, ubo.LightCount, environment is not null));

        // The window's light left linear, as a reflection probe's half-float faces hold it. A probe
        // whose map is of an earlier placement or of lights since changed gives no light to a
        // capture, so a lamp switched off does not go on lighting its room through the room's own
        // reflection, and a probe's second pass carries on the light of its first.
        var capture = ubo;
        capture.Output.X = 1;
        // A probe's faces take the indirect light as the window does, each face the split's gather
        // of its own depth where the window takes the split's (ModelRenderer.CaptureProbes), and
        // the world's probes' faces otherwise. The view mirrored in a plane takes this buffer with
        // no gather of its own, and so the light from beyond the probes alone under the split.
        capture.Indirect = windowUbo.Indirect;
        capture.Split = windowUbo.Split;
        if (windowUbo.Split.X > 0) capture.Screen.W = 128;
        if (renderWorld.TryGet<BoundProbes>() is { } boundForCapture)
            for (int i = 0; i < boundForCapture.Slots.Count; i++)
                if (boundForCapture.Slots[i].Captured != boundForCapture.Slots[i].Wanted) capture.Probes[i].CenterAndIntensity.W = 0;
        renderWorld.TryGet<BoundProbes>()!.CaptureBinding = Upload(allocator, in capture, origin);

        // A render target drawing meshes through a camera of its own has its cascades fitted to
        // that camera, shared with the views near it, in a buffer of its own, since the window's
        // would leave whatever it looks at past them unshadowed, or all of it when nothing is drawn
        // into the window.
        var targets = renderWorld.TryGet<TargetShadows>();
        targets?.ByTarget.Clear();
        if (draws is not null)
            foreach (var target in draws.Targets())
            {
                if (targets is null) renderWorld.Set(targets = new TargetShadows());
                var own = shared.GetValueOrDefault(target);
                var targetUbo = unshadowed;
                if (own is not null) Apply(ref targetUbo, own);
                // And the indirect light, read from the target's own screen probes where it draws
                // through a camera of its own, and its glossy surfaces reflecting the probes and the
                // environment alone, since a reflection is traced through the window's depth, and
                // its pixels reading the split's gather of its own depth where the window takes the
                // split's (IIlluminationPasses.GatherView), and the probes' faces where the window
                // takes gi.surface's gather, which is the window's alone.
                targetUbo.Indirect = windowUbo.Indirect;
                targetUbo.Split = windowUbo.Split;
                if (windowUbo.Indirect.X > 0 && draws.ViewProjectionOf(target) is not null)
                {
                    targetUbo.Screen = windowUbo.Split.X > 0 ? windowUbo.Screen
                        : windowUbo.Screen with { W = windowUbo.Screen.W - ((int)windowUbo.Screen.W & 128) };
                    targetUbo.ScreenGlow = windowUbo.ScreenGlow;
                }
                // And its occlusion and the sun's contact shadows, worked out from its own depth.
                if (draws.ViewProjectionOf(target) is not null)
                    targetUbo.AmbientOcclusion = windowUbo.AmbientOcclusion with { Z = 0, W = 0 };
                targets.ByTarget[target] = (own, Upload(allocator, in targetUbo, origin));
            }

        Logger.FrameTrace($"LightingUboPrepare: uploaded {ubo.LightCount} light(s) into a {LightingUboPacker.SizeBytes}-byte UBO.");
    }

    // The lighting buffer's binding, filled again in each frame.
    private readonly FrameLightingBinding _frameBinding = new();

    // The views of the frame, kept from frame to frame and filled again in each.
    private readonly List<(int View, System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4 Camera)> _placed = [];

    // The shadows of a frame without a light that casts one, which no caller adds to.
    private static readonly Dictionary<int, FrameShadow?> NoShadows = [];

    // The probes with a capture to reflect, the four whose boxes come nearest the eye, written into
    // the buffer by slot and named for the model pass, which binds each one's cube and irradiance at
    // its slot.
    private static void BindProbes(RenderWorld renderWorld, ref LightingUbo ubo, System.Numerics.Vector3? eye)
    {
        var bound = renderWorld.TryGet<BoundProbes>() ?? new BoundProbes();
        renderWorld.Set(bound);
        bound.Slots.Clear();
        if (renderWorld.TryGet<ReflectionProbes>() is not { } probes) return;

        static float Away(ReflectionProbes.Probe p, System.Numerics.Vector3? eye) => eye is { } at
            ? System.Numerics.Vector3.Distance(System.Numerics.Vector3.Clamp(at, p.Position - p.HalfSize, p.Position + p.HalfSize), at)
            : 0;
        // Nearest first, those as near in the order found, sorted by insertion in the slots' own
        // list, and those past the slots let go.
        var slots = bound.Slots;
        foreach (var probe in probes.ByEntity.Values)
        {
            if (probe.Map is null) continue;
            var away = Away(probe, eye);
            var at = slots.Count;
            while (at > 0 && Away(slots[at - 1], eye) > away) at--;
            slots.Insert(at, probe);
        }
        if (slots.Count > LightingUboPacker.MaxProbes) slots.RemoveRange(LightingUboPacker.MaxProbes, slots.Count - LightingUboPacker.MaxProbes);
        ubo.ProbeCount = new System.Numerics.Vector4(bound.Slots.Count, 0, 0, 0);
        for (int i = 0; i < bound.Slots.Count; i++)
        {
            var probe = bound.Slots[i];
            var map = probe.Map!;
            ref var entry = ref ubo.Probes[i];
            entry.CenterAndIntensity = new System.Numerics.Vector4(probe.Captured?.Position ?? probe.Position, probe.Intensity);
            entry.HalfSizeAndMip = new System.Numerics.Vector4(probe.HalfSize, map.MipLevels - 1);
        }
    }

    // The buffer worked out in world numbers written with its places against the frame's origin.
    private static UniformBufferBinding Upload(DynamicBufferAllocator allocator, in LightingUbo ubo, RenderOrigin origin)
    {
        var placed = Placed(ubo, origin);
        var sizeBytes = (ulong)LightingUboPacker.SizeBytes;
        var alloc = allocator.Allocate(sizeBytes, BufferUsage.Uniform);
        var span = allocator.Map(alloc);
        span.Write(in placed);
        allocator.Unmap(alloc);
        return new UniformBufferBinding(alloc.Buffer, Binding: 0, alloc.Offset, sizeBytes);
    }

    /// <summary>
    /// A lighting buffer with every place in it taken against <paramref name="origin"/> in doubles
    /// (RenderOrigin), the lights' and the probes' places and the mirror's plane, and the origin
    /// itself, which a shader adds back to a place for its world point, as the penumbra's grain and
    /// a program's world are found. The shadows' matrices are fitted against the origin
    /// (FrameShadow.Origin) and the reflections' made against it from their eyes, and both are
    /// written as they are.
    /// </summary>
    internal static LightingUbo Placed(LightingUbo ubo, RenderOrigin origin)
    {
        for (int i = 0; i < ubo.LightCount; i++)
        {
            ref var light = ref ubo.Lights[i];
            light.PositionAndKind = origin.Against(light.PositionAndKind);
        }
        for (int i = 0; i < (int)ubo.ProbeCount.X; i++)
        {
            ref var probe = ref ubo.Probes[i];
            probe.CenterAndIntensity = origin.Against(probe.CenterAndIntensity);
        }
        ubo.MirrorPlane = origin.Plane(ubo.MirrorPlane);
        ubo.Origin = new System.Numerics.Vector4((float)origin.X, (float)origin.Y, (float)origin.Z, 0);
        return ubo;
    }

    // Writes a view's shadow into its lighting buffer.
    private static void Apply(ref LightingUbo ubo, FrameShadow shadow)
    {
        ubo.ShadowLight = shadow.Light;
        ubo.CascadeCount = shadow.Cascades.Count;
        Span<float> texels = stackalloc float[LightingUboPacker.MaxCascades];
        for (int i = 0; i < shadow.Cascades.Count; i++)
        {
            ubo.ShadowCascades[i] = shadow.Cascades[i].ViewProjection;
            texels[i] = shadow.Cascades[i].Texel;
        }
        // The fill in the slot after the counted cascades, the width of its texel beside theirs,
        // which the shader reads as there being one.
        if (shadow.Fill is { } fill && shadow.Cascades.Count < LightingUboPacker.MaxCascades)
        {
            ubo.ShadowCascades[shadow.Cascades.Count] = fill.ViewProjection;
            texels[shadow.Cascades.Count] = fill.Texel;
        }
        ubo.ShadowTexels = new System.Numerics.Vector4(texels[0], texels[1], texels[2], texels[3]);

        // A shadowed spot light names its slot, counted from one, in its cone's third
        // component, which a light with no shadow leaves at zero.
        var spots = shadow.SpotLights ?? [];
        ubo.SpotShadowCount = spots.Count;
        for (int s = 0; s < spots.Count; s++)
        {
            ubo.Lights[spots[s].Light].Cone.Z = s + 1;
            ubo.SpotShadows[s] = spots[s].ViewProjection;
            ref var four = ref ubo.SpotShadowTexels[s / 4];
            switch (s % 4)
            {
                case 0: four.X = spots[s].TexelPerUnit; break;
                case 1: four.Y = spots[s].TexelPerUnit; break;
                case 2: four.Z = spots[s].TexelPerUnit; break;
                default: four.W = spots[s].TexelPerUnit; break;
            }
        }

        // Each shadowed point light names its slot in the face array, counted from one in its
        // cone's third component, which a light with no shadow leaves at zero.
        var points = shadow.PointLights ?? [];
        for (int p = 0; p < points.Count; p++)
        {
            ubo.Lights[points[p].Light].Cone.Z = p + 1;
            for (int f = 0; f < 6; f++) ubo.PointShadowFaces[p * 6 + f] = points[p].Faces[f];
        }
        ubo.PointShadow = new System.Numerics.Vector4(2 * ShadowFit.PointFaceSlack / shadow.PointFaceSize, points.Count, ShadowFit.FullPointLights, 0);
    }

    // The lights that cast shadows this frame, the first directional one and the first spot and
    // point lights, the spots fitted already, since only the cascades depend on a camera, every
    // view and projection taking a place against the frame's origin.
    private sealed record ShadowCasters(System.Numerics.Vector3? Sun, int SunIndex, float Distance, int TileSize,
        List<(int, System.Numerics.Matrix4x4, float)> Spots, List<(int, System.Numerics.Matrix4x4[])> Points, bool Fill, RenderOrigin Origin, RenderOrigin Lattice)
    {
        // The frame's shadow as views through cameras see it, one set of cascades fitted to every
        // one of them with the fill past them where it is on, or null when nothing casts one, the
        // cameras taking a place against the origin to clip space.
        public FrameShadow? For(ReadOnlySpan<System.Numerics.Matrix4x4> cameras)
        {
            (System.Numerics.Matrix4x4, float)[] cascades = Sun is { } direction ? ShadowFit.FitCascades(cameras, direction, Distance, TileSize, Origin, Lattice) : [];
            var sun = cascades.Length == 0 ? -1 : SunIndex;
            (System.Numerics.Matrix4x4, float)? fill = sun >= 0 && Fill
                && ShadowFit.TryFitFill(cameras, Sun!.Value, Distance, out var viewProjection, out var texel, TileSize, Origin, Lattice) ? (viewProjection, texel) : null;
            return sun < 0 && Spots.Count == 0 && Points.Count == 0 ? null : new FrameShadow(sun, cascades, Spots, Points, TileSize, TileSize / 4, fill, Origin);
        }

        // The width of a texel of the first cascade fitted to every one of cameras, 0 with no sun,
        // whose cascades alone depend on a camera.
        public float FirstTexel(ReadOnlySpan<System.Numerics.Matrix4x4> cameras) =>
            Sun is not { } direction ? 0
            : ShadowFit.TryFit(cameras, direction, 0, ShadowFit.SplitsFor(Distance)[0], out _, out var texel, TileSize, Origin, Lattice) ? texel : float.MaxValue;
    }

    /// <summary>
    /// How much wider a texel of the first cascade shared by views may be than each view's own, so
    /// the shadows a view reads from shared cascades look to the eye as its own would.
    /// </summary>
    internal const float SharedTexelGrowth = 1.25f;

    // Each view's shadow, by its target's id, 0 for the window's, the views taken in the order
    // given, each joining the first group whose first cascade fitted to all of it and the view is
    // no more than SharedTexelGrowth as wide in its texels as any member's own, or a group of its
    // own, and each group given one shadow, which is drawn once for all of them where they are
    // drawn one after another. With no sun every view's shadow is the same and all share it.
    private static Dictionary<int, FrameShadow?> SharedShadows(ShadowCasters casters, List<(int View, System.Numerics.Matrix4x4 Camera)> cameras)
    {
        var groups = new List<List<(int View, System.Numerics.Matrix4x4 Camera, float Own)>>();
        foreach (var (view, camera) in cameras)
        {
            var own = casters.FirstTexel([camera]);
            var group = groups.FirstOrDefault(members =>
                casters.FirstTexel([.. members.Select(m => m.Camera), camera]) <= SharedTexelGrowth * Math.Min(own, members.Min(m => m.Own)));
            if (group is null) groups.Add(group = []);
            group.Add((view, camera, own));
        }
        var shadows = new Dictionary<int, FrameShadow?>();
        foreach (var group in groups)
        {
            var shadow = casters.For([.. group.Select(m => m.Camera)]);
            foreach (var member in group) shadows[member.View] = shadow;
        }
        return shadows;
    }

    /// <summary>
    /// Each view the frame draws meshes through, the window's at 0 and each render target's by its
    /// id, with its eye and its camera taking a place against <paramref name="origin"/>, from the
    /// eye where the frame noted one, the window's without temporal antialiasing's move
    /// (<paramref name="back"/>), which the shadowed lights are ranked through and each view's
    /// shadow is fitted to.
    /// </summary>
    internal static List<(int View, System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4 Camera)> PlacedViews(ModelDrawList? draws,
        System.Numerics.Matrix4x4 back, RenderOrigin origin)
    {
        var views = new List<(int View, System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4 Camera)>();
        PlaceViews(draws, back, origin, views);
        return views;
    }

    // The same views written into a list the caller keeps, emptied first.
    private static void PlaceViews(ModelDrawList? draws, System.Numerics.Matrix4x4 back, RenderOrigin origin,
        List<(int View, System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4 Camera)> views)
    {
        views.Clear();
        if (draws is null) return;
        if (draws.WindowViewProjection is { } windowed) views.Add((0, EyeAt(EyeOf(windowed, draws), origin), origin.Seen(windowed, draws.EyeOf(windowed)) * back));
        foreach (var target in draws.Targets())
            if (draws.ViewProjectionOf(target) is { } camera) views.Add((target, EyeAt(EyeOf(camera, draws), origin), origin.Seen(camera, draws.EyeOf(camera))));

        static System.Numerics.Vector3? EyeAt(System.Numerics.Vector3? eye, RenderOrigin origin) => eye is { } at ? origin.Against(at) : null;
    }

    // Whether a sphere is at least partly inside the view, by the six planes of its view and
    // projection, depth running 0 to 1 as Vulkan's does.
    internal static bool InView(System.Numerics.Matrix4x4 m, System.Numerics.Vector3 center, float radius)
    {
        ReadOnlySpan<System.Numerics.Vector4> planes =
        [
            new(m.M14 + m.M11, m.M24 + m.M21, m.M34 + m.M31, m.M44 + m.M41),
            new(m.M14 - m.M11, m.M24 - m.M21, m.M34 - m.M31, m.M44 - m.M41),
            new(m.M14 + m.M12, m.M24 + m.M22, m.M34 + m.M32, m.M44 + m.M42),
            new(m.M14 - m.M12, m.M24 - m.M22, m.M34 - m.M32, m.M44 - m.M42),
            new(m.M13, m.M23, m.M33, m.M43),
            new(m.M14 - m.M13, m.M24 - m.M23, m.M34 - m.M33, m.M44 - m.M43),
        ];
        foreach (var plane in planes)
        {
            var normal = new System.Numerics.Vector3(plane.X, plane.Y, plane.Z);
            var length = normal.Length();
            if (length > 0 && (System.Numerics.Vector3.Dot(normal, center) + plane.W) / length < -radius) return false;
        }
        return true;
    }

    // Where a camera is, as the frame noted it with the view-projection where it did, or near
    // enough, the middle of its near plane.
    internal static System.Numerics.Vector3? EyeOf(System.Numerics.Matrix4x4 viewProjection, ModelDrawList? draws = null)
    {
        if (draws?.EyeOf(viewProjection) is { } noted) return noted.Eye;
        if (!System.Numerics.Matrix4x4.Invert(viewProjection, out var inverse)) return null;
        var near = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(0, 0, 0, 1), inverse);
        return near.W == 0 ? null : new System.Numerics.Vector3(near.X, near.Y, near.Z) / near.W;
    }

    // The lights that cast shadows, or null when none does or no mesh is drawn. Past the spot and
    // point lights there is room for, those that matter most to the views are taken and ranked
    // (Rank), so a level of many torches shadows those in front of a camera, the brightest there
    // with the most texels.
    private static ShadowCasters? Casters(RenderWorld renderWorld, RenderLights? lights, int count,
        List<(int View, System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4 Camera)> placed, RenderOrigin origin) =>
        lights is null || renderWorld.TryGet<ModelDrawList>() is not { IsEmpty: false } ? null : CastersOf(renderWorld, lights, count, placed, origin);

    // Casters for a frame with lights and meshes, apart from it, since the lambdas here read its
    // arguments, and what they read would be made in every frame, a frame without either too.
    private static ShadowCasters? CastersOf(RenderWorld renderWorld, RenderLights lights, int count,
        List<(int View, System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4 Camera)> placed, RenderOrigin origin)
    {
        IReadOnlyList<(System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4? Camera)> views =
            [.. placed.Select(view => (view.Eye, (System.Numerics.Matrix4x4?)view.Camera))];

        var settings = renderWorld.TryGet<ShadowSettings>();
        var distance = settings?.Distance is > 0 and var d ? d : ShadowFit.Distance;
        var tileSize = settings?.TileSize is >= 64 and var t ? t : ShadowFit.TileSize;
        int sun = -1;
        var spotCandidates = new List<int>();
        var pointCandidates = new List<int>();
        for (int i = 0; i < count; i++)
        {
            var light = lights.All[i];
            if (!light.CastsShadows) continue;
            if (sun < 0 && light.Kind == LightKind.Directional) sun = i;
            if (light.Kind == LightKind.Spot) spotCandidates.Add(i);
            if (light.Kind == LightKind.Point) pointCandidates.Add(i);
        }

        var spotLights = Rank(lights.All, spotCandidates, views, distance, origin).Take(ShadowFit.MaxSpotLights).ToList();
        var points = Rank(lights.All, pointCandidates, views, distance, origin).Take(ShadowFit.MaxPointLights)
            .Select(i => (i, ShadowFit.FitPoint(origin.Against(lights.All[i].Position), lights.All[i].Range, distance))).ToList();
        if (sun < 0 && spotLights.Count == 0 && points.Count == 0) return null;

        // The spot lights share the spot tile by rank, so each one's texels are as wide as its share
        // of it, each fitted from its place against the frame's origin, as the point lights are.
        var spots = new List<(int, System.Numerics.Matrix4x4, float)>();
        foreach (var i in spotLights)
        {
            var light = lights.All[i];
            var size = ShadowFit.SpotTileArea(spots.Count, spotLights.Count, tileSize).Size;
            if (ShadowFit.TryFitSpot(origin.Against(light.Position), light.Direction, light.CosOuter, light.Range, out var viewProjection, out var texel, distance, size))
                spots.Add((i, viewProjection, texel));
        }
        // The texels' lattice lies in the numbers of the world before every step a program moved
        // it by (WorldMoved), so a moved world's shadows fall on its texels as before.
        var lattice = renderWorld.TryGet<WorldMoved>() is { Total: var total } ? origin.Less(total) : origin;
        return new ShadowCasters(sun >= 0 ? lights.All[sun].Direction : null, sun, distance, tileSize, spots, points, settings?.Fill ?? true, origin, lattice);
    }

    /// <summary>
    /// The candidates in the order they matter to the view, best first, a light whose reach the
    /// camera sees before one behind it, then the one whose light reaching the eye is greatest,
    /// its brightness over one plus the square of how far its reach is from the eye, then the one
    /// whose reach comes nearest.
    /// </summary>
    /// <remarks>
    /// A dim candle by the camera thus gives way to a lamp of forty times its light a few units
    /// on, where a ranking by reach alone would give the candle the slot. A stable sort keeps the
    /// order lights were made in among equals.
    /// </remarks>
    internal static IEnumerable<int> Rank(IReadOnlyList<RenderLight> lights, IEnumerable<int> candidates, System.Numerics.Vector3? eye,
        System.Numerics.Matrix4x4? camera, float distance) =>
        Rank(lights, candidates, [(eye, camera)], distance);

    /// <summary>
    /// The candidates in the order they matter to any of <paramref name="views"/>, best first, a
    /// light some camera sees before one none does, then the one whose light reaching an eye,
    /// weighed by the share of that view's picture its reach covers, is greatest, then the one
    /// whose reach comes nearest an eye, so a render target looking where the window does not has
    /// the lights it sees shadowed too.
    /// </summary>
    /// <remarks>
    /// The share weighs a lamp lighting a wall across the view above a brighter one lighting a
    /// corner of it, so the light that lights most of the picture keeps its shadows (<see cref="Share"/>).
    /// The views' eyes and cameras take a place against <paramref name="origin"/>, as
    /// <see cref="PlacedViews"/> gives them, and each light's place is taken against it too, in
    /// doubles, so lights far from the world's origin rank as they would at it.
    /// </remarks>
    internal static IEnumerable<int> Rank(IReadOnlyList<RenderLight> lights, IEnumerable<int> candidates,
        IReadOnlyList<(System.Numerics.Vector3? Eye, System.Numerics.Matrix4x4? Camera)> views, float distance, RenderOrigin origin = default)
    {
        System.Numerics.Vector3 Place(int i) => origin.Against(lights[i].Position);
        // How far a light's reach is from an eye, 0 inside it, and the distance itself for a light
        // with no range, the nearest of the views' eyes.
        float ReachFrom(int i, System.Numerics.Vector3? eye)
        {
            var light = lights[i];
            if (eye is not { } at) return 0;
            var away = System.Numerics.Vector3.Distance(Place(i), at);
            return light.Range > 0 ? MathF.Max(0, away - light.Range) : away;
        }
        float Reach(int i) => views.Count == 0 ? 0 : views.Min(view => ReachFrom(i, view.Eye));
        // The light reaching a view's eye, its brightness over one plus the square of how far its
        // reach is from the eye, times the share of the view's picture its reach covers, the most
        // of any view.
        float Reaching(int i)
        {
            var light = lights[i];
            var brightness = 0.2126f * light.EmittedColor.X + 0.7152f * light.EmittedColor.Y + 0.0722f * light.EmittedColor.Z;
            if (views.Count == 0) return brightness;
            var radius = light.Range > 0 ? light.Range : distance;
            return views.Max(view =>
            {
                var reach = ReachFrom(i, view.Eye);
                return brightness / (1 + reach * reach) * (view.Camera is { } camera ? Share(camera, Place(i), radius) : 1);
            });
        }
        bool Seen(int i) => views.Count == 0 || views.Any(view => view.Camera is not { } camera
            || InView(camera, Place(i), lights[i].Range > 0 ? lights[i].Range : distance));
        return candidates.OrderBy(i => Seen(i) ? 0 : 1).ThenByDescending(Reaching).ThenBy(Reach);
    }

    /// <summary>
    /// The share of a view's picture, 0 to 1, that a light's reach of <paramref name="radius"/>
    /// around <paramref name="center"/> covers, the box around it put through
    /// <paramref name="camera"/> and held within the picture, the whole picture where the box
    /// reaches round past the eye.
    /// </summary>
    internal static float Share(System.Numerics.Matrix4x4 camera, System.Numerics.Vector3 center, float radius)
    {
        var low = new System.Numerics.Vector2(float.MaxValue);
        var high = new System.Numerics.Vector2(float.MinValue);
        for (int corner = 0; corner < 8; corner++)
        {
            var at = center + radius * new System.Numerics.Vector3((corner & 1) * 2 - 1, (corner >> 1 & 1) * 2 - 1, (corner >> 2) * 2 - 1);
            var clip = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(at, 1), camera);
            if (clip.W <= 1e-4f) return 1;
            var shown = new System.Numerics.Vector2(clip.X, clip.Y) / clip.W;
            (low, high) = (System.Numerics.Vector2.Min(low, shown), System.Numerics.Vector2.Max(high, shown));
        }
        var (from, to) = (System.Numerics.Vector2.Clamp(low, -System.Numerics.Vector2.One, System.Numerics.Vector2.One),
            System.Numerics.Vector2.Clamp(high, -System.Numerics.Vector2.One, System.Numerics.Vector2.One));
        return MathF.Max(0, to.X - from.X) * MathF.Max(0, to.Y - from.Y) / 4;
    }
}

/// <summary>The reflection probes bound this frame, by slot, which the model pass binds the cubes of.</summary>
internal sealed class BoundProbes
{
    /// <summary>Each bound probe, by the slot its cube is bound at.</summary>
    public readonly List<ReflectionProbes.Probe> Slots = [];

    /// <summary>The window's lighting buffer with its light left linear, which a probe's faces are drawn with.</summary>
    public UniformBufferBinding? CaptureBinding;
}

/// <summary>
/// The shadow of each render target that draws meshes this frame, published by
/// <see cref="LightingUboPrepare"/>: its cascades fitted to the target's own camera, or null when
/// nothing casts one, and the lighting buffer it is drawn with.
/// </summary>
/// <remarks>
/// The spot and point lights are the same for every view, ranked for all of them together. The
/// window's shadow is <see cref="FrameShadow"/>, and its buffer <see cref="FrameLightingBinding"/>.
/// </remarks>
internal sealed class TargetShadows
{
    /// <summary>Each target's shadow and lighting buffer, by its texture id.</summary>
    public readonly Dictionary<int, (FrameShadow? Shadow, UniformBufferBinding Binding)> ByTarget = [];
}

/// <summary>
/// Render-world resource published by <see cref="LightingUboPrepare"/>: the
/// <see cref="UniformBufferBinding"/> for this frame's lighting UBO and the count
/// of valid entries inside it. One object the prepare keeps and fills again in each frame, which
/// <see cref="Frame"/> numbers; consumers should read it transiently rather than caching.
/// </summary>
internal sealed class FrameLightingBinding
{
    // The fillings counted across every binding, so no two frames share a number.
    private static long _frames;

    /// <summary>The lighting buffer's binding, which a descriptor set's update takes.</summary>
    public UniformBufferBinding Binding { get; private set; }

    /// <summary>Number of valid <see cref="LightUboEntry"/> entries in the buffer.</summary>
    public int LightCount { get; private set; }

    /// <summary>Whether an <see cref="EnvironmentMap"/> lights the frame.</summary>
    public bool HasEnvironment { get; private set; }

    /// <summary>
    /// The frame the binding was last filled for, a number no other frame shares.
    /// </summary>
    public long Frame { get; private set; }

    /// <summary>Fills the binding for the next frame and gives it a number of its own.</summary>
    internal FrameLightingBinding Fill(UniformBufferBinding binding, int lightCount, bool hasEnvironment)
    {
        (Binding, LightCount, HasEnvironment) = (binding, lightCount, hasEnvironment);
        Frame = Interlocked.Increment(ref _frames);
        return this;
    }
}


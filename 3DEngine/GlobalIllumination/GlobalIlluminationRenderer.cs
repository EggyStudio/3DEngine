using System.Numerics;
using System.Runtime.InteropServices;
using static Engine.Illumination;

namespace Engine;

/// <summary>
/// Global illumination, as the RadianceCascades module's split cascades, probes kept in a store
/// near the points of the window's depth the eye sees, traced by a ray a point a frame, more in a
/// small view, as far as each probe's share of them goes, through the scene's distance field or the
/// device's own rays, and gathered at each point on the GPU
/// (<see cref="GlobalIlluminationStages.RecordSplitGather"/>), which the model pass adds to the
/// window's light from all around.
/// </summary>
/// <remarks>
/// A ray that meets a surface brings back the light the surface sends along it, its color, which
/// the field paints, times the sun's light where the field lets the sun through to it, the point
/// and spot lights', each that casts shadows where the field lets it through too, and the light the
/// store holds there, so each frame adds a bounce, with its emission. A ray that meets nothing
/// brings back the environment map's light, or the ambient lights' where there is none.
/// </remarks>
internal sealed partial class GlobalIlluminationRenderer : IIlluminationPasses, IDisposable
{
    private static readonly ILogger Logger = Log.Category("Engine.GlobalIllumination");

    // The lights the split cascades' rays light what they meet by, made once light bounces and let
    // go once it does not.
    private GpuGiLights? _lights;
    // The places the glow lights were written in, kept from frame to frame, and how many there were.
    private readonly GlowPlaces _glowPlaces = new();
    private int _glowCount;
    // How many glow lights light each pixel straight, those lit where gi.march is on and none where
    // the split's rays carry the emitters' light.
    private int _glowMarched;
    // Every carried emitter in the order of what it sends about the eye, those past the lit ones
    // too, and whether the light gathered at the window's points holds their light.
    private readonly List<GlowLights.Light> _glowRanked = [];
    private bool _glowInGather;
    // Whether the split's rays take the carried emitters' own light where they meet them.
    private bool _glowAtHits;

    /// <summary>How many emitters are carried as glow lights this frame, and how many of them, those that send the most about the eye, are lit.</summary>
    internal (int Carried, int Lit) Glow => (_glowFound, _glowCount);

    /// <summary>
    /// Whether the split's rays take the carried emitters' own light where they meet them this
    /// frame, as with gi.march off they do where they trace the window's meshes, and no pixel
    /// marches to the glow lights.
    /// </summary>
    internal bool GlowAtHits => _glowAtHits;

    private int _glowFound;
    // The field's cascades built this frame as meshes came or went within them or for the first
    // time, a bit a cascade, and the box around what came or went, where the glow lights' young
    // blends start again.
    private uint _fieldRebuilt;
    private SceneFieldPlan.Box _fieldChanged;
    private GpuRayScene? _rays;
    private CubeMap? _black;
    private long _frame;
    private readonly List<(long Frame, IDisposable Disposable)> _retired = [];

    /// <summary>
    /// How many frames it has lit, by which the split's rays turn their ways and its probes' ages
    /// are counted, set where a test begins the count at another number.
    /// </summary>
    internal long Frame { get => _frame; set => _frame = value; }

    /// <summary>The lights the frame's passes read, or null where light does not bounce.</summary>
    internal GpuGiLights? GiLights => _lights;

    /// <summary>
    /// The window's meshes for the device's ray tracing, built each frame at the top quality where
    /// the device and the split cascades trace rays, or null where none are.
    /// </summary>
    internal GpuRayScene? Rays => _rays;

    /// <summary>
    /// Lights the frame's split cascades and binds their gather for the model pass, or lets them go
    /// where light does not bounce.
    /// </summary>
    public void Draw(RenderContext renderContext, RenderWorld renderWorld)
    {
        _frame++;
        for (int i = _retired.Count - 1; i >= 0; i--)
            if (_frame - _retired[i].Frame >= GpuTextures.RetireFrames)
            {
                _retired[i].Disposable.Dispose();
                _retired.RemoveAt(i);
            }
        // The kernels saved since the frame before, taken before any pass of the light is recorded.
        if (renderContext.Device is GraphicsDevice drawing && GlobalIlluminationStages.Of(drawing).TakeForm() is { } old)
        {
            _retired.Add((_frame, old));
            if (renderWorld.TryGet<GlobalIlluminationSettings>() is { SplitEmptiesAtSaves: true } saves) saves.SplitEmptied = true;
        }
        renderWorld.TryGet<TargetIllumination>()?.ByTarget.Clear();
        if (!BouncesIn(renderWorld) || renderContext.Device is not GraphicsDevice device || !GlobalIlluminationStages.Of(device).CanBounceLight
            || renderWorld.TryGet<SceneFieldBinding>() is not { On: true } field)
        {
            Release(renderWorld.TryGet<SceneFieldRenderer>()?.Plan);
            renderWorld.Remove<IlluminationBinding>();
            return;
        }

        _lights ??= GlobalIlluminationStages.Of(device).CreateLights();
        var plan = renderWorld.TryGet<SceneFieldRenderer>()?.Plan;
        var origin = renderWorld.TryGet<RenderOrigin>();
        var environment = renderWorld.TryGet<EnvironmentMap>() is not null ? renderWorld.TryGet<ModelRenderer>()?.Environment : null;
        _black ??= device.CreateCubeMap(1, 1, new Half[6 * 4]);
        var (view, sampler) = environment is not null ? (environment.View, environment.Sampler) : (_black.View, _black.Sampler);
        var meshes = TracesMeshes(renderWorld, device);
        var lights = Lights(renderWorld, environment is not null, meshes);
        // Whether the sun, the sky or a light differs from the one last told by more than a
        // hundredth, which lets the store's light about it go.
        NoteLights(lights, environment is null ? null : renderWorld.TryGet<ModelRenderer>()?.EnvironmentSource,
            renderWorld.TryGet<GlobalIlluminationSettings>()!.HitsRead(meshes));
        if (Sweeps(renderWorld, device)) NoteSwept(lights, plan);
        if (LightsVoxels(renderWorld, device)) NoteVoxels(lights);
        _fieldRebuilt = 0;
        foreach (var build in plan?.Builds ?? [])
            if (build.Changed is { } changed)
            {
                var around = ChangedBoxes.Around(changed);
                _fieldChanged = _fieldRebuilt == 0 ? around : _fieldChanged.With(around);
                _fieldRebuilt |= 1u << build.Cascade;
                foreach (var box in changed) ChangedBoxes.Put(_splitChanges, box.Grown(build.Cell), GpuSplitStore.MostChanges);
            }
        GlobalIlluminationStages.Of(device).GlobalIlluminationPassesTimed = renderWorld.TryGet<GlobalIlluminationSettings>()!.PassesTimed;
        RecordRays(renderContext, renderWorld, device, plan);
        PlaceLights(lights, origin);
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordLights(renderContext.CommandBuffer, _lights, field.Field, lights, _fieldRebuilt,
            origin.Against(_fieldChanged.Min), origin.Against(_fieldChanged.Max))));

        _glowInGather = false;
        GatherSurfaces(renderContext, renderWorld, device, field.Field, view, sampler);
        renderWorld.Set(new IlluminationBinding(_lights, field.Field, _glowInGather ? 0 : _glowMarched, _surface));
    }

    /// <summary>
    /// Gathers the pixels of render target <paramref name="id"/>, of <paramref name="size"/>, from
    /// the split cascades' store over the depth at half its size of the meshes it draws through
    /// <paramref name="camera"/> that its occlusion was worked out from (<see
    /// cref="AmbientOcclusionRenderer.DrawTarget"/>), after this frame's window's gather and ahead
    /// of its pass, its points asking for probes and tracing their rays in the window's frame after
    /// (<see cref="IIlluminationPasses.GatherView"/>), or reads the swept light at that depth where
    /// the window's frame does.
    /// </summary>
    public void DrawTarget(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera)
    {
        if (_lights is null || renderContext.Device is not GraphicsDevice device || renderWorld.TryGet<SceneFieldBinding>() is not { On: true } field
            || renderWorld.TryGet<GlobalIlluminationSettings>() is null
            || renderWorld.TryGet<TargetOcclusion>()?.Depths.GetValueOrDefault(id) is not { } depth
            || !Matrix4x4.Invert(camera, out _)) return;
        var targets = renderWorld.TryGet<TargetIllumination>();
        if (targets is null) renderWorld.Set(targets = new TargetIllumination());
        var occlusion = renderWorld.TryGet<AmbientOcclusionSettings>() is { On: true }
            ? renderWorld.TryGet<TargetOcclusion>()!.Images.GetValueOrDefault(id)?.View : null;
        var surface = HoldView(renderContext, renderWorld, device, id, depth, size, camera, gather: true, occlusion);
        targets.ByTarget[id] = new IlluminationBinding(_lights, field.Field, _glowInGather ? 0 : _glowMarched, surface);
    }

    /// <summary>
    /// Moves what global illumination keeps by place by a whole step a program moved its world by:
    /// the box of what changed in the field, the lights' places the frame before, so the step is no
    /// change of the lights, the glow lights' places and the cameras the views the split's store
    /// gathers were made through.
    /// </summary>
    public void Move(WorldStep step)
    {
        _fieldChanged = new SceneFieldPlan.Box(step.Moved(_fieldChanged.Min), step.Moved(_fieldChanged.Max));
        _toldLights.Move(step);
        for (int k = 0; k < _splitChanges.Count; k++)
            _splitChanges[k] = new SceneFieldPlan.Box(step.Moved(_splitChanges[k].Min), step.Moved(_splitChanges[k].Max));
        ForgetLamps();
        // The voxels stand in the world's numbers, so all of them are filled again where it
        // moved.
        RetireVoxels();
        _glowPlaces.Move(step);
        foreach (var state in _splitViews.Values)
        {
            (state.Camera, state.Eye, state.Seen) = (step.MovedView(state.Camera), step.Moved(state.Eye), state.Seen is { } noted ? step.Moved(noted) : null);
            if (Matrix4x4.Invert(state.Camera, out var inverse)) state.Inverse = inverse;
        }
    }

    // A view's buffer for the split cascades' gather of its points, as gi_split.slang reads it
    // (ScreenView in screenmarch.slang), with its camera both ways and its eye, and the depth's
    // size and the view's. The matrices lie as they do in memory, which the shaders, reading them
    // column-major, multiply a point by as the CPU does. Each place and matrix is handed against
    // the frame's origin, and a camera whose eye the frame noted (seen) from its eye, so no float
    // of the world's size is in it.
    private byte[] ViewBytes(Matrix4x4 viewProjection, Matrix4x4 inverse, Vector3 eye, ViewEye? seen, Extent2D depth, Extent2D size, RenderOrigin origin)
    {
        var bytes = new byte[GpuSurfaceGather.ViewBytes];
        var placedView = origin.Seen(viewProjection, seen);
        MemoryMarshal.Write(bytes, placedView);
        MemoryMarshal.Write(bytes.AsSpan(64), Matrix4x4.Invert(placedView, out var placedInverse) ? placedInverse : origin.Inverse(inverse));
        var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        var placed = origin.Against(eye);
        (floats[32], floats[33], floats[34]) = (placed.X, placed.Y, placed.Z);
        (floats[36], floats[37], floats[38], floats[39]) = (depth.Width, depth.Height, size.Width, size.Height);
        // Clip space back to the way from the eye, the inverse of the camera made at the world's
        // origin where the frame noted it, else worked out in doubles, so the eye's place cancels
        // out of the translation. It is always found here, since every caller writes a view only
        // once its floats' inverse is, and the eye's translation has an inverse of its own, so the
        // block is never left at zeros.
        if (seen is { } noted && Matrix4x4.Invert(noted.Turned, out var turnedInverse))
            MemoryMarshal.Write(bytes.AsSpan(160), turnedInverse);
        else if (InverseFromEye(viewProjection, eye) is { } fromEye)
            MemoryMarshal.Write(bytes.AsSpan(160), fromEye);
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

    // The lights' places taken against the frame's origin as the passes read them, written in world
    // numbers to be compared with those last told (NoteLights), the point and spot lights' and
    // the glow lights'.
    private void PlaceLights(byte[] lights, RenderOrigin origin)
    {
        var floats = MemoryMarshal.Cast<byte, float>(lights.AsSpan());
        var entries = MemoryMarshal.Cast<byte, LightUboEntry>(lights.AsSpan(64, 16 * 64));
        for (int i = 0; i < (int)floats[12]; i++)
            entries[i].PositionAndKind = origin.Against(entries[i].PositionAndKind);
        GlowLights.Place(lights.AsSpan(GlowLights.Offset, GlowLights.Size), origin, _glowPlaces);
    }

    /// <summary>
    /// Writes the lamps of <paramref name="all"/> into global illumination's lights after the sun and
    /// the sky, the point and spot lights among the first sixteen lights, which the model pass
    /// lights (<see cref="LightingUboPacker.MaxLights"/>), into the sixteen entries the kernels' array
    /// holds, and says how many, so a lamp past them bounces no light it does not give and no entry
    /// is written over the glow lights after them.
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
                // w: 1 for a light that casts shadows, which the split's rays march toward.
                ColorAndShadow = new Vector4(light.EmittedColor, light.CastsShadows ? 1 : 0),
                Cone = new Vector4(light.CosInner, light.CosOuter, 0, 0),
            };
        }
        return count;
    }

    // The lights as gi.slang's GiLights, the sun, the first directional light, the light from all
    // around a ray meets where it meets nothing, the point and spot lights, sixteen at most, and
    // the glow lights.
    private byte[] Lights(RenderWorld renderWorld, bool environment, bool tracesMeshes)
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
        (floats[12], floats[14]) = (count, settings is null ? 1 : settings.AgainOff ? 0 : settings.BounceGain);
        // The small emitters carried as lights, those that send the most about the eye the field
        // lies around, which where the window draws no mesh is the first render target's camera's.
        if (renderWorld.TryGet<GlobalIlluminationSettings>() is not { GlowOff: true }
            && renderWorld.TryGet<SceneFieldRenderer>() is { Plan: { } plan, Eye: { } eye } field)
        {
            _glowFound = GlowLights.Write(bytes.AsSpan(GlowLights.Offset, GlowLights.Size), field.Drawn, eye, plan.CellSize, field.BoundsOf, field.ShareOf,
                _glowPlaces, field.GlowPartsOf, renderWorld.TryGet<RenderOrigin>(),
                renderWorld.TryGet<BloomRenderer>()?.MostExposure(renderWorld.TryGet<FrameEffects>()) ?? 1, _glowRanked);
            _glowCount = (int)MemoryMarshal.Cast<byte, float>(bytes.AsSpan(GlowLights.Offset, 4))[0];
        }
        else
        {
            _glowPlaces.Forget();
            _glowRanked.Clear();
            (_glowCount, _glowFound) = (0, 0);
        }
        // 1 in the glow lights' high corner's w where the split's rays take the carried emitters'
        // own light where they meet them, a hit then taking no glow light in closed form and no
        // pixel lit by them straight, as gi.march off sets where the glow lights are on. The rays
        // take it where they meet the window's meshes alone. Marching the scene field, they meet a
        // small emitter through cells that hold its faces and glow more coarsely than its meshes do
        // and take less of its light than the glow lights give, so the glow lights light each pixel
        // straight there.
        var marched = settings is { GlowMarched: true } || !tracesMeshes;
        _glowMarched = marched ? _glowCount : 0;
        _glowAtHits = settings is not { GlowOff: true } && !marched;
        if (_glowAtHits)
            MemoryMarshal.Cast<byte, float>(bytes.AsSpan(GlowLights.Offset, 32))[7] = 1;
        // 1 in the counts' w where a ray's hit takes every glow light by its own form (gi.points),
        // a value the lights' signature leaves out, so the switch is no change of the lights that
        // would let the store's light go.
        MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, 64))[15] = (renderWorld.TryGet<GlobalIlluminationSettings>() is { PointsOff: true }) ? 1 : 0;
        return bytes;
    }

    // Lets the lights, the ray scene, the split cascades and the swept light go, once no frame in
    // flight reads them.
    private void Release(SceneFieldPlan? plan)
    {
        if (_lights is not null) _retired.Add((_frame, _lights));
        if (_rays is not null) _retired.Add((_frame, _rays));
        if (_surface is not null) _retired.Add((_frame, _surface));
        RetireSplit();
        RetireSweep(plan);
        RetireVoxels();
        (_lights, _rays, _surface) = (null, null, null);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, disposable) in _retired) disposable.Dispose();
        _retired.Clear();
        _lights?.Dispose();
        _rays?.Dispose();
        _surface?.Dispose();
        _split?.Dispose();
        _sweep?.Dispose();
        _voxels?.Dispose();
        _voxelMeshes?.Dispose();
        _voxelLight?.Dispose();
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

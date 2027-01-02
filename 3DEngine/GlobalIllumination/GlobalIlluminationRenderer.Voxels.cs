using System.Numerics;
using System.Runtime.InteropServices;
using RadianceCascades;
using static Engine.Illumination;

namespace Engine;

// The light bounced through the voxel store in place of the split cascades.
internal sealed partial class GlobalIlluminationRenderer
{
    // The store with the still meshes it is filled from, and the light kept in it, or none of
    // them where the light is not taken from the voxels.
    private GpuVoxelStore? _voxels;
    private GpuVoxelMeshes? _voxelMeshes;
    private GpuVoxelLight? _voxelLight;
    private VoxelScene? _voxelScene;
    private VoxelBoxes? _voxelBoxes;
    private VoxelLightFrames? _voxelFrames;

    // What the frame of the light ran with, which a view drawn beside the window after it is lit
    // with, or none where it did not run, and whether the copies of what moves were read.
    private (long Frame, GlobalIlluminationStages.VoxelLit Lit, GpuSceneField Field, bool Copies)? _voxelRan;

    // What moves in the store, from the first frame in which a mesh moves and the light can read
    // it.
    private VoxelMovers? _voxelMovers;
    private readonly VoxelFigures _voxelFigures = new();

    // The color a surface sends light back in by its color, its roughness and its metal.
    private readonly Dictionary<(Vector3, float, float), Vector3> _sentColors = [];

    // The boxes the scene changed in, which the light is told of once the store is filled there
    // again.
    private readonly List<SceneFieldPlan.Box> _voxelChanges = [];

    // How many still meshes the field held as the scene was last looked through.
    private int _voxelStill;

    // Whether the store keeps what began to move where it stood, since no ray can read its copy
    // yet.
    private bool _voxelKeeps;

    // The frame's lights in the world's own numbers, the sun's, the sky's and the lamps'.
    private readonly float[] _voxelLit = new float[LitFloats];

    // Whether the device's memory did not hold the store, so the split cascades light the frames.
    private bool _voxelsLeftOff;

    /// <summary>
    /// The voxel store, or null where the light is not taken from it or not yet.
    /// </summary>
    internal GpuVoxelStore? Voxels => _voxels;

    /// <summary>The light kept in the voxel store, or null where there is none.</summary>
    internal GpuVoxelLight? VoxelLight => _voxelLight;

    /// <summary>The boxes of the voxel store's levels, or null where there is none.</summary>
    internal VoxelBoxes? VoxelBoxes => _voxelBoxes;

    /// <summary>
    /// The still meshes the voxel store is filled from, or null where there are none.
    /// </summary>
    internal VoxelScene? VoxelScene => _voxelScene;

    /// <summary>What moves in the voxel store, or null where nothing did.</summary>
    internal VoxelMovers? VoxelMovers => _voxelMovers;

    // Whether the light is taken from the voxel store in place of the split cascades, where the
    // program asks for it and the device made its kernels.
    private bool LightsVoxels(RenderWorld renderWorld, GraphicsDevice device) =>
        !_voxelsLeftOff && renderWorld.TryGet<GlobalIlluminationSettings>() is { VoxelLight: true } && BouncesIn(renderWorld) && !Sweeps(renderWorld, device)
        && GlobalIlluminationStages.Of(device).LightsVoxels;

    // Notes the lights before they are placed against the frame's origin.
    private void NoteVoxels(ReadOnlySpan<byte> lights) => MemoryMarshal.Cast<byte, float>(lights)[..LitFloats].CopyTo(_voxelLit);

    // Records the frame's fill of the voxel store and its light over the window's points, which
    // take the light from beyond the probes alone until every level is filled. Where the window
    // has no camera of its own the store lies about the eye of the first view that has one, and
    // the light runs for the cells the views' points asked for the frame before.
    private void RunVoxels(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, GpuSceneField field, IImageView environment,
        ISampler environmentSampler)
    {
        if (SplitEyeIn(renderWorld) is not { } eye || renderWorld.TryGet<SceneFieldRenderer>() is not { Plan: { } plan } fields
            || !FillVoxels(renderContext, renderWorld, device, fields, plan, eye))
        {
            if (_surface is not null) _retired.Add((_frame, _surface));
            _surface = null;
            return;
        }
        _splitHoldsAt = _frame;
        var window = WindowGather(renderContext, renderWorld, device, split: false);
        if ((window ?? (_splitViews.Values.FirstOrDefault() is { } held ? Held(held, renderWorld.TryGet<RenderOrigin>()) : null)) is not { } view) return;
        _voxelMovers?.Stand(eye, _voxelBoxes!.Corners);
        var occlusion = window is not null && renderWorld.TryGet<AmbientOcclusionSettings>() is { On: true }
            ? renderWorld.TryGet<AmbientOcclusionImage>()?.View : null;
        Span<float> numbers = stackalloc float[VoxelLightFrames.Floats];
        _voxelFrames!.Write(numbers, _voxelBoxes!.Corners, _voxelLit, _glowRanked, FromEyeOf(view), eye,
            new Extent2D(view.Surface.Width, view.Surface.Height), renderWorld.TryGet<ModelRenderer>()?.EnvironmentSource, occlusion is not null, _voxelMovers);
        var lit = new GlobalIlluminationStages.VoxelLit(_lights!, environment, environmentSampler, occlusion);
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordVoxelLight(renderContext.CommandBuffer, _voxels!, _voxelLight!, lit, view, numbers,
            _voxelFrames.Steps, _voxelMovers, seen: window is not null)));
        _voxelRan = (_frame, lit, field, _voxelMovers is { Read: true });
        // The cells gave the pixels the small emitters' light with the bounced.
        _glowInGather = true;
    }

    private bool GathersVoxels => _voxelRan?.Frame == _frame && _voxelLight is not null;

    /// <inheritdoc />
    public bool MakesAsked => GathersVoxels;

    /// <inheritdoc />
    public (int Views, long Cells) AskedBefore(IGraphicsDevice device) => _voxelLight?.CountedBy((GraphicsDevice)device, _frame) ?? default;

    // A view's way from clip space back to the way from its eye (ViewBytes).
    private static Matrix4x4 FromEyeOf(GlobalIlluminationStages.SplitView view) => MemoryMarshal.Read<Matrix4x4>(view.View.AsSpan(160));

    // Records the light the points of a view drawn beside the window take from the cells as the
    // frame's light left them, and where it counts what they asked for.
    private void LightView(RenderContext renderContext, GraphicsDevice device, GlobalIlluminationStages.SplitView view, Vector3 eye, IImageView? occlusion, bool counts)
    {
        var ran = _voxelRan!.Value;
        Span<float> numbers = stackalloc float[VoxelLightFrames.ViewFloats];
        VoxelLightFrames.WriteView(numbers, FromEyeOf(view), eye, new Extent2D(view.Surface.Width, view.Surface.Height), occlusion is not null);
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordVoxelView(renderContext.CommandBuffer, _voxels!, _voxelLight!,
            ran.Lit with { Occlusion = occlusion }, view, numbers, ran.Copies, counts ? _voxelLight!.CountIn(_frame) : null)));
    }

    // Records what the frame fills of the voxel store, its buffers made once the field holds the
    // scene, and says whether rays may read it.
    private bool FillVoxels(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, SceneFieldRenderer fields, SceneFieldPlan plan, Vector3 eye)
    {
        if (!TakeVoxelScene(renderWorld, device, fields, plan)) return false;
        if (_voxels!.Refused(device, _frame) is var (work, refused))
        {
            if (work.Batch.OfThings) _voxelMovers?.Refuse(work);
            else if (_voxelBoxes!.Refuse(work, refused, _voxelScene!) is > 0 and var lost)
                Logger.Warn($"The voxel store has no room for {lost} regions of the scene, whose surfaces its rays pass through.");
        }
        if (FillMovers(renderContext, renderWorld, device, fields, plan)) return true;
        if (_voxelBoxes!.Next(_voxelScene!, eye) is not { } next) return _voxelBoxes.Shown;
        if (next.Clears) _voxelMovers?.Forget();
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordVoxelFill(renderContext.CommandBuffer, _voxels, _voxelMeshes!, _voxelBoxes, next, _frame)));
        if (_voxelChanges.Count > 0 && !_voxelBoxes.Changes)
        {
            foreach (var box in _voxelChanges) _voxelFrames!.Change(box);
            _voxelChanges.Clear();
        }
        return _voxelBoxes.Shown;
    }

    // Takes what moves once the levels are shown and the light can read it, and says whether the
    // frame fills a thing that came. The still meshes wait for the frame after it, since a
    // frame's batch fills the one or the other.
    private bool FillMovers(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, SceneFieldRenderer fields, SceneFieldPlan plan)
    {
        if (!_voxelBoxes!.Shown) return false;
        // Asked for once the light is shown, so they take nothing from the frames before it.
        GlobalIlluminationStages.Of(device).ExpectCopies();
        if (_voxelMovers is null && !((plan.AnyMoves || fields.AnyPosed) && GlobalIlluminationStages.Of(device).ReadsCopies)) return false;
        _voxelMovers ??= new VoxelMovers(GpuVoxelStore.Form);
        var textures = renderWorld.TryGet<TextureStore>();
        _voxelFigures.Take(fields.PosedMeshes(textures).Select(MemberOf), _frame);
        _voxelMovers.Take(fields.MovingMeshes(textures).Select(CopyOf), _voxelFigures.Now, _voxelBoxes.Changes, _frame);
        if (_voxelMovers.LostAnew() is > 0 and var lost) Logger.Warn($"The voxel store has no room for all of {lost} meshes that move, and its rays pass through what is missing.");
        if (_voxelMovers.Next() is not var (work, scene)) return false;
        var meshes = GpuVoxelMeshes.Create(device, scene, fields, null);
        _retired.Add((_frame, meshes));
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordVoxelFill(renderContext.CommandBuffer, _voxels!, meshes, _voxelBoxes, work, _frame)));
        return true;
    }

    // Takes the still meshes the store is filled from, again where the field built itself again
    // for a mesh that came, went or changed, and says whether there are any to fill it from. A
    // mesh that begins to move stays where it stood until the light can read its copy, so no light
    // passes through it in between.
    private bool TakeVoxelScene(RenderWorld renderWorld, GraphicsDevice device, SceneFieldRenderer fields, SceneFieldPlan plan)
    {
        if (_voxelScene is null && !plan.Whole) return false;
        var stages = GlobalIlluminationStages.Of(device);
        bool keeps = _voxelScene is not null && _voxelMovers is null && plan.AnyMoves && !stages.ReadsCopies && stages.MakesCopies;
        if (_voxelScene is not null && _voxelStill == plan.StillCount && _voxelKeeps == keeps && !plan.Builds.Any(build => build.Changed is not null)) return true;
        (_voxelStill, _voxelKeeps) = (plan.StillCount, keeps);
        List<VoxelScene.Copy> copies = [.. fields.StillMeshes(renderWorld.TryGet<TextureStore>()).Select(CopyOf)];
        if (keeps)
        {
            var moving = fields.MovingMeshes(renderWorld.TryGet<TextureStore>()).Select(mesh => mesh.Mesh).ToHashSet();
            copies.AddRange(_voxelScene!.Copies.Except(copies).Where(copy => moving.Contains(copy.Mesh)).ToArray());
        }
        var changed = _voxelScene is null ? [] : VoxelScene.Between(_voxelScene.Copies, copies);
        if (_voxelScene is not null && changed.Count == 0) return true;
        try
        {
            _voxels ??= GpuVoxelStore.Create(device, GpuVoxelStore.Form);
            _voxelFrames ??= new VoxelLightFrames(GpuVoxelStore.Form, renderWorld.TryGet<GlobalIlluminationSettings>()?.VoxelLightCells);
            _voxelLight ??= GpuVoxelLight.Create(device, _voxelFrames.Shape);
            var scene = new VoxelScene(copies, _voxelScene);
            var meshes = GpuVoxelMeshes.Create(device, scene, fields, _voxelMeshes);
            if (_voxelMeshes is not null) _retired.Add((_frame, _voxelMeshes));
            (_voxelScene, _voxelMeshes) = (scene, meshes);
        }
        catch (DeviceMemoryException e)
        {
            Logger.Warn($"The light in the voxels is left off, the split cascades lighting the frames. {e.Message}");
            _voxelsLeftOff = true;
            RetireVoxels();
            return false;
        }
        _voxelBoxes ??= new VoxelBoxes(GpuVoxelStore.Form);
        if (changed.Count > 0)
        {
            _voxelBoxes.Change(_voxelScene, changed);
            _voxelChanges.AddRange(changed);
        }
        return true;
    }

    // A still mesh as the store is filled with it, in the color it sends light back in.
    private VoxelScene.Copy CopyOf(SceneFieldRenderer.StillMesh mesh)
    {
        var look = (mesh.Color, mesh.Roughness, mesh.Metallic);
        if (!_sentColors.TryGetValue(look, out var sent)) _sentColors[look] = sent = VoxelScene.SentColor(mesh.Color, mesh.Roughness, mesh.Metallic);
        return new VoxelScene.Copy(mesh.Mesh, mesh.Vertices, mesh.Indices, mesh.World, sent, mesh.Stands, mesh.Both);
    }

    // A mesh of a figure in the color its parts are told by.
    private VoxelFigures.Member MemberOf((SceneFieldRenderer.StillMesh Mesh, MeshStore.Binding Binding, Matrix4x4[]? Joints) posed)
    {
        var copy = CopyOf(posed.Mesh);
        return new VoxelFigures.Member(copy with { Color = VoxelMovers.Steady(copy.Color) }, posed.Binding, posed.Joints);
    }

    // Lets the voxel store and its light go once no frame in flight reads them.
    private void RetireVoxels()
    {
        RetireVoxel(_voxels);
        RetireVoxel(_voxelMeshes);
        RetireVoxel(_voxelLight);
        if (_voxelFrames is not null) ForgetViews();
        _voxelRan = null;
        (_voxels, _voxelMeshes, _voxelLight, _voxelScene, _voxelBoxes, _voxelFrames, _voxelMovers) = (null, null, null, null, null, null, null);
        _voxelChanges.Clear();
    }

    // Lets a part of them go. Every frame without the voxels comes by here, so it makes nothing.
    private void RetireVoxel(IDisposable? held)
    {
        if (held is not null) _retired.Add((_frame, held));
    }
}

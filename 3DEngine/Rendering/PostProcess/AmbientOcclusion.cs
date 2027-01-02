using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine;

/// <summary>How strongly the surfaces around a point close off its light from all around, a world resource the renderer reads each frame.</summary>
internal sealed class AmbientOcclusionSettings
{
    /// <summary>How strongly it darkens, 0 for not at all, which draws no pass for it.</summary>
    public float Intensity { get; set; }

    /// <summary>How far from a surface, in world units, the surfaces that close it off are looked for.</summary>
    public float Radius { get; set; } = 0.5f;

    /// <summary>Whether it is worked out this frame.</summary>
    public bool On => Intensity > 0 && Radius > 0;

    /// <summary>How it is worked out from the window's depth, by the horizons unless set.</summary>
    public AmbientOcclusionMethod Method { get; set; }

    /// <summary>The points read around a pixel by the circular occluders, 8 or 16.</summary>
    public int Samples { get; set; } = 16;

    /// <summary>
    /// Whether the circular occluders' own filter pass blends each pixel with its neighbors before
    /// the history takes it, as <c>ao.filter</c> sets it, on unless set.
    /// </summary>
    public bool OwnFilter { get; set; } = true;

    /// <summary>
    /// How far the circular occluders grow a circle seen at a slant, by one over the square root of
    /// the cosine of its slope to the eye until that cosine falls to one over this, the method's
    /// maximum slope compensation, from 1 to <see cref="MostSlopeCompensation"/> and 4 unless set.
    /// </summary>
    public float SlopeCompensation { get; set; } = 4;

    /// <summary>
    /// The most <see cref="SlopeCompensation"/> is held to, at which a circle seen edge on is grown
    /// eight times, so the inverse the main pass takes stays above nothing.
    /// </summary>
    internal const float MostSlopeCompensation = 64;

    /// <summary>
    /// The cosine between a circle's normal and the way to it at and past which the circular
    /// occluders take the circle for the back of a thin surface, the method's backface threshold,
    /// from 0 to 1 and 0.5 unless set.
    /// </summary>
    public float BackfaceThreshold { get; set; } = 0.5f;

    /// <summary>
    /// How much of the slope compensation a back of a thin surface takes as well, from 0 for none to
    /// 1 for all, the method's backface boost, 0 unless set.
    /// </summary>
    public float BackfaceBoost { get; set; }

    /// <summary>
    /// The share of the picture's height a circular occluders' circle may span on the screen, more
    /// than 0 and 0.3 unless set, the share the horizons are held to.
    /// </summary>
    public float ScreenShare { get; set; } = 0.3f;

    /// <summary>
    /// Whether the window's depth the occlusion and the gather read is drawn at the
    /// window's own size rather than half of it, as <c>ao.size full</c> sets it so what each costs
    /// can be read, at half unless set.
    /// </summary>
    public bool FullSize { get; set; }
}

/// <summary>
/// The window's ambient occlusion this frame in red and the share of the sun's light its contact
/// shadows let through in green, which the model pass binds for the window's view.
/// </summary>
internal sealed record AmbientOcclusionImage(IImageView View, ISampler Sampler);

/// <summary>
/// The depth of the window's meshes that cast shadows at half the window's size this frame, which
/// the occlusion is worked out from and global illumination gathers its pixels on, and
/// beside it in <paramref name="Normals"/> the normal the model pass shades each texel's surface
/// with and its face's way in alpha (<c>facecode.slang</c>), or nothing where the depth shows no
/// surface the model pass's own shader draws (<see cref="ModelRenderer.DrawSurfaceNormals"/>).
/// </summary>
internal sealed record WindowDepth(IImageView View, ISampler Sampler, Extent2D Extent, IImageView Normals);

/// <summary>
/// Each render target's depth and occlusion this frame, by the target's texture id, as
/// <see cref="WindowDepth"/> and <see cref="AmbientOcclusionImage"/> are the window's, where it draws
/// meshes through a camera of its own.
/// </summary>
internal sealed class TargetOcclusion
{
    /// <summary>
    /// Each target's depth of its meshes that cast shadows, at half its size, which its pixels are
    /// gathered on.
    /// </summary>
    public Dictionary<int, WindowDepth> Depths { get; } = [];

    /// <summary>Each target's occlusion and the sun's contact shadows, which its model pass binds.</summary>
    public Dictionary<int, AmbientOcclusionImage> Images { get; } = [];
}

/// <summary>
/// The window's ambient occlusion, made of the depth of its meshes drawn at half the window's size
/// ahead of its pass, the occlusion worked out from it by the horizons along two slices a pixel,
/// turned each frame, a pass that blends it with the history the frame before left, and two passes
/// that blur it along each axis without crossing an edge (<c>ao.slang</c>). The model pass
/// multiplies its ambient, environment, probe and bounced light by it, and not the light of lights,
/// which reaches a corner as well as a wall. Where the scene's distance field is built, the
/// occlusion pass also traces the sun's light through it, the share that arrives in the image's
/// green channel, which the model pass multiplies the shadowed directional light by, so the pass
/// runs for the sun's contact shadows alone where the occlusion is off, and where light does not
/// bounce it reads the occlusion from the field too, past what the window shows.
/// </summary>
/// <remarks>
/// <para>
/// The images are made at half the window's size the first frame it is on and again when the
/// window's size changes, and those they replace are destroyed <see cref="GpuTextures.RetireFrames"/>
/// frames later, as are all of them the first frame it is off.
/// </para>
/// <para>
/// The history keeps 0.9 of what a pixel's point held the frame before, found through the frame
/// before's view-projection, where the depth along the view there is within 5% of the point's, and
/// starts again from the frame's own occlusion where it is not, as where a surface comes out from
/// behind another. Where global illumination is on the field's occlusion is left out, since the
/// cascades hold what it would close off, and the two together close off the same light twice,
/// leaving each surface darker than the horizons alone leave it.
/// </para>
/// <para>
/// A render target that draws meshes through a camera of its own has images of its own, worked out
/// the same way from its depth ahead of its pass (<see cref="DrawTarget"/>), and let go the frame
/// after one it is not drawn in. So has the window's view mirrored in a program's plane where the
/// voxel store lights it (<see cref="DrawMirrored"/>). A reflection probe's faces are drawn
/// without it.
/// </para>
/// </remarks>
internal sealed class AmbientOcclusionRenderer : IDisposable
{
    private static readonly ILogger Logger = Log.Category("Engine.AmbientOcclusion");

    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public Matrix4x4 InverseViewProjection;
        public Vector4 EyeAndRadius, TexelAndStrength, Mode, SunAndReach;
    }

    /// <summary>
    /// How many cells of the finest cascade of the scene's distance field the sun's contact
    /// shadows are traced across.
    /// </summary>
    internal const int ContactCells = 32;

    private readonly ReadOnlyMemory<byte> _vertexSpv, _fragmentSpv;
    private readonly DescriptorSetLayoutBinding[] _bindings;
    private IShader? _vertex, _fragment;
    private IDescriptorSetLayout? _layout;
    private ISampler? _sampler;
    private IPipeline? _pipeline, _rememberPipeline;
    private Sized? _sized;
    // Each render target's images and the frame it was last drawn in.
    private readonly Dictionary<int, (Sized Sized, long Drawn)> _targets = [];

    /// <summary>
    /// Reads the cameras each history was written through in a world a program moved by a whole
    /// step, so the frame after the move blends with its history as before.
    /// </summary>
    public void Move(WorldStep step)
    {
        static void Moved(Sized sized, WorldStep step) =>
            sized.View = (step.MovedView(sized.View.ViewProjection), sized.View.Eye is { } eye ? step.Moved(eye) : null);
        if (_sized is { } window) Moved(window, step);
        foreach (var (sized, _) in _targets.Values) Moved(sized, step);
    }
    private readonly List<(long Frame, IDisposable Disposable)> _retired = [];
    private long _frame;

    // What is made for one size of the window, the depth, the occlusion, the image between the
    // blurs and the two histories the frames write in turn, the set each pass reads through, and
    // what the history pass needs of the frame before.
    private sealed class Sized(Extent2D extent, GpuSceneField field, ShadowMap depth, RenderTarget normals, RenderTarget occlusion, RenderTarget across,
        RenderTarget[] histories, IDescriptorSet occlude, IDescriptorSet blurAcross, IDescriptorSet blurDown,
        IDescriptorSet[] remember, IDescriptorSet rememberFirst, IDescriptorSet[] blurRemembered, Func<IImageView, IDescriptorSet> circled) : IDisposable
    {
        // The first pass's set reading the circular occluders' result through each view of it the
        // window has read, made the first time each is read, so no set a frame in flight reads is
        // written again.
        private readonly Dictionary<IImageView, IDescriptorSet> _circled = [];

        public IDescriptorSet Circled(IImageView view) => _circled.TryGetValue(view, out var set) ? set : _circled[view] = circled(view);

        // How many sets read the circular occluders' result.
        public int CircledCount => _circled.Count;

        // Hands each set reading the circular occluders' result to retire, as they let it go.
        public void ForgetCircled(Action<IDisposable> retire)
        {
            foreach (var set in _circled.Values) retire(set);
            _circled.Clear();
        }

        public Extent2D Extent { get; } = extent;
        public GpuSceneField Field { get; } = field;
        public ShadowMap Depth { get; } = depth;
        public RenderTarget Normals { get; } = normals;
        public RenderTarget Occlusion { get; } = occlusion;
        public RenderTarget Across { get; } = across;
        public RenderTarget[] Histories { get; } = histories;
        public IDescriptorSet Occlude { get; } = occlude;
        public IDescriptorSet BlurAcross { get; } = blurAcross;
        public IDescriptorSet BlurDown { get; } = blurDown;
        // The history pass writing each history and reading the other, or reading the occlusion
        // alone where no history holds the frame before, and the blur across reading each.
        public IDescriptorSet[] Remember { get; } = remember;
        public IDescriptorSet RememberFirst { get; } = rememberFirst;
        public IDescriptorSet[] BlurRemembered { get; } = blurRemembered;
        // The history written last, the frame it was written in, and the camera then, with its eye
        // where the frame noted it.
        public int Written { get; set; }
        public long WrittenIn { get; set; } = long.MinValue;
        public (Matrix4x4 ViewProjection, ViewEye? Eye) View { get; set; }

        public void Dispose()
        {
            foreach (var set in _circled.Values) set.Dispose();
            Occlude.Dispose();
            BlurAcross.Dispose();
            BlurDown.Dispose();
            foreach (var set in Remember) set.Dispose();
            RememberFirst.Dispose();
            foreach (var set in BlurRemembered) set.Dispose();
            foreach (var history in Histories) history.Dispose();
            Across.Dispose();
            Occlusion.Dispose();
            Normals.Dispose();
            Depth.Dispose();
        }
    }

    /// <summary>Creates the renderer from <c>ao.slang</c>, compiled.</summary>
    public AmbientOcclusionRenderer(ShaderProgram ao) => (_vertexSpv, _fragmentSpv, _bindings) = (ao.Vertex, ao.Fragment, ao.LayoutOf(0));

    /// <summary>
    /// The way toward the frame's shadowed directional light, the sun, and how far its contact
    /// shadows reach, where the scene's distance field is built and there is such a light, which
    /// the model pass reads the image's green channel for.
    /// </summary>
    internal static (Vector3 TowardSun, float Reach)? ContactShadows(RenderWorld renderWorld)
    {
        if (renderWorld.TryGet<SceneFieldSettings>() is not { On: true } field || renderWorld.TryGet<FrameShadow>() is not { } shadow
            || renderWorld.TryGet<RenderLights>() is not { } lights || shadow.Light < 0 || shadow.Light >= lights.All.Count
            || lights.All[shadow.Light].Kind != LightKind.Directional || renderWorld.TryGet<ShadowSettings>()?.Contact == Engine.ContactShadows.Off)
            return null;
        return (-lights.All[shadow.Light].Direction, ContactCells * field.CellSize);
    }

    // What the window's depth was drawn with this frame, for its occlusion to be worked out from,
    // or null where it was not drawn.
    private (Sized Sized, Matrix4x4 Inverse, Vector3 Eye, Extent2D Window, AmbientOcclusionSettings? Settings, (Vector3 TowardSun, float Reach)? Sun,
        (Matrix4x4 ViewProjection, ViewEye? Eye) View)? _window;

    /// <summary>
    /// Draws the window's depth where its occlusion, the sun's contact shadows or the light that
    /// bounces reads it, setting <see cref="WindowDepth"/>, or lets the images go and removes it
    /// when none does or the window has no camera.
    /// </summary>
    public void DrawDepth(RenderContext renderContext, RenderWorld renderWorld)
    {
        _window = null;
        Retire();
        // The circular occluders' images and the window's sets reading them, let go once a frame
        // has passed without them, whichever way it went.
        if (_circular is { Holds: true } && _circularUsed < _frame - 1) ReleaseCircular();
        renderWorld.TryGet<TargetOcclusion>()?.Depths.Clear();
        renderWorld.TryGet<TargetOcclusion>()?.Images.Clear();
        // A target's images not drawn the frame before are let go. A dictionary's entries may be
        // removed while it is read.
        foreach (var (id, (stale, drawn)) in _targets)
        {
            if (drawn >= _frame - 1) continue;
            _retired.Add((_frame, stale));
            _targets.Remove(id);
        }
        var settings = renderWorld.TryGet<AmbientOcclusionSettings>();
        var sun = ContactShadows(renderWorld);
        var bounces = Illumination.BouncesIn(renderWorld);
        // A render target's images are let go only where all of it is off, since a program may draw
        // its scene into render textures alone and the window in 2D.
        var wanted = settings is { On: true } || sun is not null || bounces;
        if (!wanted) Release();
        if (!wanted || renderWorld.TryGet<WindowView>() is not { } view
            || renderWorld.TryGet<SwapchainTarget>() is not { } swapchain || renderContext.Device is not GraphicsDevice device
            || renderWorld.TryGet<ModelRenderer>() is not { } models || renderWorld.TryGet<SceneFieldBinding>() is not { } field
            || !Matrix4x4.Invert(view.Unjittered, out var inverse))
        {
            ReleaseWindow();
            renderWorld.Remove<AmbientOcclusionImage>();
            renderWorld.Remove<WindowDepth>();
            return;
        }

        var halved = settings is { FullSize: true } ? 1u : 2u;
        var extent = new Extent2D(Math.Max(1, swapchain.Extent.Width / halved), Math.Max(1, swapchain.Extent.Height / halved));
        var sized = _sized = Ensure(device, extent, field.Field, _sized, "the window");
        // Through the camera without temporal antialiasing's move, so the occlusion, the gather and
        // the reflections that read this depth hold still under it.
        models.DrawDepth(renderContext, renderWorld, sized.Depth, back: view.Back);
        models.DrawSurfaceNormals(renderContext, renderWorld, sized.Normals, sized.Depth.DepthView, back: view.Back);
        renderWorld.Set(new WindowDepth(sized.Depth.DepthView, sized.Depth.Sampler, extent, sized.Normals.ColorView));
        _window = (sized, inverse, view.Eye, swapchain.Extent, settings, sun,
            (view.Unjittered, view.Turned is { } turned ? new ViewEye(view.Eye, turned * view.Back) : null));
    }

    /// <summary>
    /// Works out the window's occlusion as <see cref="AmbientOcclusionSettings"/> say, and the sun's
    /// contact shadows where the scene's distance field is built, from the depth
    /// <see cref="DrawDepth"/> drew, setting <see cref="AmbientOcclusionImage"/> for the model pass,
    /// or removes it where both are off, as when global illumination alone reads the depth.
    /// </summary>
    public void Draw(RenderContext renderContext, RenderWorld renderWorld)
    {
        if (_window is not { } window || window.Settings is not { On: true } && window.Sun is null)
        {
            renderWorld.Remove<AmbientOcclusionImage>();
            return;
        }
        Occlude(renderContext, window.Sized, window.Inverse, window.Eye, window.Window, window.Settings, window.Sun,
            Illumination.BouncesIn(renderWorld), renderWorld.TryGet<RenderOrigin>(), window.View, circular: true);
        renderWorld.Set(new AmbientOcclusionImage(window.Sized.Occlusion.ColorView, _sampler!));
    }

    /// <summary>
    /// Draws the depth of the meshes render target <paramref name="id"/>, of <paramref name="size"/>,
    /// draws through <paramref name="camera"/> and works out its occlusion and the sun's contact
    /// shadows from it ahead of its pass, setting both in
    /// <see cref="TargetOcclusion"/> for its model pass and its gather.
    /// </summary>
    public void DrawTarget(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera) =>
        DrawView(renderContext, renderWorld, id, size, camera, null);

    /// <summary>
    /// Draws the depth of the window's meshes through <paramref name="camera"/>, the window's
    /// mirrored in a plane, and works out the occlusion and the sun's contact shadows of that
    /// view of <paramref name="size"/>, both set in <see cref="TargetOcclusion"/> by
    /// <paramref name="id"/>.
    /// </summary>
    /// <param name="renderContext">The frame's commands and device.</param>
    /// <param name="renderWorld">The frame's world.</param>
    /// <param name="id">The key the view is kept by, apart from every render target's id.</param>
    /// <param name="size">The view's pixels.</param>
    /// <param name="camera">The mirrored camera, its near plane laid along the plane.</param>
    /// <param name="window">
    /// The window's camera with its eye at nothing, whose picture is as high a unit away as the
    /// mirrored one's, which the mirrored camera's own depth does not give.
    /// </param>
    public void DrawMirrored(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera, Matrix4x4 window) =>
        DrawView(renderContext, renderWorld, id, size, camera, window);

    // Draws a view's depth and works out its occlusion, a render target's of its own meshes, or
    // where the camera of a window is given the window's own through another camera.
    private void DrawView(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera, Matrix4x4? window)
    {
        var settings = renderWorld.TryGet<AmbientOcclusionSettings>();
        var sun = ContactShadows(renderWorld);
        var bounces = Illumination.BouncesIn(renderWorld);
        if (settings is not { On: true } && sun is null && !bounces || renderContext.Device is not GraphicsDevice device
            || renderWorld.TryGet<ModelRenderer>() is not { } models || renderWorld.TryGet<SceneFieldBinding>() is not { } field
            || !Matrix4x4.Invert(camera, out var inverse) || LightingUboPrepare.EyeOf(camera, renderWorld.TryGet<ModelDrawList>()) is not { } eye)
            return;

        var extent = new Extent2D(Math.Max(1, size.Width / 2), Math.Max(1, size.Height / 2));
        var sized = Ensure(device, extent, field.Field, _targets.TryGetValue(id, out var made) ? made.Sized : null,
            window is null ? $"render texture {id}" : "the mirrored view");
        _targets[id] = (sized, _frame);
        var (meshes, through) = window is null ? (id, (Matrix4x4?)null) : (0, camera);
        models.DrawDepth(renderContext, renderWorld, sized.Depth, meshes, viewProjection: through, faced: window is not null);
        models.DrawSurfaceNormals(renderContext, renderWorld, sized.Normals, sized.Depth.DepthView, meshes, viewProjection: through);
        var targets = renderWorld.TryGet<TargetOcclusion>();
        if (targets is null) renderWorld.Set(targets = new TargetOcclusion());
        targets.Depths[id] = new WindowDepth(sized.Depth.DepthView, sized.Depth.Sampler, extent, sized.Normals.ColorView);
        if (settings is not { On: true } && sun is null) return;
        Occlude(renderContext, sized, inverse, eye, size, settings, sun, bounces, renderWorld.TryGet<RenderOrigin>(),
            (camera, renderWorld.TryGet<ModelDrawList>()?.EyeOf(camera)),
            heightPerUnit: window is { } measured && Matrix4x4.Invert(measured, out var back) ? HeightPerUnit(back, Vector3.Zero) : null);
        targets.Images[id] = new AmbientOcclusionImage(sized.Occlusion.ColorView, _sampler!);
    }

    // The occlusion of a view of size, through the inverse of its camera from its eye, worked out
    // into its images from the depth drawn into them, blended with its history, and blurred
    // across and down. Where light bounces, the cascades hold what the field's occlusion would
    // close off. The passes take the depth's points against the frame's origin, as the field's
    // corners are handed, and the history its way from clip space to the frame before's from the
    // camera (view) and the frame before's eyes (RenderOrigin.Reprojection). The picture's height
    // a unit away is the camera's own unless it is given.
    private void Occlude(RenderContext renderContext, Sized sized, Matrix4x4 inverse, Vector3 eye, Extent2D size,
        AmbientOcclusionSettings? settings, (Vector3 TowardSun, float Reach)? sun, bool bounces, RenderOrigin origin,
        (Matrix4x4 ViewProjection, ViewEye? Eye) view, bool circular = false, float? heightPerUnit = null)
    {
        var on = settings is { On: true };
        // The circular occluders' result for the window, recorded ahead of the first pass, which
        // reads it in place of the horizons.
        var circled = circular && on && settings!.Method == AmbientOcclusionMethod.CircularOccluders && view.Eye is { } turned
            && renderContext.Device is GraphicsDevice device && Circular(device) is { } occluders
            ? occluders.Record(renderContext.CommandBuffer, sized.Depth.DepthView, sized.Depth.Sampler, sized.Extent, turned.Turned,
                settings, (uint)(_frame * 2654435761L))
            : null;
        if (circled is not null) _circularUsed = _frame;
        // The camera against the origin from its eye, whose inverse takes the depth's points to
        // places with no float of the world's size in it.
        var placed = origin.Seen(view.ViewProjection, view.Eye);
        var inverted = Matrix4x4.Invert(placed, out var placedInverse);
        if (!inverted) placedInverse = origin.Inverse(inverse);
        var push = new Push
        {
            InverseViewProjection = placedInverse,
            EyeAndRadius = new Vector4(origin.Against(eye), on ? settings!.Radius : 1),
            TexelAndStrength = new Vector4(1f / sized.Extent.Width, 1f / sized.Extent.Height, on ? settings!.Intensity : 0,
                heightPerUnit ?? HeightPerUnit(placedInverse, origin.Against(eye))),
            Mode = new Vector4(0, (float)size.Width / Math.Max(1, size.Height), on ? (bounces ? 2 : 1) + (circled is null ? 0 : 2) : 0, _frame % 4096),
            SunAndReach = sun is var (toward, reach) ? new Vector4(toward, reach) : Vector4.Zero,
        };
        Pass(renderContext, _pipeline!, sized.Occlusion, circled is null ? sized.Occlude : sized.Circled(circled), push);
        var blurAcross = sized.BlurAcross;
        if (on && inverted)
        {
            // The frame before's history is read where it was written the frame before, through
            // the way from this frame's clip space to that frame's.
            var back = sized.WrittenIn == _frame - 1
                ? RenderOrigin.Reprojection(view.ViewProjection, view.Eye, sized.View.ViewProjection, sized.View.Eye) : null;
            var held = back is not null;
            var next = 1 - sized.Written;
            var remember = push with
            {
                InverseViewProjection = back ?? Matrix4x4.Identity,
                SunAndReach = new Vector4(placedInverse.M14, placedInverse.M24, placedInverse.M34, placedInverse.M44),
                Mode = push.Mode with { X = 3, Z = held ? 1 : 0 },
            };
            Pass(renderContext, _rememberPipeline!, sized.Histories[next], held ? sized.Remember[next] : sized.RememberFirst, remember);
            (sized.Written, sized.WrittenIn, sized.View) = (next, _frame, view);
            blurAcross = sized.BlurRemembered[next];
        }
        push.Mode.X = 1;
        Pass(renderContext, _pipeline!, sized.Across, blurAcross, push);
        push.Mode.X = 2;
        Pass(renderContext, _pipeline!, sized.Occlusion, sized.BlurDown, push);
    }

    /// <summary>
    /// The share of the picture's height a unit spans a unit from the eye, through
    /// <paramref name="inverse"/>, the camera's inverse view-projection, from the middle of the
    /// picture and the middle of its top edge at the same depth, half a height apart.
    /// </summary>
    /// <param name="inverse">Takes clip space to places.</param>
    /// <param name="eye">
    /// The camera's eye among those places, from which the distance is taken.
    /// </param>
    internal static float HeightPerUnit(Matrix4x4 inverse, Vector3 eye)
    {
        Vector3 At(float x, float y)
        {
            var p = Vector4.Transform(new Vector4(x, y, 0.5f, 1), inverse);
            return new Vector3(p.X, p.Y, p.Z) / p.W;
        }
        var middle = At(0, 0);
        var halfHeight = Vector3.Distance(At(0, 1), middle);
        return halfHeight > 1e-6f ? Vector3.Distance(middle, eye) / (2 * halfHeight) : 1;
    }

    /// <summary>The window's occlusion after its history and blurs, the occlusion in red, or null where it is not worked out.</summary>
    internal IImage? WindowOcclusion => _sized?.Occlusion.ColorView.Image;

    /// <summary>How many sets the window's first pass holds to read the circular occluders' result through.</summary>
    internal int CircledSets => _sized?.CircledCount ?? 0;

    /// <summary>The window's circular occluders where they have been made.</summary>
    internal CircularOccluders? CircularPart => _circular is { Ready: true } ? _circular : null;

    // The device's circular occluders, their stages compiled and their table read the first time
    // a frame asks for them, or null where they cannot be made, said once.
    private CircularOccluders? _circular;
    private bool _circularFailed;
    private long _circularUsed;

    private CircularOccluders? Circular(GraphicsDevice device)
    {
        if (_circular is { Ready: true } || _circularFailed) return _circular is { Ready: true } ? _circular : null;
        try
        {
            var loader = new SlangLoader();
            byte[] Compute(string file, params string[] defines) =>
                loader.Compile(File.ReadAllText(Path.Combine(loader.ImportDirectory, file)), file, defines).Compute;
            var occluders = CircularOccluders.Of(device);
            occluders.Initialize(Compute("ao_cortao_prepass.slang"), Compute("ao_cortao_main.slang", CircularOccluders.EightOccluders),
                Compute("ao_cortao_main.slang"), Compute("ao_cortao_filter.slang"),
                File.ReadAllBytes(Path.Combine(loader.ImportDirectory, "cortao", "occluders_24x24x16x16.bin")));
            return _circular = occluders;
        }
        catch (Exception e)
        {
            // Whatever stopped them, a stage the caches lack with no compiler, a compiler that
            // would not start, the table's file or the device, the horizons stay, said once.
            _circularFailed = true;
            Logger.Warn($"The circular occluders could not be made, so the ambient occlusion is worked out by its horizons. {e.Message}");
            return null;
        }
    }

    private static void Pass(RenderContext renderContext, IPipeline pipeline, RenderTarget target, IDescriptorSet set, Push push)
    {
        using var pass = renderContext.BeginTrackedRenderPass(new RenderPassDescriptor(
            target.RenderPass, target.Framebuffer, target.Extent, LoadOp.Clear, StoreOp.Store, new ClearColor(1, 1, 1, 1)));
        pass.SetViewport(0, 0, target.Extent.Width, target.Extent.Height, 0, 1);
        pass.SetScissor(0, 0, target.Extent.Width, target.Extent.Height);
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(pipeline, set);
        pass.PushConstants(pipeline, ShaderStageFlags.Fragment, 0, MemoryMarshal.AsBytes(new ReadOnlySpan<Push>(in push)));
        pass.Draw(3);
    }

    // A view's images at extent over field, those it has where they match, or new ones in place of
    // them, named for the view.
    private Sized Ensure(GraphicsDevice device, Extent2D extent, GpuSceneField field, Sized? made, string view)
    {
        if (made is not null && made.Extent == extent && ReferenceEquals(made.Field, field)) return made;
        if (made is not null) _retired.Add((_frame, made));

        _vertex ??= device.CreateShader(new ShaderDesc(ShaderStage.Vertex, _vertexSpv));
        _fragment ??= device.CreateShader(new ShaderDesc(ShaderStage.Fragment, _fragmentSpv));
        _layout ??= device.CreateDescriptorSetLayout(_bindings);
        // The passes read every image at its own size through the depth's nearest sampler, texel
        // for texel, and the model pass reads the occlusion at twice its size through this one,
        // which blends between its texels rather than leaving each a square of four pixels.
        _sampler ??= device.CreateSampler(new SamplerDesc(SamplerFilter.Linear, SamplerFilter.Linear,
            SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge));

        var depth = device.CreateDepthTarget(extent.Width, extent.Height);
        device.Name(depth.DepthView.Image, $"Ambient occlusion depth of {view}");
        // Half floats, a normal's three and its face's way (facecode.slang), with a depth of its
        // own that keeps at each texel the fragment nearest the window's depth.
        var normals = device.CreateRenderTarget(extent.Width, extent.Height, ImageFormat.R16G16B16A16_Float, multisampled: false);
        device.Name(normals.ColorView.Image, $"Surface normals of {view}");
        var occlusion = device.CreateRenderTarget(extent.Width, extent.Height, ImageFormat.R8G8B8A8_UNorm, depth: false, multisampled: false);
        var across = device.CreateRenderTarget(extent.Width, extent.Height, ImageFormat.R8G8B8A8_UNorm, depth: false, multisampled: false);
        device.Name(occlusion.ColorView.Image, $"Ambient occlusion of {view}");
        // Half floats, since the history holds each texel's depth along the view beside it.
        RenderTarget[] histories = [.. Enumerable.Range(0, 2).Select(i =>
        {
            var history = device.CreateRenderTarget(extent.Width, extent.Height, ImageFormat.R16G16B16A16_Float, depth: false, multisampled: false);
            device.Name(history.ColorView.Image, $"Ambient occlusion history {i} of {view}");
            return history;
        })];
        _pipeline ??= device.CreateGraphicsPipeline(new GraphicsPipelineDesc(
            occlusion.RenderPass, _vertex, _fragment,
            BlendEnabled: false,
            Cull: CullMode.None,
            PushConstantRanges: [new PushConstantRange(ShaderStageFlags.Fragment, 0, (uint)Marshal.SizeOf<Push>())],
            DescriptorSetLayouts: [_layout]));
        _rememberPipeline ??= device.CreateGraphicsPipeline(new GraphicsPipelineDesc(
            histories[0].RenderPass, _vertex, _fragment,
            BlendEnabled: false,
            Cull: CullMode.None,
            PushConstantRanges: [new PushConstantRange(ShaderStageFlags.Fragment, 0, (uint)Marshal.SizeOf<Push>())],
            DescriptorSetLayouts: [_layout]));

        // Every pass's set binds the circular occluders' result too, the image it reads where none
        // is read, since one layout serves them all.
        IDescriptorSet Set(IImageView read, IImageView? history = null, IImageView? circled = null)
        {
            var set = device.CreateDescriptorSet(_layout);
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(depth.DepthView, depth.Sampler, 0));
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(read, depth.Sampler, 1));
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(field.View, field.Sampler, 2));
            device.UpdateDescriptorSet(set, new UniformBufferBinding(field.Info, 3, 0, GpuSceneField.InfoBytes), null);
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(history ?? read, depth.Sampler, 4));
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(circled ?? read, depth.Sampler, 5));
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(normals.ColorView, depth.Sampler, 6));
            return set;
        }
        return new Sized(extent, field, depth, normals, occlusion, across, histories,
            Set(across.ColorView), Set(occlusion.ColorView), Set(across.ColorView),
            [Set(occlusion.ColorView, histories[1].ColorView), Set(occlusion.ColorView, histories[0].ColorView)], Set(occlusion.ColorView),
            [Set(histories[0].ColorView), Set(histories[1].ColorView)], circled => Set(across.ColorView, circled: circled));
    }

    // Lets every view's images go, once no frame in flight reads them, on a frame it is off.
    private void Release()
    {
        ReleaseWindow();
        foreach (var (sized, _) in _targets.Values) _retired.Add((_frame, sized));
        _targets.Clear();
    }

    // Hands the circular occluders' images and the window's sets reading them to be destroyed once
    // the frames in flight that might read them have finished.
    private void ReleaseCircular()
    {
        foreach (var gone in _circular!.Release()) _retired.Add((_frame, gone));
        _sized?.ForgetCircled(set => _retired.Add((_frame, set)));
    }

    // Lets the window's images go, on a frame it is off or the window draws no meshes.
    private void ReleaseWindow()
    {
        if (_sized is not null) _retired.Add((_frame, _sized));
        _sized = null;
    }

    // Destroys what was let go once the frames in flight that might read it have finished.
    private void Retire()
    {
        _frame++;
        for (int i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame < GpuTextures.RetireFrames) continue;
            _retired[i].Disposable.Dispose();
            _retired.RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, disposable) in _retired) disposable.Dispose();
        _retired.Clear();
        _sized?.Dispose();
        foreach (var (sized, _) in _targets.Values) sized.Dispose();
        _targets.Clear();
        _pipeline?.Dispose();
        _rememberPipeline?.Dispose();
        _layout?.Dispose();
        _sampler?.Dispose();
        _vertex?.Dispose();
        _fragment?.Dispose();
    }
}

/// <summary>Render graph node that works out the window's ambient occlusion ahead of every pass that lights its meshes.</summary>
internal sealed class AmbientOcclusionNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld) =>
        renderWorld.TryGet<AmbientOcclusionRenderer>()?.Draw(renderContext, renderWorld);
}

/// <summary>
/// Draws the window's half-size depth ahead of its occlusion, its contact shadows and its gather, a
/// node of its own so the profile says what the depth costs apart from what reads it.
/// </summary>
internal sealed class WindowDepthNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld) =>
        renderWorld.TryGet<AmbientOcclusionRenderer>()?.DrawDepth(renderContext, renderWorld);
}

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace Engine;

/// <summary>
/// Draws the frame's <see cref="ModelDrawList"/> with <c>model.slang</c>: holds the pipeline, and
/// draws the meshes meant for one target into whichever pass is open.
/// </summary>
/// <remarks>
/// <para>
/// Draws of the model pass's own shader that share a mesh and its five maps are one instanced
/// draw. Each draw is an <see cref="Instance"/> in a vertex buffer stepped per instance, holding
/// its world matrix as a 3x4 and its material's factors, written into this frame's region of a
/// ring, and the batch binds its mesh's buffers from <see cref="GpuMeshes"/> and its maps from
/// <see cref="GpuTextures"/> once, and pushes the view-projection its draws share, which draws
/// through different cameras do not. Opaque batches are drawn in the order each first
/// appears. A translucent draw (<see cref="ModelDraw.IsTranslucent"/>) blends with what is behind
/// it, so it stays out of them and is drawn after, in the order it was recorded, batched only with
/// the draws next to it that share its mesh and set. A translucent draw of a mesh with both sides
/// that is not flat is a batch of its own, drawn twice, by its back faces and then by its front
/// ones, so the far side of a lantern's glass shows through the near side whichever of them the
/// mesh lists first. An <see cref="InstanceGroup"/> the draw list carries, which mesh entities
/// fill, is a batch of its own after the opaque draws, its instances copied into the ring as they
/// are.
/// The frame's lights, packed by <see cref="LightingUboPrepare"/>, are bound once per pass as a
/// second descriptor set.
/// </para>
/// <para>
/// A draw whose material has a shader of the program's own is drawn with a pipeline made from that
/// shader, its vertex stage or <c>model.slang</c>'s when it has none, and a descriptor set of its
/// own holding its uniform values, copied when the draw was recorded, beside its texture. Those
/// sets come from a ring per frame in flight, reused once the GPU is done with that frame. Such a
/// draw is a batch of its own, an instance of one, unless the draws before it share its shader's
/// values, as the copies <c>DrawMeshInstanced</c> records do, which are one batch.
/// </para>
/// <para>
/// The frame's directional shadow is drawn by <see cref="DrawShadow"/> into a <see cref="ShadowMap"/>,
/// each cascade into a tile of it, with <c>model.slang</c>'s vertex stage and no fragment stage, a batch per mesh, so a model shader with a vertex
/// stage of its own casts the shadow of its mesh as it was before that stage moved it. The map
/// is bound beside the lights, or the white texture in its place in a frame with no shadow.
/// </para>
/// <para>
/// A material draws both sides of each face unless it is single-sided, as a glTF file can say,
/// whose draws are batched apart and drawn by a pipeline that leaves the back faces out. Both
/// sides is the default because a model from a format that does not say may wind its triangles
/// either way, and the back of a double-sided face is lit by its normal turned toward the viewer.
/// </para>
/// </remarks>
internal sealed partial class ModelRenderer : IDisposable
{
    /// <summary>
    /// One drawn copy of a mesh as <c>modelpass.slang</c>'s <c>ModelInstance</c> reads it from a
    /// vertex buffer stepped per instance, 96 bytes.
    /// </summary>
    /// <remarks>
    /// It holds nothing of the camera, which the batch pushes, so it is the same through every
    /// camera and light, and the frame writes and copies no view-projection for each.
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Instance
    {
        public const int Size = 96;

        /// <summary>The world matrix's columns, the rows of a 3x4.</summary>
        public Vector4 WorldX, WorldY, WorldZ;
        /// <summary>The material's color, linear.</summary>
        public Vector4 Color;
        /// <summary>The material's emission, linear, in xyz.</summary>
        public Vector4 Emission;
        /// <summary>Metallic, roughness, normal scale and occlusion strength.</summary>
        public Vector4 Factors;

        // Each sRGB byte's linear value, so decoding a draw's color takes lookups, not powers.
        internal static readonly float[] Linear = Enumerable.Range(0, 256).Select(value => Srgb.Decode((byte)value)).ToArray();

        /// <summary>A draw's instance, its color decoded from sRGB to linear.</summary>
        public static Instance Of(in ModelDraw draw)
        {
            var w = draw.World;
            var color = draw.Color;
            return new Instance
            {
                WorldX = new Vector4(w.M11, w.M21, w.M31, w.M41),
                WorldY = new Vector4(w.M12, w.M22, w.M32, w.M42),
                WorldZ = new Vector4(w.M13, w.M23, w.M33, w.M43),
                Color = new Vector4(Linear[color.R], Linear[color.G], Linear[color.B], color.A / 255f),
                // w carries the alpha mode to the fragment stage. Below zero ignores alpha, above
                // zero is a mask's cutoff, and zero blends.
                Emission = new Vector4(draw.Emission, draw.AlphaMode switch
                {
                    MaterialAlphaMode.Opaque => -1,
                    MaterialAlphaMode.Mask => Math.Max(draw.AlphaCutoff, 1e-6f),
                    _ => 0,
                }),
                // No map, no bending, which also keeps the shader from reading the white texture
                // in its place as a normal.
                Factors = new Vector4(draw.Metallic, draw.Roughness, draw.NormalMap == 0 ? 0 : draw.NormalScale, draw.OcclusionStrength),
            };
        }
    }

    // A draw's instance, by reference, since a ModelDraw is about 200 bytes.
    private delegate T InstanceOf<T>(in ModelDraw draw) where T : unmanaged;

    // A run of instances drawn by one call. It is a mesh with a set of maps, or one draw with a
    // shader of its own, by its index in the draw list.
    private struct Batch
    {
        public GpuMeshes.Entry Mesh;
        public IDescriptorSet? Set;
        public int Custom;
        // A batch of a shader of the program's own, its program as the store held it when the batch
        // was gathered, whether the program said its vertex stage keeps its mesh's positions, and
        // how far from its surface the program said it reads the shadowed sun's light, or null, or
        // ShaderStore.ReadsNoLight for a shader that reads none of it.
        public ShaderProgram? Program;
        public bool KeepsPositions;
        public float? LightReach;
        // The index of the draw list's group whose instances it draws, or -1 for draws.
        public int Group;
        public CullMode Cull;
        public bool Points;
        public bool Blend;
        public bool Depth;
        // Whether its draws' material cuts nothing out, so its pipeline's alpha test is folded away.
        public bool Solid;
        // Whether its draws' material cuts out below a cutoff, so its pipeline takes the alpha as
        // the samples it covers.
        public bool Masked;
        // Whether the view's depth leaves its draws out or holds them in part, as one that casts no
        // shadow or is seen through, so its pipeline takes none of what was gathered there.
        public bool OffDepth;
        // The faces left out of the first of the two draws of a see-through mesh with both sides
        // that has no copy beside it or is drawn by a program's own shader, the second leaving out
        // the others, or none for a batch drawn once.
        public CullMode LeftOutFirst;
        // Whether its draws are copies of a see-through mesh with both sides and the pass's own
        // shader, which stand a second time in the instances after its Count, two for each, one
        // that keeps the side facing away and then one that keeps the side facing the eye, which
        // the passes that color a view draw in place of the first Count.
        public bool Sided;
        // World to clip space, pushed for the call, the camera's that its draws were recorded through.
        public Matrix4x4 ViewProjection;
        // The pixels its draws are kept to, or null for the whole target.
        public ScissorRect? Scissor;
        // What the shadow pass draws it with, nothing, a solid shadow or one its material cuts out.
        public ShadowKind Shadow;
        // The shares of the radius each color travels under the surface and the radius, where its
        // draws scatter light under it (ModelDraw.Subsurface), or zero, a batch holding one alone.
        public Vector4 Subsurface;
        // How thick its draws' parts are at most where they scatter (ModelDraw.SubsurfaceThickness), or 0.
        public float Thickness;
        public uint First;
        public uint Count;
        // A group's blocks in the call's block list, or none for draws.
        public int BlockStart;
        public int BlockCount;
        // Whether it is one draw in a block whose mesh has parts (GpuMeshes.Entry.Parts), which
        // each pass draws as the runs it sees, and that draw's world matrix against the frame's
        // origin, by which a pass takes its planes into the mesh's space to test the runs' boxes.
        public bool InParts;
        public Matrix4x4 World;
    }

    private readonly ReadOnlyMemory<byte> _vertexSpv;
    private readonly ReadOnlyMemory<byte> _streamsVertexSpv;
    private IShader? _streamsVertexShader;
    private readonly ReadOnlyMemory<byte> _shadowVertexSpv;
    private readonly ReadOnlyMemory<byte> _shadowMaskSpv;
    private IShader? _shadowVertexShader;
    private IShader? _shadowMaskShader;
    private IShader? _vertexShader;
    // The fragment stages of each build, model.slang's and model_streams.slang's, by ModelBuild,
    // none for a build that was not made, whose frames draw with the whole.
    private readonly byte[]?[] _fragmentSpvs = new byte[]?[3], _streamsFragmentSpvs = new byte[]?[3];
    private readonly IShader?[] _fragmentShaders = new IShader?[3], _streamsFragmentShaders = new IShader?[3];
    // The model pass's own pipelines, by the pass they draw in, since the window's and a target's
    // can differ in format.
    private readonly Dictionary<(IRenderPass Pass, CullMode Cull, bool Points, bool Blend, Streams Streams, bool Depth, ModelBuild Build, VertexFormat? Positions, bool Solid, bool Masked, bool OffDepth, bool Equal, bool OneOfTwo, bool Sided), IPipeline> _pipelines = [];
    // The pipelines of the depth draw the window's scene pass draws before its colors
    // (DepthPipeline), and the cut of a masked material, model_depth.slang's or, for a mesh with
    // streams, model_depth_streams.slang's, without which a masked batch is colored with no depth
    // drawn for it first.
    private readonly Dictionary<(IRenderPass Pass, CullMode Cull, Streams Streams, VertexFormat? Positions, bool Solid, bool Masked), IPipeline> _depthPipelines = [];
    private readonly byte[]? _depthCutSpv, _depthCutStreamsSpv;
    // The calls the cull of each batch whose depth is drawn first kept, which both rounds draw
    // from, and where each planned batch's calls lie among them, by its place in the plan.
    private readonly List<SeenCall> _kept = [];
    private (int Start, int Count)[] _keptOf = [];
    private IShader? _depthCutShader, _depthCutStreamsShader;

    // How a pipeline reads a mesh's colors and second texture coordinates beside its vertices, not
    // at all, a vertex at a time from the mesh, which has both where it has either, or once from a
    // buffer of one default element, for a shader of the program's own that reads them on a mesh
    // without them. The pass's own pipeline reads them only for a mesh that has them, so a mesh
    // without them draws through model.slang, reading its vertices alone.
    private enum Streams : byte { None, PerVertex, Default }

    // How a pipeline feeds CUSTOM0 at binding 5 to a shader of the program's own that reads it, a
    // vertex at a time from the mesh's stream of the program's own, in its format, or once from
    // sixteen bytes of zeros in a format of the input's class, since Vulkan reads an attribute of
    // one class into an input of the other as nothing it defines.
    private readonly record struct StreamFeed(VertexFormat Format, bool PerVertex)
    {
        // The feed for an input from a mesh's stream, or from the zeros where it has none.
        public static StreamFeed For(ShaderInput input, MeshStreamFormat? stream) => stream switch
        {
            MeshStreamFormat.UInt => new(VertexFormat.UInt, true),
            MeshStreamFormat.UInt2 => new(VertexFormat.UInt2, true),
            MeshStreamFormat.Float => new(VertexFormat.Float, true),
            MeshStreamFormat.Float4 => new(VertexFormat.Float4, true),
            MeshStreamFormat.UNorm8x4 => new(VertexFormat.UNormR8G8B8A8, true),
            _ => new(input.Integer ? VertexFormat.UInt2 : VertexFormat.Float4, false),
        };

        // Bytes a vertex, or none for the zeros every vertex reads.
        public uint Stride => !PerVertex ? 0u : Format switch
        {
            VertexFormat.UInt2 => 8u,
            VertexFormat.Float4 => 16u,
            _ => 4u,
        };
    }

    // The inputs model.slang's stages take, the mesh's vertex and its instance into the vertex
    // stage and ModelVertexOutput into the fragment stage, past which a shader reads the streams.
    private readonly int _plainVertexInputs;
    private readonly int _plainFragmentInputs;

    // A white color and a second texture coordinate of zero, bound with a stride of 0, and 32 bytes
    // of zeros, read as CUSTOM0 on a mesh without a stream of the program's own and as the normal
    // and texture coordinate of a mesh of positions alone.
    private IBuffer? _defaultColor;
    private IBuffer? _defaultTexcoords2;
    private IBuffer? _zeros;

    private IBuffer Zeros(IGraphicsDevice gfx)
    {
        if (_zeros is null)
        {
            _zeros = gfx.CreateBuffer(new BufferDesc(32, BufferUsage.Vertex, CpuAccessMode.Write));
            gfx.Map(_zeros).Clear();
            gfx.Unmap(_zeros);
        }
        return _zeros;
    }

    // The meshes of positions alone drawn with the model pass's own shader, which lights them by a
    // zero normal, each warned of once.
    private readonly HashSet<IBuffer> _unlit = [];

    private (IBuffer Colors, IBuffer Texcoords2) DefaultStreams(IGraphicsDevice gfx)
    {
        if (_defaultColor is null)
        {
            _defaultColor = gfx.CreateBuffer(new BufferDesc(4, BufferUsage.Vertex, CpuAccessMode.Write));
            gfx.Map(_defaultColor).Fill(255);
            gfx.Unmap(_defaultColor);
            _defaultTexcoords2 = gfx.CreateBuffer(new BufferDesc(8, BufferUsage.Vertex, CpuAccessMode.Write));
            gfx.Map(_defaultTexcoords2).Clear();
            gfx.Unmap(_defaultTexcoords2);
        }
        return (_defaultColor, _defaultTexcoords2!);
    }
    private IDescriptorSetLayout? _defaultLayout;
    private IDescriptorSetLayout? _materialLayout;
    private IBuffer? _noUniforms;

    // Sets of the model pass's own draws, one per combination of five maps (a base color texture, a
    // normal map, a metallic-roughness map, an emissive map and an occlusion map) by their views and samplers,
    // with the frame each was last bound in. The factors are in each draw's instance, so a thousand
    // entities differing only in color share one set and one draw. A set unbound for RetireFrames
    // frames is freed, since no frame in flight can read it, so the views of unloaded textures do
    // not hold sets forever.
    // The samplers are in the key as well as the views, since a texture's filter changes its sampler
    // and not its view.
    private readonly Dictionary<MapsKey, (IDescriptorSet Set, long Used)> _materialSets = [];

    private readonly record struct MapsKey(
        IImageView V0, ISampler S0, IImageView V1, ISampler S1, IImageView V2, ISampler S2,
        IImageView V3, ISampler S3, IImageView V4, ISampler S4);

    // This call's batches, which batch each draw went into (-1 for none), and the batch of each
    // mesh and set, kept between calls so a frame allocates nothing once they have grown.
    private readonly List<Batch> _batches = [];
    private readonly List<int> _drawBatch = [];
    private readonly List<uint> _filled = [];

    private readonly Dictionary<(int Mesh, IDescriptorSet? Set, (CullMode Cull, bool Points, bool Blend, bool Depth, bool Solid, bool Masked, bool OffDepth) Faces, ShadowKind Shadow, Matrix4x4 ViewProjection, ScissorRect? Scissor, Vector4 Subsurface, float Thickness), int> _batchOf = [];

    private readonly Dictionary<int, View> _views = [];

    // The frame the point lights' faces were last drawn in, once a frame by the first view drawing
    // a shadow, since they look the same from every camera.
    private long _pointsFrame = -1;
    // The shadow last drawn into the map this frame, which a view sharing it does not draw again,
    // and how many shadows the map was drawn with this frame.
    private FrameShadow? _drawnShadow;
    private long _shadowsFrame = -1;

    /// <summary>How many times the shadow map was drawn this frame, once for each shadow views did not share.</summary>
    internal int ShadowMapsDrawn { get; private set; }
    private readonly List<(Kind Kind, IDescriptorSet? Set, ShaderProgram? Program, bool Keeps, float? Reach)> _classified = [];

    // This frame's sets by the draws' five texture ids, cleared each frame, since an id's view can
    // change between frames when its texture is reloaded.
    private readonly Dictionary<(int, int, int, int, int), IDescriptorSet> _setByIds = [];

    /// <summary>How many sets the model pass's own draws hold, one per combination of maps in use.</summary>
    internal int MaterialSetCount => _materialSets.Count;

    /// <summary>How many draw calls the model and shadow passes recorded this frame.</summary>
    internal int DrawCalls { get; private set; }

    // This frame's draw calls by pass, read between frames as DrawCalls is.
    private readonly Dictionary<string, int> _callsByPass = [];

    /// <summary>How many draw calls each pass recorded this frame, the camera's, the depth's, each cascade's and the lights'.</summary>
    internal IReadOnlyDictionary<string, int> CallsByPass => _callsByPass;

    private void Count(string pass, int calls)
    {
        DrawCalls += calls;
        _callsByPass[pass] = _callsByPass.GetValueOrDefault(pass) + calls;
    }
    private long _frames;
    // The lights' sets, a list for each frame in flight, and the set each view took this frame.
    private readonly List<List<IDescriptorSet>> _lightSets = [];
    private readonly Dictionary<int, IDescriptorSet> _lightSetOf = [];
    private int _lightSlot;
    private long _lastFrame;
    private IDescriptorSet? _noLights;
    private IBuffer? _noLightsBuffer;
    private ShadowMap? _shadowMap;
    private ShadowMap? _fillMap;
    private ShadowMap? _pointShadowMap;

    // Maps replaced by ones of another size, kept until no frame in flight reads them.
    private readonly List<(long Frame, ShadowMap Map)> _retiredMaps = [];
    private ShadowMap? _noPointShadowMap;
    // The environment map filtered on the GPU and its sky, made in the frame that first sees the map.
    private FilteredCube? _environment;
    private FilteredCube? _sky;
    private EnvironmentMap? _environmentSource;
    private CubeMap? _noEnvironment;
    // Cubes, probes' maps, the environment's image and the descriptor sets of filters let go, each
    // freed once no frame in flight reads it.
    private readonly List<(long Frame, IDisposable Cube)> _retiredCubes = [];
    private readonly List<Batch> _shadowBatches = [];

    // A shader with textures of its own past the material's five maps has a material layout of its
    // own with them added, and its own ring of sets, by ShaderStore id.
    private const int MaterialBindings = 5;

    // The maps the pass fills itself, modelpass.slang's, at bindings 1 to 5. Any other texture a
    // shader samples is its own.
    private static readonly string[] PassTextures = ["boundTexture", "normalMap", "metallicRoughnessMap", "emissiveMap", "occlusionMap"];
    private readonly Dictionary<int, ShaderSets> _shaderSets = [];
    private readonly List<(long Frame, IDisposable Retired)> _retiredShaderSets = [];

    private sealed class ShaderSets(IDescriptorSetLayout layout) : IDisposable
    {
        public IDescriptorSetLayout Layout { get; } = layout;
        public List<IDescriptorSet>[] Rings { get; } = Enumerable.Range(0, SetRingFrames).Select(_ => new List<IDescriptorSet>()).ToArray();
        public int Next;

        public void Dispose()
        {
            foreach (var ring in Rings)
                foreach (var set in ring) set.Dispose();
            Layout.Dispose();
        }
    }

    // The modules of the program's own shaders, by ShaderStore id, and their pipelines by the pass
    // they draw in.
    private readonly Dictionary<int, (IShader Vertex, IShader Fragment, bool ReadsStreams, ShaderInput? Custom0)> _custom = [];
    // A program's shader's fragment stage with its color held to an eight-bit frame's and decoded,
    // for the HDR frame.
    private readonly Dictionary<int, IShader> _heldFragments = [];
    private readonly Dictionary<(int Shader, IRenderPass Pass, CullMode Cull, bool Points, bool Blend, Streams Streams, bool Depth, bool Held, StreamFeed? Feed, VertexFormat? Positions, bool Solid, bool OffDepth, bool OneOfTwo), IPipeline> _customPipelines = [];

    // Descriptor sets for draws with a shader of their own, a list per frame slot handed out in
    // order each frame and kept for the next time the slot comes round.
    private const int SetRingFrames = GpuTextures.RetireFrames;
    private readonly List<IDescriptorSet>[] _drawSets = Enumerable.Range(0, SetRingFrames).Select(_ => new List<IDescriptorSet>()).ToArray();
    private int _drawSetSlot;
    private int _drawSetNext;
    private long _lastContextFrame;

    /// <summary>
    /// Creates the renderer from the compiled stages of <c>model.slang</c>, and those of
    /// <c>shadow.slang</c>: the vertex stage that draws into the shadow map, without which nothing
    /// casts a shadow, and the fragment stage that cuts a masked surface out of it, without which
    /// every shadow is solid.
    /// </summary>
    /// <param name="model">The compiled <c>model.slang</c>.</param>
    /// <param name="shadow">The compiled <c>shadow.slang</c>.</param>
    /// <param name="streams">The compiled <c>model_streams.slang</c>, for a mesh with a color or a second texture coordinate at each vertex, or none where every mesh is drawn with <c>model.slang</c>.</param>
    /// <param name="subsurface">The compiled <c>subsurface.slang</c>, which draws the window's meshes that scatter light under their surface again for <see cref="SubsurfaceRenderer"/>, or none where no light scatters.</param>
    /// <param name="lampless"><c>model.slang</c> and <c>model_streams.slang</c> compiled with <c>NO_GLOW_LIGHTS</c>, as <paramref name="model"/> and <paramref name="streams"/> were otherwise, which draw a frame with no glow lights (<see cref="ModelBuild.Lampless"/>), or none where such a frame draws whole.</param>
    /// <param name="unbounced">The same compiled with <c>NO_BOUNCE</c>, which draw a frame without global illumination (<see cref="ModelBuild.Unbounced"/>).</param>
    /// <param name="normals">The compiled <c>surface_normals.slang</c>, which draws the normals the
    /// model pass shades the meshes with beside their depth (<see cref="DrawSurfaceNormals"/>), or
    /// none where every reader of the depth takes the normal the depth gives.</param>
    /// <param name="depthCut">The compiled <c>model_depth.slang</c> and
    /// <c>model_depth_streams.slang</c>, which cut a masked material out of the depth the window's
    /// scene pass draws before its colors, the second on a mesh with a color or a second texture
    /// coordinate at each vertex, or none where such a batch is colored with no depth drawn for it
    /// first.</param>
    public ModelRenderer(ShaderProgram model, ShaderProgram shadow, ShaderProgram? streams = null, ShaderProgram? subsurface = null,
        (ShaderProgram? Model, ShaderProgram? Streams) lampless = default, (ShaderProgram? Model, ShaderProgram? Streams) unbounced = default,
        ShaderProgram? normals = null, (ShaderProgram? Model, ShaderProgram? Streams) depthCut = default)
    {
        foreach (var (build, programs) in new[] { (ModelBuild.Whole, (Model: (ShaderProgram?)model, Streams: streams)), (ModelBuild.Lampless, lampless), (ModelBuild.Unbounced, unbounced) })
        {
            _fragmentSpvs[(int)build] = programs.Model?.Fragment;
            // Where there is no model_streams.slang a mesh with streams draws with model.slang.
            _streamsFragmentSpvs[(int)build] = streams is null ? programs.Model?.Fragment : programs.Streams?.Fragment;
        }
        if (subsurface is not null)
            (_subsurfaceVertexSpv, _subsurfaceFragmentSpv, _subsurfaceDepthBindings) = (subsurface.Vertex, subsurface.Fragment, subsurface.LayoutOf(2));
        if (normals is not null)
            (_normalsVertexSpv, _normalsFragmentSpv, _normalsLightsBindings, _normalsDepthBindings) = (normals.Vertex, normals.Fragment, normals.LayoutOf(1), normals.LayoutOf(2));
        _vertexSpv = model.Vertex;
        _streamsVertexSpv = streams?.Vertex ?? model.Vertex;
        _plainVertexInputs = model.InputLocations(ShaderStage.Vertex);
        _plainFragmentInputs = model.InputLocations(ShaderStage.Fragment);
        _shadowVertexSpv = shadow.Vertex;
        _shadowMaskSpv = shadow.Fragment;
        (_depthCutSpv, _depthCutStreamsSpv) = (depthCut.Model?.Fragment, depthCut.Streams?.Fragment);
        // The material and lights sets as model.slang declares them, so a binding added to
        // modelpass.slang reaches every pipeline with no layout typed here.
        _materialBindings = ShaderProgram.Merge([Uniforms], model.LayoutOf(0));
        _lightsBindings = model.LayoutOf(1);
    }

    /// <summary>The build of the model pass the last draw used, which the tests read.</summary>
    internal ModelBuild Drew { get; private set; }

    // The buffer of a program's uniforms, at binding 0 of the material set.
    private static readonly DescriptorSetLayoutBinding Uniforms = new(0, DescriptorType.UniformBuffer, ShaderStageFlags.Vertex | ShaderStageFlags.Fragment);
    private readonly DescriptorSetLayoutBinding[] _materialBindings, _lightsBindings;

    /// <summary>
    /// Draws the meshes meant for <paramref name="target"/> into <paramref name="pass"/>, through
    /// the cameras they were recorded through, or all through <paramref name="viewProjection"/>, as
    /// a reflection probe's face draws the window's, with a shader of the program's own's color
    /// held to what an eight-bit frame keeps of it and decoded where <paramref name="held"/>, as
    /// the HDR frame asks (<see cref="ShaderProgram.HeldToEightBits"/>), leaving out what lies
    /// before the near plane or past the far one where <paramref name="depth"/>, as the view
    /// mirrored in a plane does what lies under it, and a batch whose pipeline a worker still makes
    /// where <paramref name="waitless"/>. Where <paramref name="depthFirst"/>, as the window's
    /// scene pass asks, the depth of every opaque batch the pass's own shader draws solid or cut
    /// out and writes the depth of is drawn before any batch is colored, and those batches are
    /// colored only where their depth equals it, so each pixel is lit by the surface it shows
    /// alone.
    /// </summary>
    public void Draw(TrackedRenderPass pass, IRenderPass renderPass, RenderContext renderContext, RenderWorld renderWorld, int target,
        Matrix4x4? viewProjection = null, int? lights = null, bool held = false, bool depth = false, bool waitless = false, bool depthFirst = false)
    {
        PipelinesPending = false;
        var draws = renderWorld.TryGet<ModelDrawList>();
        var meshes = renderWorld.TryGet<GpuMeshes>();
        var textures = renderWorld.TryGet<GpuTextures>();
        if (draws is null || draws.IsEmpty || meshes is null || textures is null) return;

        var gfx = renderContext.Device;
        var store = renderWorld.TryGet<ShaderStore>();
        BeginFrameOfSets(renderContext);
        RetireUnloadedShaders(store, renderWorld);

        var view = ViewBatches(target, gfx, draws, meshes, textures, store, renderWorld.TryGet<RenderOrigin>());
        var (batches, ring, offset, blocks) = (view.Batches, view.Ring, view.Offset, view.Blocks);

        // A frame draws with the build that leaves out what it does not hold, which shades it as
        // the whole does, leaving out global illumination and the glow lights where global
        // illumination is off, which every view's lighting then says (LightingUboPrepare), and the
        // glow lights' marches where it is on with none marched to, as where the split's rays carry
        // the emitters' light. The window and every target read the frame's one set of lights, so
        // the window's count holds for each.
        var build = !Illumination.BouncesIn(renderWorld) ? ModelBuild.Unbounced
            : renderWorld.TryGet<IlluminationBinding>() is { GlowLights: > 0 } ? ModelBuild.Whole : ModelBuild.Lampless;
        Drew = _fragmentSpvs[(int)build] is null ? ModelBuild.Whole : build;

        var span = CollectionsMarshal.AsSpan(batches);
        Frustum? frustum = null;
        _planned.Clear();
        _waitless = waitless;
        for (int b = 0; b < span.Length; b++)
        {
            ref readonly var batch = ref span[b];
            if (IsAlone(batch.Shadow)) continue;
            ref readonly var through = ref viewProjection.HasValue ? ref Nullable.GetValueRefOrDefaultRef(in viewProjection) : ref batch.ViewProjection;
            if (frustum is null || !frustum.IsOf(through)) frustum = new Frustum(Placed(through), through, depth);
            if (!frustum.SeesAny(batch, blocks)) continue;
            ref readonly var draw = ref batch.Custom >= 0 ? ref draws.Span[batch.Custom] : ref NoDraw;
            // A shader unloaded after the draw was recorded draws with the model pass's own.
            var program = batch.Custom >= 0 ? batch.Program : null;
            var meshStreams = batch.Mesh.Colors is null ? Streams.Default : Streams.PerVertex;
            var streams = meshStreams == Streams.PerVertex ? Streams.PerVertex : Streams.None;
            StreamFeed? feed = null;
            // A program's stages are read where the batch has one, the pass making no empty
            // stages, whose clearing would write the wide registers before the device's calls.
            if (program is not null)
            {
                var modules = CustomModules(gfx, draw.Shader, program);
                streams = modules.ReadsStreams ? meshStreams : Streams.None;
                // A shader of the program's own that reads CUSTOM0 is fed the mesh's stream of the
                // program's own, or zeros where the mesh has none.
                if (modules.Custom0 is { } custom0) feed = StreamFeed.For(custom0, batch.Mesh.Custom?.Format);
            }
            var positions = batch.Mesh.Positions;
            if (positions is not null && program is null && _unlit.Add(batch.Mesh.Indices))
                Logger.Warn("A mesh uploaded from its positions alone is drawn with the model pass's own shader, which lights it by a zero normal. " +
                            "A shader of the program's own gives it the normal its stream packs.");
            // An opaque batch of the pass's own shader drawn solid or cut out and writing its depth
            // has its depth drawn first where the pass asks, a masked one through model_depth.slang
            // or, where its mesh has streams, model_depth_streams.slang. A program's own shader,
            // which may place its fragments where it likes, and what is translucent, drawn as
            // points or writes no depth are drawn once, each fragment lit as it comes.
            var first = depthFirst && program is null && b < view.Opaque && !batch.Points && batch.Depth
                && (batch.Solid || batch.Masked && (streams == Streams.None ? _depthCutSpv : _depthCutStreamsSpv) is not null);
            var depthDrawn = first ? DepthPipeline(gfx, renderPass, renderWorld, batch.Cull, streams, positions, batch.Solid, batch.Masked) : null;
            // A batch drawn twice is planned twice, once for each side, or not at all while a
            // worker makes the pipeline of either.
            var twice = batch.LeftOutFirst != CullMode.None;
            var planned = _planned.Count;
            for (int side = 0; side < (twice ? 2 : 1); side++)
            {
                var cull = !twice ? batch.Cull : side == 0 ? batch.LeftOutFirst : batch.LeftOutFirst == CullMode.Front ? CullMode.Back : CullMode.Front;
                var wanted = program is null
                    ? Pipeline(gfx, renderPass, renderWorld, cull, batch.Points, batch.Blend, streams, batch.Depth, build, positions, batch.Solid, batch.Masked, batch.OffDepth, first, twice, batch.Sided)
                    : CustomPipeline(gfx, renderPass, renderWorld, draw.Shader, program, cull, batch.Points, batch.Blend, streams, batch.Depth, held, feed, positions, batch.Solid, batch.OffDepth, twice);
                if (wanted is null || first && depthDrawn is null)
                {
                    PipelinesPending = true;
                    _planned.RemoveRange(planned, _planned.Count - planned);
                    break;
                }
                Plan(b, wanted, program, streams, feed, positions is not null, depthDrawn);
            }
        }
        _waitless = false;
        OrderOpaque(span, view.Opaque, blocks, viewProjection);

        IPipeline? pipeline = null;
        // The pass pushes its first view whatever the last pass pushed.
        _viewPushed = false;
        // The scissor the pass was begun with is the whole target, which a batch kept to some of it
        // changes, and a face of a probe, drawn through a camera of its own, keeps.
        ScissorRect? scissored = null;
        // Where the depth is drawn first, the first round culls each batch planned with a depth
        // pipeline once, keeps the calls the view sees of it and draws its depth from them, in the
        // order the batches are colored in, and the second colors every batch, those from the
        // calls the first round kept.
        var plannedSpan = CollectionsMarshal.AsSpan(_planned);
        _kept.Clear();
        if (depthFirst && _keptOf.Length < plannedSpan.Length) _keptOf = new (int, int)[plannedSpan.Length];
        for (int round = depthFirst ? 0 : 1; round < 2; round++)
        {
            for (int p = 0; p < plannedSpan.Length; p++)
            {
                ref readonly var planned = ref plannedSpan[p];
                if (round == 0 && planned.Depth is null) continue;
                ref readonly var batch = ref span[planned.Batch];
                ref readonly var through = ref viewProjection.HasValue ? ref Nullable.GetValueRefOrDefaultRef(in viewProjection) : ref batch.ViewProjection;
                var culled = round == 0 || planned.Depth is null;
                if (culled && (frustum is null || !frustum.IsOf(through))) frustum = new Frustum(Placed(through), through, depth);
                var keptTo = viewProjection is null ? batch.Scissor : null;
                if (keptTo != scissored)
                {
                    if (keptTo is { } rect) pass.SetScissor(rect.X, rect.Y, (uint)Math.Max(0, rect.Width), (uint)Math.Max(0, rect.Height));
                    else pass.SetScissor(0, 0, pass.Extent.Width, pass.Extent.Height);
                    scissored = keptTo;
                }
                var (program, streams) = (planned.Program, planned.Streams);
                var drawnWith = round == 0 ? planned.Depth! : planned.Pipeline;
                if (!ReferenceEquals(drawnWith, pipeline))
                {
                    pipeline = drawnWith;
                    PipelinesBound++;
                    pass.SetPipeline(pipeline);
                    pass.SetBindGroup(pipeline, LightsSet(gfx, renderWorld, textures, lights ?? target), index: 1);
                }
                // Every pipeline of the pass takes the push in one range, so a view pushed with one
                // is kept for the next and pushed again only where the view changes.
                PushView(pass, pipeline, through);

                ref readonly var draw = ref batch.Custom >= 0 ? ref draws.Span[batch.Custom] : ref NoDraw;
                pass.SetBindGroup(pipeline, program is null ? batch.Set ?? MaterialSet(gfx, textures, draw) : DrawSet(gfx, renderContext, renderWorld, textures, draw, program));
                if (streams == Streams.None)
                    pass.SetVertexBuffer(0, [batch.Mesh.Vertices, ring!], [0, offset]);
                else
                {
                    var (colors, texcoords2) = streams == Streams.PerVertex ? (batch.Mesh.Colors!, batch.Mesh.Texcoords2!) : DefaultStreams(gfx);
                    pass.SetVertexBuffer(0, [batch.Mesh.Vertices, ring!, colors, texcoords2], [0, offset, 0, 0]);
                }
                if (planned.Feed is { } fed)
                    pass.SetVertexBuffer(5, [fed.PerVertex ? batch.Mesh.Custom!.Value.Buffer : Zeros(gfx)], [0]);
                if (planned.Positions) pass.SetVertexBuffer(6, [Zeros(gfx)], [0]);
                if (batch.Mesh.Counted is null) pass.SetIndexBuffer(batch.Mesh.Indices, 0, batch.Mesh.IndexType);
                int calls;
                if (round == 0)
                {
                    var keptCalls = new KeptCalls(_kept);
                    var start = _kept.Count;
                    _keptOf[p] = (start, Seen(ref keptCalls, batch, blocks, frustum!));
                    calls = DrawKept(pass, batch, CollectionsMarshal.AsSpan(_kept).Slice(start, _keptOf[p].Count));
                }
                else if (planned.Depth is not null)
                    calls = DrawKept(pass, batch, CollectionsMarshal.AsSpan(_kept).Slice(_keptOf[p].Start, _keptOf[p].Count));
                else if (batch.Sided)
                    calls = DrawSides(pass, batch, blocks, frustum!);
                else
                    calls = DrawSeen(pass, batch, blocks, frustum!);
                Count(round == 0 ? "camera depth" : target == 0 ? "camera" : "targets", calls);
            }
        }
        if (scissored is not null) pass.SetScissor(0, 0, pass.Extent.Width, pass.Extent.Height);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var set in _lightSets.SelectMany(s => s)) set.Dispose();
        foreach (var sets in _drawSets)
            foreach (var set in sets) set.Dispose();
        foreach (var (vertex, fragment, _, _) in _custom.Values)
        {
            vertex.Dispose();
            fragment.Dispose();
        }
        foreach (var fragment in _heldFragments.Values) fragment.Dispose();
        foreach (var fragment in _shadowFragments.Values) fragment.Dispose();
        foreach (var (set, _) in _materialSets.Values) set.Dispose();
        foreach (var (_, buffer) in _retiredBuffers) buffer.Dispose();
        foreach (var (_, map) in _retiredMaps) map.Dispose();
        _instanceRing?.Dispose();
        _materialSets.Clear();
        _noUniforms?.Dispose();
        _materialLayout?.Dispose();
        _noLights?.Dispose();
        _shadowMap?.Dispose();
        _fillMap?.Dispose();
        _pointShadowMap?.Dispose();
        _noPointShadowMap?.Dispose();
        _environment?.Dispose();
        _sky?.Dispose();
        _noEnvironment?.Dispose();
        _noBounce?.Dispose();
        _noSurface?.Dispose();
        _noGiLights?.Dispose();
        _lightLinear?.Dispose();
        _lightNearest?.Dispose();
        _specularSharesView?.Dispose();
        _specularShares?.Dispose();
        foreach (var (_, cube) in _retiredCubes) cube.Dispose();
        foreach (var map in _probeMaps) map.Dispose();
        _noIrradiance?.Dispose();
        if (_probeFaces is not null)
            foreach (var face in _probeFaces) face.Dispose();
        if (_probeFaceDepths is not null)
            foreach (var (depth, normals) in _probeFaceDepths)
            {
                depth.Dispose();
                normals.Dispose();
            }
        foreach (var sets in _shaderSets.Values) sets.Dispose();
        foreach (var (_, retired) in _retiredShaderSets) retired.Dispose();
        DisposeSubsurface();
        DisposeSurfaceNormals();
        _shadowMaskShader?.Dispose();
        _shadowVertexShader?.Dispose();
        _depthCutShader?.Dispose();
        _depthCutStreamsShader?.Dispose();
        _noLightsBuffer?.Dispose();
        _defaultLayout?.Dispose();
        foreach (var shader in _fragmentShaders.Concat(_streamsFragmentShaders)) shader?.Dispose();
        _vertexShader?.Dispose();
        _streamsVertexShader?.Dispose();
        _noBuffer?.Dispose();
        _defaultColor?.Dispose();
        _defaultTexcoords2?.Dispose();
        _zeros?.Dispose();
    }
}

/// <summary>
/// Render graph node that draws the window's share of the <see cref="ModelDrawList"/> into the
/// swapchain pass, after the ECS meshes and before the immediate shapes.
/// </summary>
internal sealed class ModelNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld)
    {
        if (renderWorld.TryGet<ActiveSwapchainPass>() is not { } active || renderWorld.TryGet<SwapchainTarget>() is not { } swapchain) return;
        // The window's models were drawn into the HDR frame, on every device that makes one.
        if (renderWorld.TryGet<BloomFrame>() is not null) return;
        renderWorld.TryGet<ModelRenderer>()?.Draw(active.Pass, swapchain.RenderPass, renderContext, renderWorld, target: 0);
        renderWorld.TryGet<ParticleRenderer>()?.Draw(active.Pass, swapchain.RenderPass, renderContext, renderWorld);
    }
}

/// <summary>
/// Render graph node that gathers the window's batches and writes their instances, once a frame,
/// ahead of the depth, the shadows and the model pass that draw them.
/// </summary>
internal sealed class ModelBatchesNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld) =>
        renderWorld.TryGet<ModelRenderer>()?.GatherWindow(renderContext, renderWorld);
}

using System.Diagnostics;

namespace Engine;

/// <summary>
/// Orchestrates the rendering pipeline, extract → graph execution (update → auto-barrier → run
/// per node).
/// </summary>
/// <remarks>
/// <para>
/// Each frame follows a fixed
/// pipeline: <list>
///   <item><description><b>Extract</b> copies relevant game-world data into the <see
/// cref="RenderWorld"/>.</description></item>   <item><description><b>Graph</b> executes <see
/// cref="INode"/> instances in topological order, with automatic   image layout barrier insertion
/// between nodes based on slot data
/// flow.</description></item> </list>
/// </para>
/// </remarks>
/// <seealso cref="RenderWorld"/>
/// <seealso cref="RenderGraph"/>
/// <seealso cref="RendererContext"/>
internal sealed class Renderer : IDisposable
{
    private static readonly ILogger Logger = Log.For<Renderer>();

    private readonly List<IExtractSystem> _extractSystems = new();
    private readonly List<IPrepareSystem> _prepareSystems = new();
    // Each prepare system's name in the frame's timings, taken once as it is added, since the
    // runtime keeps a type's name where a collection lets it go and a frame would make it again.
    private readonly List<string> _prepareNames = new();

    /// <summary>The render-thread resource container.</summary>
    public RenderWorld RenderWorld { get; } = new();

    /// <summary>The render graph defining the execution order of render passes.</summary>
    public RenderGraph Graph { get; } = new();

    /// <summary>The high-level graphics context (device, camera resources,
    /// dynamic allocator).</summary>
    public RendererContext Context { get; }

    /// <summary>Frame timing and adapter diagnostics.</summary>
    public RendererDiagnostics Diagnostics { get; } = new();

    private bool _initialized;
    private Extent2D _cachedSurfaceExtent;

    /// <summary>Creates a new <see cref="Renderer"/> with the specified graphics context.</summary>
    /// <param name="context">The renderer context wrapping the graphics device.</param>
    public Renderer(RendererContext context) =>
        Context = context;

    /// <summary>Initializes the renderer, setting up diagnostics and the default render
    /// graph nodes.</summary>
    /// <param name="world">The game world, used to load shader assets via
    /// <see cref="AssetServer"/>.</param>
    public void Initialize(World world)
    {
        if (_initialized) return;
        _world = world;
        Logger.Info("Initializing the renderer, its diagnostics and its render graph...");
        var sw = Stopwatch.StartNew();
        var shaders = SlangCompiler.Counts;
        // Every shader beside the program, and each build of one this device loads below, compiled
        // at once where the caches lack it, once in a process, so the loads below read them.
        var builds = Builds(Context.Graphics is GraphicsDevice { CanQueryRays: true });
        if (Interlocked.Exchange(ref _compiledAhead, 1) == 0)
            new SlangLoader().CompileAhead((file, defines) => defines.Length == 0 || builds.Any(build => build.File == file && build.Defines.SequenceEqual(defines)));
        var ahead = sw.Elapsed;

        Diagnostics.Initialize(Context.AdapterInfo);
        Logger.Debug("Renderer diagnostics initialized.");

        var server = world.Resource<AssetServer>();
        Graph.AddNode("main_pass", new MainPassNode());

        var model = server.LoadSync<ShaderProgram>("shaders/model.slang");
        // And its builds for a frame that needs less, which lavapipe compiles as it first draws
        // with each pipeline, one for a frame with no glow lights, which leaves their marches out,
        // half the fragment stage, and one for a frame without global illumination, which leaves
        // it out with them.
        const string Whole = "The model pass draws such a frame whole";
        var lampless = Context.Graphics is GraphicsDevice
            ? (Build("model.slang", ["NO_GLOW_LIGHTS"], Whole), Build("model_streams.slang", ["NO_GLOW_LIGHTS"], Whole))
            : default;
        var unbounced = Context.Graphics is GraphicsDevice
            ? (Build("model.slang", ["NO_BOUNCE"], Whole), Build("model_streams.slang", ["NO_BOUNCE"], Whole))
            : default;
        var immediate = server.LoadSync<ShaderProgram>("shaders/immediate.slang");
        var shadow = server.LoadSync<ShaderProgram>("shaders/shadow.slang");
        if (Context.Graphics is GraphicsDevice device)
        {
            device.InitializeSkinning(server.LoadSync<ShaderProgram>("shaders/skin.slang").Compute);
            var scaled = server.LoadSync<ShaderProgram>("shaders/scaled.slang");
            device.InitializePictureShader(scaled.Vertex, scaled.Fragment);
            device.InitializeMeshCounts(server.LoadSync<ShaderProgram>("shaders/mesh_counts.slang").Compute);
            device.InitializeCountedCorners(server.LoadSync<ShaderProgram>("shaders/field_counted.slang").Compute);
            ParticleStages.Of(device).InitializeParticles(server.LoadSync<ShaderProgram>("shaders/particle_step.slang").Compute);
            ParticleStages.Of(device).InitializeParticleSort(server.LoadSync<ShaderProgram>("shaders/particle_sort.slang").Compute);
            SceneFieldStages.Of(device).InitializeSceneField(server.LoadSync<ShaderProgram>("shaders/field_splat.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/field_resolve.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/field_stamp.slang").Compute);
            CubeFilter.Of(device).InitializeProbeFilter(server.LoadSync<ShaderProgram>("shaders/probe_gather.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/probe_mips.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/probe_prefilter.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/probe_irradiance.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/env_gather.slang").Compute);
            CubeFilter.Of(device).InitializeAtmosphere(server.LoadSync<ShaderProgram>("shaders/atmosphere_sky.slang").Compute);
            FogStages.Of(device).InitializeFog(server.LoadSync<ShaderProgram>("shaders/fog_scatter.slang").Compute,
                server.LoadSync<ShaderProgram>("shaders/fog_integrate.slang").Compute);
        }
        RenderWorld.Set(new ParticleRenderer(server.LoadSync<ShaderProgram>("shaders/particles.slang")));
        RenderWorld.Set(new ModelRenderer(model, shadow, server.LoadSync<ShaderProgram>("shaders/model_streams.slang"),
            server.LoadSync<ShaderProgram>("shaders/subsurface.slang"), lampless, unbounced,
            server.LoadSync<ShaderProgram>("shaders/surface_normals.slang"),
            (server.LoadSync<ShaderProgram>("shaders/model_depth.slang"), server.LoadSync<ShaderProgram>("shaders/model_depth_streams.slang"))));
        RenderWorld.Set(new SubsurfaceRenderer(server.LoadSync<ShaderProgram>("shaders/subsurface_blur.slang")));
        RenderWorld.Set(new ImmediateRenderer(immediate.Vertex, immediate.Fragment));
        var bloom = server.LoadSync<ShaderProgram>("shaders/bloom.slang");
        var composite = server.LoadSync<ShaderProgram>("shaders/composite.slang");
        var fxaa = server.LoadSync<ShaderProgram>("shaders/fxaa.slang");
        var exposure = server.LoadSync<ShaderProgram>("shaders/exposure.slang");
        RenderWorld.Set(new BloomRenderer(bloom, composite, fxaa, exposure,
            server.LoadSync<ShaderProgram>("shaders/dof.slang"), server.LoadSync<ShaderProgram>("shaders/motion_blur.slang"),
            server.LoadSync<ShaderProgram>("shaders/velocity.slang"), server.LoadSync<ShaderProgram>("shaders/scene_copy.slang")));
        RenderWorld.Set(new AmbientOcclusionRenderer(server.LoadSync<ShaderProgram>("shaders/ao.slang")));
        RenderWorld.Set(new TemporalRenderer(server.LoadSync<ShaderProgram>("shaders/taa.slang")));
        RenderWorld.Set(new VolumetricFogRenderer(server.LoadSync<ShaderProgram>("shaders/scene_copy.slang")));
        RenderWorld.Set(new SceneFieldRenderer());
        RenderWorld.Set(new MirrorRenderer());
        RenderWorld.Set(new SceneFieldViewRenderer(server.LoadSync<ShaderProgram>("shaders/field_view.slang")));
        AddPrepareSystem(new ImmediateUploadPrepare());
        // The parts plugins added, global illumination's among them, their shaders loaded and their
        // renderers set beside the renderer's own.
        foreach (var part in _parts)
            part.Initialize(this, Context.Graphics as GraphicsDevice, server);

        // Skinned meshes posed before anything draws them, then the scene's field, the window's
        // occlusion and global illumination, then render targets, each drawing the shadow map for
        // its own camera and gathering its own light before its pass, then the window's shadow, so
        // the window's passes can sample the targets and the map as the window's camera needs it.
        Graph.AddNode("skinning", new SkinningNode());
        // A new environment map is filtered ahead of every pass that lights by it.
        Graph.AddNode("environment", new EnvironmentNode());
        Graph.AddNodeEdge("environment", "skinning");
        // The scene's distance field is built after the skins are posed and before the particles
        // that collide with it and every pass that reads it.
        Graph.AddNode("scene_field", new SceneFieldNode());
        Graph.AddNodeEdge("skinning", "scene_field");
        // Particles are stepped beside the skins, before every pass that might draw them.
        Graph.AddNode("particles", new ParticleNode());
        Graph.AddNodeEdge("scene_field", "particles");
        // The window's batches, gathered and their instances written once a frame for every pass
        // that draws them, in a node of their own so the profile gives that cost apart from the
        // first pass to draw them.
        Graph.AddNode("model_batches", new ModelBatchesNode());
        Graph.AddNodeEdge("particles", "model_batches");
        // The window's ambient occlusion and the sun's contact shadows, from a depth of its own
        // drawn ahead of every pass that lights the window's meshes.
        Graph.AddNode("window_depth", new WindowDepthNode());
        Graph.AddNodeEdge("model_batches", "window_depth");
        Graph.AddNode("ambient_occlusion", new AmbientOcclusionNode());
        Graph.AddNodeEdge("window_depth", "ambient_occlusion");
        // The render targets after the window's occlusion, and after global illumination's probes
        // where its part adds them between.
        Graph.AddNode("targets", new TargetsNode());
        Graph.AddNodeEdge("ambient_occlusion", "targets");
        Graph.AddNode("shadows", new ShadowNode());
        Graph.AddNodeEdge("targets", "shadows");
        Graph.AddNode("probes", new ProbeNode());
        Graph.AddNodeEdge("shadows", "probes");
        // The window's view mirrored in a program's plane, which the window's scene reads.
        Graph.AddNode("mirror", new MirrorNode());
        Graph.AddNodeEdge("probes", "mirror");
        // The fog in front of the window's camera, lit through the window's shadow and laid over
        // its scene as the scene is copied.
        Graph.AddNode("fog", new VolumetricFogNode());
        Graph.AddNodeEdge("mirror", "fog");
        // The window's scene is drawn into the HDR target, and spread where bloom is on, before the
        // window's pass tonemaps it into the window.
        Graph.AddNode("hdr_scene", new HdrSceneNode());
        Graph.AddNodeEdge("fog", "hdr_scene");
        Graph.AddNode("bloom", new BloomNode());
        Graph.AddNodeEdge("hdr_scene", "bloom");
        Graph.AddNodeEdge("bloom", "main_pass");
        Graph.AddNode("models", new ModelNode());
        Graph.AddNodeEdge("main_pass", "models");
        Graph.AddNode("immediate", new ImmediateNode());
        Graph.AddNodeEdge("models", "immediate");
        // A cascade of the scene's distance field drawn over the window, where a command asks.
        Graph.AddNode("scene_field_view", new SceneFieldViewNode());
        Graph.AddNodeEdge("immediate", "scene_field_view");
        // The picture brought onto the window, and the interface drawn over it at the window's
        // size.
        Graph.AddNode("present", new PresentNode());
        Graph.AddNodeEdge("scene_field_view", "present");
        Graph.AddNode("interface", new InterfaceNode());
        Graph.AddNodeEdge("present", "interface");
        foreach (var part in _parts)
            part.AddNodes(Graph);
        Logger.Debug("Default MainPassNode added to render graph.");

        // Pipeline cache deduplicates compiled pipelines across nodes.
        var pipelineCache = new PipelineCache(Context.Graphics);
        RenderWorld.Set(pipelineCache);
        Logger.Debug("PipelineCache created and registered in RenderWorld.");

        _initialized = true;
        // What its shaders took, read from a cache or compiled by slangc one after another, which
        // the whole start of a program with no cache is.
        var (read, compiled, compiling) = SlangCompiler.Counts;
        Logger.Info($"Renderer initialized in {sw.ElapsedMilliseconds}ms, {read - shaders.Read} shader stages read from the caches and "
            + $"{compiled - shaders.Compiled} compiled by slangc, {Environment.ProcessorCount} at once, in {ahead.TotalSeconds:0.0} s "
            + $"({(compiling - shaders.Compiling).TotalSeconds:0.0} s of slangc in all) into {new SlangLoader().CacheDirectory}.");
    }

    // Whether this process compiled its shaders ahead, which the first renderer made does.
    private static int _compiledAhead;

    // The frames rendered, and the pipelines the device had made when the frame began, which the
    // first frame's line and that of a frame waiting long on the driver are read against.
    private long _frames;
    private (long Made, TimeSpan Making) _pipelinesBefore;

    // A frame that waited on the driver making pipelines this long or longer says so in the log.
    private static readonly TimeSpan SlowPipelines = TimeSpan.FromMilliseconds(100);

    // Says in the log the first frame's time and the pipelines it made, and any later frame's
    // pipelines where the driver took long over them, each by its shaders and its time, as a first
    // frame with a reflection plane can wait on them.
    // The frames after the last that made pipelines after which the driver's pipelines are written.
    private const int QuietFrames = 120;

    // The frames since one made pipelines, and whether pipelines were made since they were written.
    private int _framesQuiet;
    private bool _pipelinesUnsaved;

    private void LogPipelines(long started)
    {
        if (Context.Graphics is not GraphicsDevice device) return;
        var (made, making) = device.PipelinesMade;
        var (count, time) = (made - _pipelinesBefore.Made, making - _pipelinesBefore.Making);
        _pipelinesBefore = (made, making);
        var named = device.TakePipelinesNamed();
        // The driver's pipelines written to their file once the frames that made some have been
        // followed by QuietFrames that made none, as well as when the device is let go, since a run
        // that ends otherwise, killed or crashed, writes none, and the next run makes them again
        // mid-frame. The write runs on a worker, since a program's pipelines fill a file that holds
        // the frame's thread for several frames to read and write, and its read waits for any
        // compile in flight on a worker.
        _framesQuiet = count > 0 ? 0 : _framesQuiet + 1;
        if (count > 0) _pipelinesUnsaved = true;
        if (_pipelinesUnsaved && _framesQuiet >= QuietFrames)
        {
            _pipelinesUnsaved = false;
            device.SavePipelineCacheAside();
        }
        if (_frames++ == 0)
            Logger.Info($"The first frame took {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms, {count} pipelines made by the driver in {time.TotalMilliseconds:0} ms.");
        else if (time >= SlowPipelines)
            Logger.Info($"Frame {_frames} made {count} pipelines in {time.TotalMilliseconds:0} ms, {string.Join(", ", named)}.");
    }

    /// <summary>
    /// Each build beside the plain ones the engine loads on a device that traces rays where
    /// <paramref name="rays"/> says, the model pass's, the split cascades' kernels' and the
    /// circular occluders' main pass's at eight points a pixel.
    /// </summary>
    internal static (string File, string[] Defines)[] Builds(bool rays)
    {
        string[][] traces = rays ? [[], ["RAY_QUERY"]] : [[]];
        return [("model.slang", ["NO_GLOW_LIGHTS"]), ("model_streams.slang", ["NO_GLOW_LIGHTS"]),
            ("model.slang", ["NO_BOUNCE"]), ("model_streams.slang", ["NO_BOUNCE"]),
            .. traces.SelectMany(build => SplitKernels.Select(kernel => ("gi_split.slang", (string[])[.. build, .. kernel]))),
            .. SweepKernels.Select(kernel => ("gi_sweep.slang", kernel)),
            ("ao_cortao_main.slang", [CircularOccluders.EightOccluders])];
    }

    /// <summary>
    /// The names the kernels of the light swept through the field are built with, its passes in
    /// their order, the one of none adding up what a pixel reads and the two past it reading that
    /// for a view (<c>gi_sweep.slang</c>).
    /// </summary>
    internal static readonly string[][] SweepKernels = [["SWEEP_WALLS"], ["SWEEP_STOPS"], ["SWEEP_LAMPS"], ["SWEEP_SEND"], ["SWEEP_WAVE"], [],
        ["SWEEP_READ"], ["SWEEP_FILL"]];

    /// <summary>
    /// The names each of the split cascades' kernels is built with beside those of its build, the
    /// passes that read where a ray ends alone, the seen points' trace with <c>SEEN_HITS</c> and
    /// the seeds' with <c>SEED_HITS</c> (<c>gi_split.slang</c>), so no kernel holds the whole of
    /// the split's passes for the driver to compile, the two traces again with
    /// <c>NO_GLOW_LIGHTS</c>, for a frame whose hits take no glow light in closed form, and the
    /// glow lights' shares let through to the seen points with <c>GLOW_SHARES</c>.
    /// </summary>
    internal static readonly string[][] SplitKernels = [[], ["SEEN_HITS"], ["SEED_HITS"], ["SEEN_HITS", "NO_GLOW_LIGHTS"], ["SEED_HITS", "NO_GLOW_LIGHTS"], ["GLOW_SHARES"]];

    /// <summary>
    /// The names each kernel of the light in the voxels is built with
    /// (<c>gi_voxel_light.slang</c>), the passes that trace a cell's rays with <c>CELL_RAYS</c>,
    /// the pixels' pass with <c>CELL_PIXELS</c>, those that choose the lamps of a cell
    /// with <c>CELL_LAMPS</c> and all the others with none. Each pass is a pipeline of its
    /// own, which a device makes from the whole of its kernel, so the few large passes stand apart
    /// from the many small ones.
    /// </summary>
    internal static readonly string[][] VoxelLightKernels = [[], ["CELL_RAYS"], ["CELL_PIXELS"], ["CELL_LAMPS"]];

    // A built-in shader compiled with defines, or none, said in the log with otherwise, where the
    // build is not in the cache and there is no compiler to make it.
    internal static ShaderProgram? Build(string file, string[] defines, string otherwise)
    {
        try
        {
            var loader = new SlangLoader();
            return loader.Compile(File.ReadAllText(Path.Combine(loader.ImportDirectory, file)), file, defines);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException)
        {
            Logger.Warn($"{otherwise}, its build with {string.Join(" and ", defines)} not made. {e.Message}");
            return null;
        }
    }

    /// <summary>Registers an extract system that copies game-world data into the <see
    /// cref="RenderWorld"/> each frame.</summary>
    /// <param name="sys">The extract system to add.</param>
    public void AddExtractSystem(IExtractSystem sys) => _extractSystems.Add(sys);

    // The parts plugins added, started with the renderer, their nodes added after its own.
    private readonly List<IRendererPart> _parts = [];

    // The world the renderer started in, which a part added after it started loads its
    // shaders from.
    private World? _world;

    /// <summary>
    /// Adds a part a plugin brings, started as the renderer starts and let go with it, or at once
    /// where the renderer has started, as an offscreen run's does in RenderPlugin's own build,
    /// before the plugins after it add their parts.
    /// </summary>
    internal void AddPart(IRendererPart part)
    {
        _parts.Add(part);
        if (!_initialized || _world is not { } world) return;
        part.Initialize(this, Context.Graphics as GraphicsDevice, world.Resource<AssetServer>());
        part.AddNodes(Graph);
    }

    /// <summary>Registers a prepare system that runs before graph execution each frame.</summary>
    /// <param name="sys">The prepare system to add.</param>
    public void AddPrepareSystem(IPrepareSystem sys)
    {
        _prepareSystems.Add(sys);
        _prepareNames.Add(sys.GetType().Name);
    }

    /// <summary>Executes one full render frame, extract → begin frame → prepare → graph execution →
    /// end frame.</summary>
    /// <param name="world">The game world to read data from during the extract phase.</param>
    public void RenderFrame(World world)
    {
        if (!_initialized) Initialize(world);

        var mark = Stopwatch.GetTimestamp();
        var started = mark;
        if (_frames == 0 && Context.Graphics is GraphicsDevice device) _pipelinesBefore = device.PipelinesMade;
        Logger.FrameTrace("RenderFrame: Running extract systems...");
        RenderWorld.ClearEntities();
        foreach (var sys in _extractSystems)
            sys.Run(world, RenderWorld);
        // The step the world moved by, which each extract system read, let go once all have.
        if (world.TryGetResource<WorldMove>(out var move)) move.Taken();
        Timings.ExtractMs = Lap(ref mark);

        Logger.FrameTrace("RenderFrame: Beginning frame...");
        var (renderCtx, frameCtx, imageIndex) = Context.BeginFrame(RenderWorld);
        // The place every place the frame hands the GPU is taken against (RenderOrigin), the window
        // camera's eye rounded to a step, or where the window draws through no camera the eye of
        // the first render target's camera, as the scene field takes it, or the world's own where
        // none is, set again where it moves.
        var origin = RenderOrigin.Override
            ?? (RenderWorld.TryGet<WindowView>() is { } window ? RenderOrigin.Near(window.Eye)
                : FirstTargetEye(RenderWorld) is { } eye ? RenderOrigin.Near(eye) : RenderOrigin.Zero);
        if (!RenderWorld.Contains<RenderOrigin>() || RenderWorld.Get<RenderOrigin>() != origin)
            RenderWorld.Set(origin);
        // A world the program moved by a whole step (WorldMove) moves what the passes keep by
        // place, the cameras their histories were made through and the light global illumination
        // gathered, before any of them runs, and the scene's field moves its plan as it prepares.
        if (RenderWorld.TryGet<WorldMoved>() is { Step: { } step })
        {
            RenderWorld.TryGet<TemporalRenderer>()?.Move(step);
            RenderWorld.TryGet<BloomRenderer>()?.Move(step);
            RenderWorld.TryGet<AmbientOcclusionRenderer>()?.Move(step);
            RenderWorld.TryGet<IIlluminationPasses>()?.Move(step);
        }
        SyncSurfaceInfo(frameCtx.Extent);
        UpdateDiagnostics(frameCtx.Extent);
        Timings.BeginFrameMs = Lap(ref mark);

        try
        {
            Logger.FrameTrace("RenderFrame: Running prepare systems...");
            var start = mark;
            var prepareCpu = _prepareCpu[_timesTurn];
            prepareCpu.Clear();
            for (int i = 0; i < _prepareSystems.Count; i++)
            {
                _prepareSystems[i].Run(RenderWorld, renderCtx);
                prepareCpu.Add((_prepareNames[i], Lap(ref mark)));
            }
            Timings.PrepareCpu = prepareCpu;
            Timings.PrepareMs = Stopwatch.GetElapsedTime(start, mark).TotalMilliseconds;

            Logger.FrameTrace("RenderFrame: Executing render graph nodes...");
            ExecuteGraph(renderCtx, frameCtx.InFlightIndex);
            Timings.GraphMs = Lap(ref mark);
        }
        catch
        {
            // A frame that fails is never submitted and takes no slot of the frames in flight,
            // while the renderers that keep what they let go for RetireFrames frames have counted
            // it, so a frame after would destroy what one submitted before this still reads, such
            // as a pool whose sets the device is still running. The device is waited for, so the
            // frames before this one have finished.
            Context.Graphics.WaitIdle();
            throw;
        }

        Logger.FrameTrace("RenderFrame: Ending frame...");
        Context.EndFrame(frameCtx, imageIndex);
        Timings.EndFrameMs = Lap(ref mark);
        LogPipelines(started);
    }

    /// <summary>How long the last frame's rendering took, by phase and by node.</summary>
    public RenderTimings Timings { get; } = new();

    // The prepare systems' and the nodes' times of the last two frames, the lists Timings holds
    // and the lists being filled, which swap each frame, so a frame makes no list and a reader
    // of the last frame's times reads lists no frame is writing.
    private readonly List<(string, double)>[] _prepareCpu = [[], []];
    private readonly List<(string, double)>[] _nodeCpu = [[], []];
    private int _timesTurn;

    // What the graph's run keeps from frame to frame, each node's context and the outputs and
    // image layouts of the frame, cleared as each frame begins, so a frame makes none of them.
    private readonly Dictionary<string, RenderGraphContext> _contexts = [];
    private readonly Dictionary<string, SlotValue[]> _outputStore = [];
    private readonly Dictionary<IImage, ImageLayout> _layouts = [];
    private Action<string, SlotValue[]>? _runSubGraph;

    // The node's context for this frame, made the first time the node runs.
    private RenderGraphContext ContextOf(string label, INode node, SlotValue[] inputs)
    {
        var outputs = node.Output().Length;
        if (!_contexts.TryGetValue(label, out var context) || context.OutputCount != outputs)
            _contexts[label] = context = new RenderGraphContext(inputs, outputs, _runSubGraph ??= RunSubGraph);
        context.Begin(inputs);
        return context;
    }

    // The milliseconds since the mark, which moves to now.
    private static double Lap(ref long mark)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(mark, now).TotalMilliseconds;
        mark = now;
        return elapsed;
    }

    /// <summary>Executes the render graph, calling Update → auto-barrier → Run per node. Ends the
    /// active swapchain pass after all nodes.</summary>
    private void ExecuteGraph(RenderContext renderCtx, int inFlightIndex)
    {
        var orderedNodes = Graph.TopologicalOrder();
        var outputStore = _outputStore;
        var layoutTracker = _layouts;
        outputStore.Clear();
        layoutTracker.Clear();

        // A timestamp before the graph and after each node, which the GPU writes as it finishes
        // what came before, read back when this slot comes round again.
        var timer = renderCtx.Device as GraphicsDevice;
        if (timer is not null)
        {
            Timings.NodeGpu = timer.BeginTimestamps(renderCtx.CommandBuffer, inFlightIndex);
            timer.Timestamp(renderCtx.CommandBuffer, inFlightIndex, "start");
        }
        var nodeCpu = _nodeCpu[_timesTurn];
        nodeCpu.Clear();
        var mark = Stopwatch.GetTimestamp();

        // By index, since a foreach over the order's interface would make an enumerator.
        for (int n = 0; n < orderedNodes.Count; n++)
        {
            var (label, node) = orderedNodes[n];
            node.Update(RenderWorld);

            var inputs = Graph.GatherInputs(label, outputStore);

            // TextureView inputs move to ShaderReadOnlyOptimal before they are sampled.
            foreach (var input in inputs)
            {
                if (input.Type != SlotType.TextureView) continue;

                var imageView = input.AsTextureView();
                var image = imageView.Image;
                var currentLayout = layoutTracker.GetValueOrDefault(image, ImageLayout.Undefined);
                if (currentLayout != ImageLayout.ShaderReadOnlyOptimal)
                {
                    renderCtx.Device.CmdPipelineBarrier(
                        renderCtx.CommandBuffer, image, currentLayout, ImageLayout.ShaderReadOnlyOptimal);
                    layoutTracker[image] = ImageLayout.ShaderReadOnlyOptimal;
                }
            }

            var graphCtx = ContextOf(label, node, inputs);
            var device = renderCtx.Device as GraphicsDevice;
            device?.BeginDebugLabel(renderCtx.CommandBuffer, label);
            node.Run(graphCtx, renderCtx, RenderWorld);
            device?.EndDebugLabel(renderCtx.CommandBuffer);

            // Outputs were rendered to, so they are now in ColorAttachmentOptimal.
            var outputs = graphCtx.GetOutputs();
            for (int i = 0; i < outputs.Length; i++)
            {
                if (outputs[i].Type != SlotType.TextureView) continue;
                var imageView = outputs[i].AsTextureView();
                layoutTracker[imageView.Image] = ImageLayout.ColorAttachmentOptimal;
            }
            outputStore[label] = outputs;
            nodeCpu.Add((label, Lap(ref mark)));
            timer?.Timestamp(renderCtx.CommandBuffer, inFlightIndex, label);
        }
        Timings.NodeCpu = nodeCpu;

        // End the shared swapchain pass that MainPassNode left open.
        var activePass = RenderWorld.TryGet<ActiveSwapchainPass>();
        activePass?.Dispose();

        for (int n = 0; n < orderedNodes.Count; n++)
            orderedNodes[n].Node.AfterWindowPass(renderCtx, RenderWorld);
        _timesTurn ^= 1;
    }

    /// <summary>Runs a named sub-graph with forwarded slot values.</summary>
    private void RunSubGraph(string name, SlotValue[] inputs)
    {
        var subGraph = Graph.GetSubGraph(name);
        if (subGraph is null)
        {
            Logger.Warn($"Sub-graph '{name}' not found.");
            return;
        }
        // TODO: implement sub-graph execution (own RenderContext, recursive node iteration).
        Logger.Debug($"Sub-graph '{name}' is not run, since sub-graphs are not implemented.");
    }

    /// <summary>Syncs the render surface dimensions from the current swapchain extent.</summary>
    // The eye the frame noted for the first render target's camera, or none.
    private static System.Numerics.Vector3? FirstTargetEye(RenderWorld renderWorld) =>
        renderWorld.TryGet<ModelDrawList>() is { } draws && draws.Targets() is [var first, ..] && draws.ViewProjectionOf(first) is { } camera
            ? draws.EyeOf(camera)?.Eye : null;

    private void SyncSurfaceInfo(Extent2D extent)
    {
        var surface = RenderWorld.TryGet<RenderSurfaceInfo>();
        if (surface is null)
        {
            surface = new RenderSurfaceInfo();
            RenderWorld.Set(surface);
        }

        if (surface.Apply(ToIntDimension(extent.Width), ToIntDimension(extent.Height)))
        {
            _cachedSurfaceExtent = new Extent2D((uint)surface.Width, (uint)surface.Height);
            Log.For<Renderer>().Info($"Surface resized to {surface.Width}x{surface.Height}");
        }
    }

    /// <summary>Records frame diagnostics (adapter info, extent, surface revision).</summary>
    private void UpdateDiagnostics(Extent2D extent)
    {
        var surface = RenderWorld.TryGet<RenderSurfaceInfo>();
        var effectiveExtent = _cachedSurfaceExtent.Width == 0 ? extent : _cachedSurfaceExtent;
        Diagnostics.RecordFrame(Context.AdapterInfo, effectiveExtent, surface?.Revision ?? 0);
    }

    /// <summary>Clamps an unsigned pixel dimension to a positive integer, minimum 1.</summary>
    private static int ToIntDimension(uint value)
    {
        if (value == 0) return 1;
        if (value > int.MaxValue) return int.MaxValue;
        return (int)value;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Logger.Info("Disposing Renderer and underlying graphics context...");

        // The frames in flight still read the buffers, sets and pipelines destroyed below.
        Context.Graphics.WaitIdle();
        // The pipelines worker threads make are made of the passes' shaders and layouts, freed
        // below, so the teardown waits for them first.
        if (RenderWorld.TryGet<PipelineCache>() is { Making: > 0 } cache)
        {
            Logger.Debug("Waiting for the pipelines worker threads make...");
            cache.WaitForMaking();
        }

        DisposeSystems(_prepareSystems);
        _prepareNames.Clear();
        DisposeSystems(_extractSystems);
        Logger.Debug("Render systems disposed.");

        Graph.Dispose();
        RenderWorld.TryGet<ImmediateRenderer>()?.Dispose();
        RenderWorld.TryGet<ParticleRenderer>()?.Dispose();
        RenderWorld.TryGet<ModelRenderer>()?.Dispose();
        RenderWorld.TryGet<BloomRenderer>()?.Dispose();
        RenderWorld.TryGet<AmbientOcclusionRenderer>()?.Dispose();
        RenderWorld.TryGet<TemporalRenderer>()?.Dispose();
        RenderWorld.TryGet<VolumetricFogRenderer>()?.Dispose();
        RenderWorld.TryGet<SubsurfaceRenderer>()?.Dispose();
        RenderWorld.TryGet<SceneFieldRenderer>()?.Dispose();
        foreach (var part in _parts)
            part.Dispose();
        RenderWorld.TryGet<MirrorRenderer>()?.Dispose();
        RenderWorld.TryGet<SceneFieldViewRenderer>()?.Dispose();
        Logger.Debug("Render graph nodes disposed.");

        // Pipeline cache must be disposed before the graphics device.
        RenderWorld.TryGet<PipelineCache>()?.Dispose();
        Logger.Debug("Pipeline cache disposed.");

        Context.Dispose();
        Logger.Info("Renderer disposed.");
    }

    /// <summary>Disposes all <see cref="IDisposable"/> systems in a list and clears it.</summary>
    private static void DisposeSystems<T>(List<T> systems)
    {
        foreach (var sys in systems)
            if (sys is IDisposable disposable)
                disposable.Dispose();

        systems.Clear();
    }
}

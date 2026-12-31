namespace Engine;

/// <summary>
/// Global illumination added to the renderer: its settings from the config the app starts with,
/// their extract into the render world each frame, and a part of the renderer that loads its
/// shaders, sets its renderers and adds its nodes, the split cascades' between the window's
/// occlusion and the render targets and the view against a reference after the field's view.
/// </summary>
/// <remarks>
/// Listed by <c>DefaultPlugins</c> after <see cref="RenderPlugin"/>, whose renderer it adds its part
/// to. A program built without it draws as with global illumination off, its settings never reaching
/// the render world and none of its shaders loaded.
/// </remarks>
internal sealed class GlobalIlluminationPlugin : IPlugin
{
    /// <inheritdoc />
    public IReadOnlyCollection<Type> Dependencies { get; } = [typeof(RenderPlugin)];

    /// <inheritdoc />
    public void Build(App app)
    {
        var cfg = app.World.Resource<Config>();
        if (cfg.GlobalIllumination != GlobalIllumination.Off)
            app.World.InsertResource(new GlobalIlluminationSettings { Quality = cfg.GlobalIllumination });
        var renderer = app.World.Resource<Renderer>();
        var extract = new SettingsExtract();
        renderer.AddExtractSystem(extract);
        renderer.AddPart(new Part(app.World));
    }

    // The settings copied into the render world each frame, or taken out where the program has
    // none, and the seconds the frame took, over which the lights and the field's emitters
    // are kept.
    private sealed class SettingsExtract : IExtractSystem
    {
        public void Run(World world, RenderWorld renderWorld)
        {
            if (world.TryGetResource<GlobalIlluminationSettings>(out var settings))
                renderWorld.Set(settings);
            else renderWorld.Remove<GlobalIlluminationSettings>();
            var seconds = world.TryGetResource<Time>(out var time) ? (float)time.DeltaSeconds : 0;
            if (renderWorld.TryGet<GlobalIlluminationRenderer>() is { } renderer) renderer.FrameSeconds = seconds;
            if (renderWorld.TryGet<SceneFieldRenderer>() is not { } field) return;
            field.FrameSeconds = seconds;
            field.HoldLights ??= new HeldLights(field.Carried).Hold;
        }
    }

    private sealed class Part(World world) : IRendererPart
    {
        private LiveKernels? _kernels;
        private GlobalIlluminationRenderer? _illumination;
        private BounceViewRenderer? _view;

        public void Initialize(Renderer renderer, GraphicsDevice? device, AssetServer server)
        {
            // The glow lights' faces, the module's split cascades over the window in their kernels,
            // and their kernels whose rays meet the meshes through the device's rays.
            if (device is not null)
                GlobalIlluminationStages.Of(device).InitializeGlobalIllumination(server.LoadSync<ShaderProgram>("shaders/glow_faces.slang").Compute,
                    [.. Renderer.SplitKernels.Select(kernel => kernel.Length == 0
                        ? server.LoadSync<ShaderProgram>("shaders/gi_split.slang").Compute
                        : Renderer.Build("gi_split.slang", kernel, "The frames take the light from all around alone")?.Compute)],
                    device.CanQueryRays
                        ? [.. Renderer.SplitKernels.Select(kernel =>
                            Renderer.Build("gi_split.slang", ["RAY_QUERY", .. kernel], "The split cascades' rays are traced through the field alone")?.Compute)]
                        : null,
                    () => [.. Renderer.SweepKernels.Select(kernel => kernel.Length == 0
                        ? server.LoadSync<ShaderProgram>("shaders/gi_sweep.slang").Compute
                        : Renderer.Build("gi_sweep.slang", kernel, "The light is not swept through the field")?.Compute)],
                    () => (server.LoadSync<ShaderProgram>("shaders/gi_voxel_fill.slang").Compute, [.. Renderer.VoxelLightKernels.Select(kernel => kernel.Length == 0
                        ? server.LoadSync<ShaderProgram>("shaders/gi_voxel_light.slang").Compute
                        : Renderer.Build("gi_voxel_light.slang", kernel, "The light is not taken from the voxels")?.Compute)]),
                    () => [.. Renderer.VoxelLightKernels.Select(kernel =>
                        Renderer.Build("gi_voxel_light.slang", ["MOVING_COPIES", .. kernel], "The light in the voxels passes through what moves")?.Compute)]);
            if (device is not null)
                world.InsertResource(_kernels = new LiveKernels(world.TryGetResource<Config>(out var config) && RunMode.IsLive(config),
                    LiveKernels.Folders(RunMode.Kernels(), AppContext.BaseDirectory), GlobalIlluminationStages.Of(device).Lay));
            _illumination = new GlobalIlluminationRenderer();
            renderer.RenderWorld.Set(_illumination);
            renderer.RenderWorld.Set<IIlluminationPasses>(_illumination);
            _view = new BounceViewRenderer(server.LoadSync<ShaderProgram>("shaders/gi_view.slang"));
            renderer.RenderWorld.Set(_view);
        }

        public void AddNodes(RenderGraph graph)
        {
            // Traced through the field before every pass that lights a view, the render targets'
            // gathers with each target after it.
            graph.AddNode("global_illumination", new GlobalIlluminationNode());
            graph.AddNodeEdge("ambient_occlusion", "global_illumination");
            graph.AddNodeEdge("global_illumination", "targets");
            // And what global illumination holds over the window, where a command or its window asks.
            graph.AddNode("bounce_view", new BounceViewNode());
            graph.AddNodeEdge("scene_field_view", "bounce_view");
            graph.AddNodeEdge("bounce_view", "present");
        }

        public void Dispose()
        {
            _kernels?.Dispose();
            _illumination?.Dispose();
            _view?.Dispose();
        }
    }
}

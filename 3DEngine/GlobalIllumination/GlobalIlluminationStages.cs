using System.Runtime.InteropServices;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

/// <summary>
/// Global illumination's compute stages on the device, the glow lights' faces, the split cascades
/// and the light swept through the field, and the passes that run them, with the reads a test or a
/// command takes of an image they leave in the general layout
/// (GlobalIlluminationStages.Readback.cs), a part the device keeps
/// (<see cref="GraphicsDevice.Part{T}"/>) and lets go with itself.
/// </summary>
internal sealed unsafe partial class GlobalIlluminationStages(GraphicsDevice device) : IDisposable
{
    /// <summary>The device's stages, made the first time they are asked for.</summary>
    internal static GlobalIlluminationStages Of(GraphicsDevice device) => device.Part(static device => new GlobalIlluminationStages(device));

    // The glow lights' faces, and the split's kernels of its build through the field and of its
    // build with the device's rays, each build's from its first stage on in the order of
    // Renderer.SplitKernels.
    private const int GlowFacesStage = 0, SplitStage = 1, RaySplitStage = SplitStage + SplitKernelCount;
    private readonly ComputeStage[] _giStages = new ComputeStage[StageCount];

    // The split's kernels by their place in Renderer.SplitKernels, the traces without the glow
    // lights after the whole ones, and the glow lights' shares let through last.
    private const int UnlitKernel = 0, SeenKernel = 1, SeedKernel = 2, LamplessSeenKernel = 3, LamplessSeedKernel = 4, GlowSharesKernel = 5, SplitKernelCount = 6;

    // The binding the split's build with the device's rays takes the ray scene at, as
    // meshrays.slang has it, the split's own bindings from it on moved past the scene's three.
    private const int RaySceneFirst = 18;

    // What glow_faces.slang is pushed: where the glow lights lie and their bytes, the cascades a
    // build of the frame changed, and the box it changed against the frame's origin.
    [StructLayout(LayoutKind.Sequential)]
    private struct GlowFacesPush
    {
        public uint At, Bytes, Unused0, Unused1;
        public uint Built, Unused2, Unused3, Unused4;
        public System.Numerics.Vector4 ChangedLow, ChangedHigh;
    }

    /// <summary>Whether the stages' shaders have been given, so light can bounce.</summary>
    public bool CanBounceLight => _giSpirv is not null;

    /// <summary>
    /// Whether the stages' pipelines are made together on workers, as they are, or one after
    /// another, as a test makes them to compare.
    /// </summary>
    internal static bool MadeTogether { get; set; } = true;

    // The stages' kernels as InitializeGlobalIllumination was given them, made into pipelines the
    // first time a frame asks for them, so an app whose light never bounces compiles none.
    private byte[][]? _giSpirv;
    private bool _stagesMade;

    // What glow_faces.slang binds, the field's distance and info, the glow lights and their faces.
    private static readonly VkDescriptorType[] GlowFacesTypes = [VkDescriptorType.CombinedImageSampler, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer];

    // The module's split cascades over the window (gi_split.slang), the depth, the field's
    // distance, info, albedo and glow, the lights, the rays' sums of the light and of the
    // rays below the cut, the view, the light from all around, the field's second sheets
    // and faces, the store's uints and its probes' own light below the cut, the light it
    // gathers, what each point's gather is read by, the store's finest merged light and the
    // surfaces' normals, the boxes the frame changed, the surfaces' shares of the sky, the
    // store's coarser merged light below the cut and the four parts from the cut after
    // them, then the corners of the probes each point's rays go to and the glow lights'
    // shares let through, and in the build with the device's rays the ray scene before the
    // boxes.
    private static readonly VkDescriptorType[] SplitHead = [VkDescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler, VkDescriptorType.UniformBuffer,
        VkDescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler, VkDescriptorType.UniformBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.UniformBuffer,
        VkDescriptorType.CombinedImageSampler, VkDescriptorType.SampledImage, VkDescriptorType.SampledImage, VkDescriptorType.StorageBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer,
        VkDescriptorType.SampledImage];
    // The store's coarser merged light below the cut, then the light's sums, the rays'
    // sums, the own light and the coarser merged light from the cut, the corners and the
    // glow lights' shares.
    private static readonly VkDescriptorType[] PastCut = [VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage];

    // What the split's build through the field binds, and its build with the device's rays, which
    // takes the ray scene before the boxes.
    private static readonly VkDescriptorType[] SplitTypes = [.. SplitHead, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageImage, .. PastCut];
    private static readonly VkDescriptorType[] RaySplitTypes = [.. SplitHead, VkDescriptorType.AccelerationStructureKHR, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageImage, .. PastCut];

    // Makes a stage's pipeline from its kernel, with the bindings and the push constants C# fills.
    private ComputeStage Make(int stage, byte[] kernel) => stage switch
    {
        GlowFacesStage => device.MakeComputeStage(kernel, GlowFacesTypes, (uint)sizeof(GlowFacesPush)),
        < RaySplitStage => Logged(kernel, Renderer.SplitKernels[stage - SplitStage], () => device.MakeComputeStage(kernel, SplitTypes, SplitPushBytes)),
        < SweepStage => device.MakeComputeStage(kernel, RaySplitTypes, SplitPushBytes),
        _ => device.MakeComputeStage(kernel, SweepTypes, (uint)sizeof(SweepPush)),
    };

    private ComputeStage[] GiStages
    {
        get
        {
            if (_stagesMade || _giSpirv is not { } spirv) return _giStages;
            // Made together on workers and kept once all are, the frame waiting for them, since made
            // one after another on the frame's thread the first frame waits for the sum of the
            // driver's compiles.
            var made = new List<(int Stage, Func<ComputeStage> Make)>();
            if (spirv[GlowFacesStage].Length > 0) made.Add((GlowFacesStage, () => Make(GlowFacesStage, spirv[GlowFacesStage])));
            // Neither build of the split is made on a device whose driver ends the process in it,
            // whose frames take no indirect light but the light from beyond the probes, and a build
            // is made where each of its kernels was given, each kernel's set and layout alike so a
            // frame's sets serve all.
            var splits = !device.AdapterInfo.FaultsSplitTrace;
            foreach (var first in (ReadOnlySpan<int>)[SplitStage, RaySplitStage])
                if (splits && Given(spirv, first) && (first == SplitStage || device.CanQueryRays))
                    foreach (var stage in Enumerable.Range(first, SplitKernelCount)) made.Add((stage, () => Make(stage, spirv[stage])));
            var stages = new ComputeStage[made.Count];
            if (MadeTogether) Parallel.For(0, made.Count, i => stages[i] = made[i].Make());
            else for (int i = 0; i < made.Count; i++) stages[i] = made[i].Make();
            for (int i = 0; i < made.Count; i++)
                _giStages[made[i].Stage] = stages[i];
            _stagesMade = true;
            return _giStages;
        }
    }

    // Whether each of the split's kernels of the build from first on was given.
    private static bool Given(byte[][] spirv, int first) => spirv.Skip(first).Take(SplitKernelCount).All(kernel => kernel.Length > 0);

    private static readonly ILogger Logger = Log.Category("Engine.GlobalIllumination");

    // Makes a kernel of the split's build through the field and logs the milliseconds its pipeline
    // took by its shader's name and the names it is built with, whether the driver made it or
    // failed it, so a compile the driver ends is read against the time it ran.
    private static ComputeStage Logged(byte[] spirv, string[] names, Func<ComputeStage> make)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var kernel = names.Length == 0 ? ShaderNames.Of(spirv) : $"{ShaderNames.Of(spirv)} with {string.Join(" and ", names)}";
        try
        {
            var stage = make();
            Logger.Info($"The split's build through the field, {kernel}, was made in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms.");
            return stage;
        }
        catch (Exception e)
        {
            Logger.Info($"The split's build through the field, {kernel}, failed after {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms, {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// Takes the stages' shaders once, <paramref name="glowFaces"/>, <c>glow_faces.slang</c>, which
    /// reads the glow lights' faces open or closed in the field, every face open without it,
    /// <paramref name="split"/>, the kernels of <c>gi_split.slang</c>, which run the module's split
    /// cascades over the window, each built with its names of <see cref="Renderer.SplitKernels"/>
    /// in their order, and <paramref name="raySplit"/>, the same kernels each built with
    /// <c>RAY_QUERY</c> too, whose rays meet the meshes through the device's rays. A build is made
    /// where each of its kernels is given, and the pipelines the first time a frame asks for them.
    /// <paramref name="sweep"/> loads the kernels of <c>gi_sweep.slang</c>, which sweep the light
    /// through the field, each built with its names of <see cref="Renderer.SweepKernels"/>, and is
    /// asked the first time a frame sweeps the light. <paramref name="voxels"/> loads
    /// <c>gi_voxel_fill.slang</c>, which fills the voxel store, and <c>gi_voxel_light.slang</c>,
    /// which works out the light in it, its kernels each built with its names of <see
    /// cref="Renderer.VoxelLightKernels"/>, and is asked the first time a frame takes its light
    /// from the voxels. <paramref name="moving"/> loads the light's kernels each built with
    /// <c>MOVING_COPIES</c> too, which read what moves, and is asked on another thread the first
    /// time a mesh moves.
    /// </summary>
    public void InitializeGlobalIllumination(byte[]? glowFaces = null, IReadOnlyList<byte[]?>? split = null, IReadOnlyList<byte[]?>? raySplit = null,
        Func<IReadOnlyList<byte[]?>>? sweep = null, Func<(byte[]? Fill, IReadOnlyList<byte[]?> Light)>? voxels = null, Func<IReadOnlyList<byte[]?>>? moving = null)
    {
        if (!device.IsInitialized || CanBounceLight) return;
        _giSpirv = [glowFaces ?? [], .. Kernels(split), .. Kernels(raySplit)];
        (_sweepKernels, _voxelKernels, _copiesKernels) = (sweep, voxels, moving);
    }

    // A build's kernels as given, one not given left empty.
    private static IEnumerable<byte[]> Kernels(IReadOnlyList<byte[]?>? given) =>
        Enumerable.Range(0, SplitKernelCount).Select(kernel => given is not null && kernel < given.Count ? given[kernel] ?? [] : []);

    // One frame's recording of a stage's work, the descriptor pool its sets come from, as many of
    // each stage as it is made for, freed once no frame in flight reads them.
    private sealed class ProbeRun : IDisposable
    {
        private readonly GlobalIlluminationStages _stages;
        private readonly GraphicsDevice _device;
        private readonly VkDescriptorPool _pool;

        public ProbeRun(GlobalIlluminationStages stages, GraphicsDevice device, ICommandBuffer commandBuffer, (int Stage, int Sets)[] sets)
        {
            if (commandBuffer is not VulkanCommandBuffer vkCmd) throw new ArgumentException("Command buffer was not created by this device.", nameof(commandBuffer));
            (_stages, _device) = (stages, device);
            Commands = vkCmd.Handle;
            _pool = device.MakeDescriptorPool(sets.Select(s => (stages.GiStages[s.Stage].Descriptors, s.Sets)));
        }

        public VkCommandBuffer Commands { get; }

        public VkDescriptorSet Set(int stage)
        {
            var layout = _stages.GiStages[stage].SetLayout;
            var allocInfo = new VkDescriptorSetAllocateInfo { descriptorPool = _pool, descriptorSetCount = 1, pSetLayouts = &layout };
            VkDescriptorSet set;
            _device.Api.vkAllocateDescriptorSets(&allocInfo, &set).CheckResult();
            return set;
        }

        public void Image(VkDescriptorSet set, uint binding, VkDescriptorType type, VkImageView view, ISampler? sampler, VkImageLayout layout)
        {
            var image = new VkDescriptorImageInfo { imageView = view, sampler = sampler is VulkanSampler s ? s.Sampler : default, imageLayout = layout };
            var write = new VkWriteDescriptorSet { dstSet = set, dstBinding = binding, descriptorCount = 1, descriptorType = type, pImageInfo = &image };
            _device.Api.vkUpdateDescriptorSets(1, &write, 0, null);
        }

        public void Buffer(VkDescriptorSet set, uint binding, VkDescriptorType type, IBuffer buffer)
        {
            var vk = (VulkanBuffer)buffer;
            var info = new VkDescriptorBufferInfo { buffer = vk.Buffer, offset = 0, range = vk.Description.Size };
            var write = new VkWriteDescriptorSet { dstSet = set, dstBinding = binding, descriptorCount = 1, descriptorType = type, pBufferInfo = &info };
            _device.Api.vkUpdateDescriptorSets(1, &write, 0, null);
        }

        public void Dispatch(int stage, VkDescriptorSet set, ReadOnlySpan<byte> push, uint groups)
        {
            var (pipeline, layout, _) = _stages.GiStages[stage];
            _device.Api.vkCmdBindPipeline(Commands, VkPipelineBindPoint.Compute, pipeline);
            _device.Api.vkCmdBindDescriptorSets(Commands, VkPipelineBindPoint.Compute, layout, 0, 1, &set, 0, null);
            fixed (byte* p = push)
                _device.Api.vkCmdPushConstants(Commands, layout, VkShaderStageFlags.Compute, 0, (uint)push.Length, p);
            _device.Api.vkCmdDispatch(Commands, Math.Max(1, groups), 1, 1);
        }

        public void Dispose() => _device.DestroyDescriptorPool(_pool);
    }

    /// <summary>Whether global illumination's passes are timed apart in the profile, as <c>gi.passes on</c> sets it.</summary>
    internal bool GlobalIlluminationPassesTimed { get; set; }

    // Marks the end of one of global illumination's passes for the profile, where they are timed
    // apart, the profile naming the time since the mark before by this one's label.
    internal void MarkGlobalIllumination(ICommandBuffer commandBuffer, string label)
    {
        if (GlobalIlluminationPassesTimed && device.TimestampsSupported)
            device.Timestamp(commandBuffer, label);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ForgetForm();
        ForgetCopies();
        Destroy(_giStages.Where(stage => stage.Pipeline.Handle != 0));
        Array.Clear(_giStages);
        (_giSpirv, _stagesMade, _sweepKernels, _voxelKernels) = (null, false, null, null);
    }
}

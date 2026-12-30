using System.Numerics;
using System.Runtime.InteropServices;
using RadianceCascades;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

internal sealed unsafe partial class GlobalIlluminationStages
{
    // What gi_split.slang is pushed, the pass and its cascade, the store's shape, whether its
    // probes rest once their light has settled, the window's eye in the store's places and the
    // frame's origin against the eye, where the own light's and the coarser cascades' merged
    // light's parts from the cut start, the frame's whole count, and the pools' layout
    // (GpuSplitStore.Pools), the side of the finest pool's square and the first entries of the
    // pools of cascades 1 to 8.
    [StructLayout(LayoutKind.Sequential)]
    private struct SplitPush
    {
        public uint Pass, Cascade, OwnLights, FinestLights;
        public uint Slots, Cascades, Rest, Side;
        public float Spacing;
        public Vector3 Eye;
        public Vector3 Origin;
        public float Unused7;
        public uint OwnCut, CoarseCut, Frame, Unused11;
        public uint First1, First2, First3, First4;
        public uint First5, First6, First7, First8;
    }

    private const uint SplitPushBytes = 112;

    // The push's fields that hold for the store whatever the pass, the same for the window's frame
    // and for a view's.
    private static SplitPush StorePush(GpuSplitStore store, long frame, Vector3 eye, Vector3 origin)
    {
        var shape = store.Shape;
        var pools = store.Pools;
        return new SplitPush
        {
            OwnLights = (uint)shape.OwnLights, FinestLights = (uint)(shape.OwnLights + shape.FinestMergedLights),
            Slots = (uint)shape.Slots, Cascades = (uint)shape.Cascades, Side = pools[0], Spacing = shape.Spacing, Eye = eye, Origin = origin,
            OwnCut = (uint)GpuSplitStore.OwnCut(shape), CoarseCut = (uint)GpuSplitStore.CoarseCut(shape), Frame = (uint)frame,
            First1 = pools[1], First2 = pools[2], First3 = pools[3], First4 = pools[4],
            First5 = pools[5], First6 = pools[6], First7 = pools[7], First8 = pools[8],
        };
    }

    // The threads a row of a split pass's dispatch, 1024 groups of 64, as gi_split.slang numbers
    // an index.
    private const uint SplitRow = 65536;

    /// <summary>
    /// A view drawn beside the window through a camera of its own whose points ask for the split
    /// store's probes and trace their rays in the window's frame, its depth and the normals beside
    /// it, its camera's bytes (<see cref="GlobalIlluminationRenderer"/>'s view buffer) and its
    /// gathered light, whose view buffer the bytes are written into.
    /// </summary>
    internal readonly record struct SplitView(GpuSurfaceGather Surface, IImageView Depth, ISampler DepthSampler, IImageView Normals, byte[] View);

    /// <summary>
    /// Whether the split cascades' build through the field was given and its kernels' pipelines
    /// made.
    /// </summary>
    internal bool SplitsCascades => Made(SplitStage);

    /// <summary>
    /// Whether the split cascades' build whose rays meet the meshes through the device's rays was
    /// given and its kernels' pipelines made.
    /// </summary>
    internal bool SplitTracesRays => Made(RaySplitStage);

    // Whether each of the split's kernels of the build from first on was made.
    private bool Made(int first) => GiStages.Skip(first).Take(SplitKernelCount).All(stage => stage.Pipeline.Handle != 0);

    /// <summary>
    /// Records a frame of the RadianceCascades module's split cascades over the window
    /// (<c>gi_split.slang</c>) after the frame's lights are written, in the order its passes run,
    /// the store's probes asked for by the points of <paramref name="depth"/> the eye sees and by
    /// those of each of <paramref name="others"/>, rays traced from each point, their light kept
    /// and merged from the coarsest cascade down, and gathered at each point into
    /// <paramref name="surface"/>, left ready for the model pass to read, and each point's gather
    /// read by its causes into the surface's <see cref="GpuSurfaceGather.Causes"/> where it holds
    /// them. A point is a texel of the depth and traces a ray a frame, more where its probe is
    /// new, a change let its light go or the view is small, and fewer where many points share the
    /// probe. Each point takes the normal <paramref name="normals"/> holds beside the depth where
    /// it holds one (<see cref="WindowDepth.Normals"/>). Each way whose rays may cross a box of
    /// <paramref name="changes"/>, the store's <see cref="GpuSplitStore.Changes"/> bytes, lets the
    /// light it kept go. The store holds its probes about <paramref name="eye"/>, the
    /// window's eye in its places, and every other place the passes take, the boxes of changes with
    /// them, stands against the eye, as the frame's origin stands at <paramref name="origin"/>, so
    /// a place near the eye rounds as one near the frame's origin. Where its origin stepped by
    /// <paramref name="steps"/> of <see cref="SplitStoreShape.OriginStep"/> along each axis since
    /// the frame before, every probe it keeps is moved to the new origin before the frame's passes
    /// (<c>moveSplitOrigin</c>). The rays meet the meshes through <paramref name="rays"/> where it
    /// is given and its build was made, and else the field. Their hits take the glow lights in
    /// closed form through the traces built with them where <paramref name="glowing"/> says, and
    /// else through those built without, and the share of their light let through to each point is
    /// found where it says (<see cref="GpuSurfaceGather.GlowShares"/>). Where <paramref
    /// name="rest"/> says, a way whose light has settled takes no ray until its rays may cross a
    /// box of <paramref name="changes"/>.
    /// </summary>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordSplitGather(ICommandBuffer commandBuffer, GpuGiLights lights, GpuSurfaceGather surface, GpuSplitStore store, GpuSceneField field,
        IImageView depth, ISampler depthSampler, IImageView normals, ReadOnlySpan<byte> view, IImageView environment, ISampler environmentSampler,
        GpuRayScene? rays, long frame, Vector3 origin, Vector3 eye, ReadOnlySpan<byte> changes, IReadOnlyList<SplitView>? others = null,
        bool glowing = true, (int X, int Y, int Z) steps = default, bool rest = false)
    {
        var meshes = rays is not null && SplitTracesRays;
        var first = meshes ? RaySplitStage : SplitStage;
        var stage = first + UnlitKernel;
        var viewed = others ?? [];
        var run = new ProbeRun(this, device, commandBuffer, [(stage, 1 + viewed.Count)]);
        var cmd = run.Commands;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers, VkAccessFlags2.UniformRead, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        WriteView(cmd, surface, view);
        foreach (var other in viewed) WriteView(cmd, other.Surface, other.View);
        fixed (byte* data = changes)
            device.Api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)store.Changes).Buffer, 0, (ulong)changes.Length, data);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.UniformRead);
        TurnGathered(cmd, surface, written: true);

        // The window's set, and each other view's over its own depth, normals and camera, the
        // window's gathered light standing in for its own, which the passes it runs in leave alone.
        var set = SplitSet(run, stage, meshes, lights, surface, store, field, depth, depthSampler, normals, environment, environmentSampler, rays, surface);
        var sets = new VkDescriptorSet[viewed.Count];
        for (int i = 0; i < viewed.Count; i++)
            sets[i] = SplitSet(run, stage, meshes, lights, viewed[i].Surface, store, field, viewed[i].Depth, viewed[i].DepthSampler, viewed[i].Normals,
                environment, environmentSampler, rays, surface);
        // The build's kernels' sets and pipelines are laid out alike, so the sets and pushes bound
        // stay valid as each kernel's pipeline is bound in turn.
        var layout = GiStages[stage].Layout;
        void Kernel(int kernel) => device.Api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[first + kernel].Pipeline);
        void Bind(VkDescriptorSet bound) => device.Api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, layout, 0, 1, &bound, 0, null);
        Kernel(UnlitKernel);
        Bind(set);

        // The passes a frame runs in the module's order, each over what it runs on
        // (gi_split.slang), the passes over the points run over the other views' after the
        // window's.
        var shape = store.Shape;
        var push = StorePush(store, frame, eye, origin) with { Rest = rest ? 1u : 0u };
        var points = PointsOf(surface);
        void Pass(uint pass, int cascade, long threads) => SplitPass(cmd, layout, ref push, pass, cascade, threads);
        void Viewed(uint pass)
        {
            for (int i = 0; i < viewed.Count; i++)
            {
                Bind(sets[i]);
                Pass(pass, 0, PointsOf(viewed[i].Surface));
            }
            if (viewed.Count > 0) Bind(set);
        }
        // The store's probes moved first where its origin stepped, the steps pushed in the origin's
        // place, by the seeds' kernel so the plain one's passes carry none of its code.
        if (steps != default)
        {
            var moving = push with { Origin = new Vector3(steps.X, steps.Y, steps.Z) };
            Kernel(glowing ? SeedKernel : LamplessSeedKernel);
            SplitPass(cmd, layout, ref moving, 13, 0, shape.Entries);
            Kernel(UnlitKernel);
        }
        // Each pass timed apart where gi.passes asks, the cascades' asks and merges each as one,
        // the probes' move timed with the table's clear.
        Pass(0, 0, shape.TableSlots);
        MarkGlobalIllumination(commandBuffer, "gi_split_clear");
        Pass(1, 0, shape.Entries);
        MarkGlobalIllumination(commandBuffer, "gi_split_keep");
        Pass(2, 0, points);
        Viewed(2);
        // The probes asked for take their entries once every view's points have asked, since the
        // pool gives them to those nearest the eye by the count of them all.
        Pass(15, 0, points);
        Viewed(15);
        MarkGlobalIllumination(commandBuffer, "gi_split_ask");
        for (int c = 0; c + 1 < shape.Cascades; c++)
            Pass(3, c, shape.PoolProbes(c));
        MarkGlobalIllumination(commandBuffer, "gi_split_ask_cascades");
        Kernel(glowing ? SeenKernel : LamplessSeenKernel);
        Pass(4, 0, points);
        Viewed(4);
        MarkGlobalIllumination(commandBuffer, "gi_split_trace");
        Kernel(glowing ? SeedKernel : LamplessSeedKernel);
        Pass(10, 0, shape.TableSlots);
        Pass(11, 0, shape.TableSlots);
        MarkGlobalIllumination(commandBuffer, "gi_split_seed_asks");
        Pass(9, 0, shape.CascadeLights(0));
        MarkGlobalIllumination(commandBuffer, "gi_split_seeds");
        Kernel(UnlitKernel);
        Pass(5, 0, shape.OwnLights);
        MarkGlobalIllumination(commandBuffer, "gi_split_light");
        for (int c = shape.Cascades - 1; c >= 0; c--)
            Pass(6, c, shape.CascadeLights(c));
        MarkGlobalIllumination(commandBuffer, "gi_split_merge");
        Pass(12, 0, shape.FacingThreads);
        MarkGlobalIllumination(commandBuffer, "gi_split_facings");
        Pass(7, 0, points);
        MarkGlobalIllumination(commandBuffer, "gi_split_gather");
        if (surface.Causes is not null)
        {
            Pass(8, 0, points);
            MarkGlobalIllumination(commandBuffer, "gi_split_cause");
        }
        if (glowing)
        {
            Kernel(GlowSharesKernel);
            Pass(14, 0, points);
            MarkGlobalIllumination(commandBuffer, "gi_split_glow");
        }

        TurnGathered(cmd, surface, written: false);
        return run;
    }

    /// <summary>
    /// Records the split cascades' gather alone at each point of <paramref name="surface"/>, a
    /// view drawn through a camera of its own after the window's frame of them
    /// (<see cref="RecordSplitGather"/>), from the points of <paramref name="depth"/> through the
    /// camera of <paramref name="view"/>, reading the store's light as that frame left it, the
    /// store's probes about <paramref name="eye"/>, the window's eye in its places, every other
    /// place taken against the eye as the frame's origin stands at <paramref name="origin"/>, with
    /// the glow lights' shares let through where <paramref name="glowing"/> says, and its gathered
    /// light left ready for the model pass to read. The view's points ask for probes and trace
    /// their rays in the window's frame after (<see cref="SplitView"/>).
    /// </summary>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordSplitView(ICommandBuffer commandBuffer, GpuGiLights lights, GpuSurfaceGather surface, GpuSplitStore store, GpuSceneField field,
        IImageView depth, ISampler depthSampler, IImageView normals, ReadOnlySpan<byte> view, IImageView environment, ISampler environmentSampler,
        GpuRayScene? rays, long frame, Vector3 origin, Vector3 eye, bool glowing = true)
    {
        var meshes = rays is not null && SplitTracesRays;
        var first = meshes ? RaySplitStage : SplitStage;
        var stage = first + UnlitKernel;
        var run = new ProbeRun(this, device, commandBuffer, [(stage, 1)]);
        var cmd = run.Commands;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers, VkAccessFlags2.UniformRead, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        WriteView(cmd, surface, view);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.UniformRead);
        TurnGathered(cmd, surface, written: true);
        var set = SplitSet(run, stage, meshes, lights, surface, store, field, depth, depthSampler, normals, environment, environmentSampler, rays, surface);
        var (pipeline, layout, _) = GiStages[stage];
        device.Api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, pipeline);
        device.Api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, layout, 0, 1, &set, 0, null);
        var push = StorePush(store, frame, eye, origin);
        SplitPass(cmd, layout, ref push, 7, 0, PointsOf(surface));
        if (glowing)
        {
            device.Api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[first + GlowSharesKernel].Pipeline);
            SplitPass(cmd, layout, ref push, 14, 0, PointsOf(surface));
        }
        MarkGlobalIllumination(commandBuffer, "gi_split_view");
        TurnGathered(cmd, surface, written: false);
        return run;
    }

    // A view's points, a texel of its depth each, which trace the rays they ask probes for.
    private static long PointsOf(GpuSurfaceGather surface) => (long)surface.Width * surface.Height;

    // Turns the images the split's gather writes, its light, the sky's shares and the glow lights',
    // from what the model pass reads into what the passes write, or back.
    private void TurnGathered(VkCommandBuffer cmd, GpuSurfaceGather surface, bool written)
    {
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        VkImageMemoryBarrier2 Turned(IImage image) => written
            ? ImageBarrier(((VulkanImage)image).Image, ColorLevels(0, 1), VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                readers, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite | VkAccessFlags2.ShaderRead)
            : ImageBarrier(((VulkanImage)image).Image, ColorLevels(0, 1), VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite, readers, VkAccessFlags2.ShaderRead);
        device.PipelineBarrier(cmd, [Turned(surface.Light), Turned(surface.Skies), Turned(surface.GlowShares!)]);
    }

    // Writes a view's camera's bytes into its surface's view buffer.
    private void WriteView(VkCommandBuffer cmd, GpuSurfaceGather surface, ReadOnlySpan<byte> view)
    {
        var bytes = view[..(Math.Min(view.Length, GpuSurfaceGather.ViewBytes) & ~3)];
        fixed (byte* data = bytes)
            device.Api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)surface.View).Buffer, 0, (ulong)bytes.Length, data);
    }

    // Dispatches a split pass over threads, a thread an index, and waits for its writes.
    private void SplitPass(VkCommandBuffer cmd, VkPipelineLayout layout, ref SplitPush push, uint pass, int cascade, long threads)
    {
        push.Pass = pass;
        push.Cascade = (uint)cascade;
        var groups = (uint)((threads + 63) / 64);
        var row = SplitRow / 64;
        var p = push;
        device.Api.vkCmdPushConstants(cmd, layout, VkShaderStageFlags.Compute, 0, SplitPushBytes, &p);
        device.Api.vkCmdDispatch(cmd, Math.Min(groups, row), (groups + row - 1) / row, 1);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader,
            VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
    }

    // A split pass's set over a view's depth, normals and camera (surface's view buffer), the
    // store, the field and the lights, writing the gathered light, the causes and the shares of
    // the sky and of the glow lights into gathered's. Without a store, as the glow lights' shares
    // are found beside the light in the voxels, that light's buffers stand in for it, which the
    // pass does not read.
    private VkDescriptorSet SplitSet(ProbeRun run, int stage, bool meshes, GpuGiLights lights, GpuSurfaceGather surface, GpuSplitStore? store,
        GpuSceneField field, IImageView depth, ISampler depthSampler, IImageView normals, IImageView environment, ISampler environmentSampler,
        GpuRayScene? rays, GpuSurfaceGather gathered, GpuVoxelLight? instead = null)
    {
        var set = run.Set(stage);
        var unread = instead?.Held[0]!;
        if (meshes) device.WriteRayScene(set, RaySceneFirst, rays!);
        run.Image(set, 0, VkDescriptorType.CombinedImageSampler, ((VulkanImageView)depth).View, depthSampler, VkImageLayout.ShaderReadOnlyOptimal);
        run.Image(set, 1, VkDescriptorType.CombinedImageSampler, ((VulkanImageView)field.View).View, field.Sampler, VkImageLayout.ShaderReadOnlyOptimal);
        run.Buffer(set, 2, VkDescriptorType.UniformBuffer, field.Info);
        run.Image(set, 3, VkDescriptorType.CombinedImageSampler, ((VulkanImageView)field.AlbedoView).View, field.Sampler, VkImageLayout.ShaderReadOnlyOptimal);
        run.Image(set, 4, VkDescriptorType.CombinedImageSampler, ((VulkanImageView)field.GlowView).View, field.Sampler, VkImageLayout.ShaderReadOnlyOptimal);
        run.Buffer(set, 5, VkDescriptorType.UniformBuffer, lights.Lights);
        run.Buffer(set, 6, VkDescriptorType.StorageBuffer, store?.SumsLight ?? unread);
        run.Buffer(set, 7, VkDescriptorType.StorageBuffer, store?.SumsRays ?? unread);
        run.Buffer(set, 8, VkDescriptorType.UniformBuffer, surface.View);
        run.Image(set, 9, VkDescriptorType.CombinedImageSampler, ((VulkanImageView)environment).View, environmentSampler, VkImageLayout.ShaderReadOnlyOptimal);
        run.Image(set, 10, VkDescriptorType.SampledImage, ((VulkanImageView)field.SecondView).View, null, VkImageLayout.ShaderReadOnlyOptimal);
        run.Image(set, 11, VkDescriptorType.SampledImage, ((VulkanImageView)field.FacesView).View, null, VkImageLayout.ShaderReadOnlyOptimal);
        run.Buffer(set, 12, VkDescriptorType.StorageBuffer, store?.Uints ?? unread);
        run.Buffer(set, 13, VkDescriptorType.StorageBuffer, store?.Light ?? unread);
        run.Buffer(set, 16, VkDescriptorType.StorageBuffer, store?.Merged ?? unread);
        run.Image(set, 17, VkDescriptorType.SampledImage, ((VulkanImageView)normals).View, null, VkImageLayout.ShaderReadOnlyOptimal);
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 3 : RaySceneFirst), VkDescriptorType.UniformBuffer, store?.Changes ?? instead!.Numbers);
        run.Image(set, 14, VkDescriptorType.StorageImage, ((VulkanImageView)gathered.LightView).View, null, VkImageLayout.General);
        // The gathered light stands in for the causes where the surface holds none, the pass that
        // writes them not dispatched.
        run.Image(set, 15, VkDescriptorType.StorageImage, ((VulkanImageView)(gathered.CausesView ?? gathered.LightView)).View, null, VkImageLayout.General);
        run.Image(set, (uint)(meshes ? RaySceneFirst + 4 : RaySceneFirst + 1), VkDescriptorType.StorageImage, ((VulkanImageView)gathered.SkiesView).View, null,
            VkImageLayout.General);
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 5 : RaySceneFirst + 2), VkDescriptorType.StorageBuffer, store?.Coarse ?? unread);
        // The parts from the cut, past the coarser cascades' merged light below it.
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 6 : RaySceneFirst + 3), VkDescriptorType.StorageBuffer, store?.SumsLightPast ?? unread);
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 7 : RaySceneFirst + 4), VkDescriptorType.StorageBuffer, store?.SumsRaysPast ?? unread);
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 8 : RaySceneFirst + 5), VkDescriptorType.StorageBuffer, store?.LightPast ?? unread);
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 9 : RaySceneFirst + 6), VkDescriptorType.StorageBuffer, store?.CoarsePast ?? unread);
        // The view's own corners, since the ask and the trace run over each view's points in turn.
        run.Buffer(set, (uint)(meshes ? RaySceneFirst + 10 : RaySceneFirst + 7), VkDescriptorType.StorageBuffer, surface.Corners!);
        run.Image(set, (uint)(meshes ? RaySceneFirst + 11 : RaySceneFirst + 8), VkDescriptorType.StorageImage, ((VulkanImageView)gathered.GlowSharesView!).View, null,
            VkImageLayout.General);
        return set;
    }
}

using System.Runtime.InteropServices;
using RadianceCascades;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

// The voxel store's fill (gi_voxel_fill.slang) and the light in it (gi_voxel_light.slang).
internal sealed unsafe partial class GlobalIlluminationStages
{
    // The fill's stages after the sweep's, the module's passes in their order and the two that
    // step a level's box, and the light's after them, its passes where nothing moves, the same
    // where copies may stand, and the two that lay the copies into their grids.
    private const int VoxelFillStage = SweepStage + SweepKernelCount, StepRead = 19, StepWritten = 20, VoxelFillPasses = 21,
        VoxelLightStage = VoxelFillStage + VoxelFillPasses, VoxelLightPasses = 20, GridsEmptied = 40, CopiesStood = 41,
        StageCount = VoxelLightStage + CopiesStood + 1;

    // The buffers gi_voxel_fill.slang binds in their order by the module's names, the scene's
    // corners and copies given apart, and the cells bound again by rows of four uints.
    private static readonly string?[] VoxelFillBuffers = ["batch", "chunks", "entries", null, null, "regions", "counts", "touched", "cuts", "pairs", "pieces",
        "cells", "cells", "fulls", "list", "picked", "tops", "blocks", "bricks", "records", "held", "pages", "kept"];
    private const int VoxelCorners = 3, VoxelCopies = 4;

    private static readonly VkDescriptorType[] VoxelFillTypes = [.. VoxelFillBuffers.Select(_ => VkDescriptorType.StorageBuffer)];

    // The bindings of gi_voxel_light.slang in their order, the frame's numbers, the store's
    // regions, blocks, bricks and records, the light's five buffers, the lights, the light from
    // all around, a view's depth and normals, the light and the shares of the sky it takes, its
    // camera, and the copies of what moves, bound twice, to read and to lay into their grids.
    private static readonly VkDescriptorType[] VoxelLightTypes = [VkDescriptorType.UniformBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.UniformBuffer, VkDescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler, VkDescriptorType.SampledImage,
        VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer];

    // What the passes that step a box are pushed, the level's first entry and the first beside
    // its box, the axis and whether the step goes up, the regions across, and where the taken
    // pages of the bricks and of the records lie.
    [StructLayout(LayoutKind.Sequential)]
    private struct BoxStep
    {
        public uint Top, Beside, Axis, Up, Across, BrickPagesAt, RecordPagesAt, Unused;
    }

    // What loads the two kernels, asked the first time a frame lights the voxels, so a program
    // whose light is not taken from them loads and makes neither.
    private Func<(byte[]? Fill, byte[]? Light)>? _voxelKernels;

    /// <summary>
    /// Whether the voxel store can be filled and lit, its kernels loaded and made into pipelines
    /// the first time it is asked, and not where one of them was not given.
    /// </summary>
    internal bool LightsVoxels
    {
        get
        {
            if (_voxelKernels is { } load)
            {
                _voxelKernels = null;
                if (load() is ({ Length: > 0 } fill, { Length: > 0 } light)) MakeVoxels(fill, light);
            }
            return _giStages[VoxelFillStage].Pipeline.Handle != 0;
        }
    }

    // Makes a pipeline for each pass of the two kernels together on workers, the frame waiting
    // for them, a pass told by the constant the kernel is made with.
    private void MakeVoxels(byte[] fill, byte[] light)
    {
        var made = new ComputeStage[StageCount - VoxelFillStage];
        Parallel.For(0, made.Length, i => made[i] = i < VoxelFillPasses
            ? device.MakeComputeStage(fill, VoxelFillTypes, (uint)sizeof(BoxStep), pass: (uint)i)
            : device.MakeComputeStage(light, VoxelLightTypes, 0, pass: (uint)(i - VoxelFillPasses)));
        made.CopyTo(_giStages, VoxelFillStage);
    }

    /// <summary>
    /// Records what a frame does to <paramref name="store"/>, what it lets go, the regions it
    /// fills from <paramref name="meshes"/>, the steps of its levels' boxes, and the count of
    /// their empty regions. The regions are copied to be read once the frame is done.
    /// </summary>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordVoxelFill(ICommandBuffer commandBuffer, GpuVoxelStore store, GpuVoxelMeshes meshes, VoxelBoxes boxes, VoxelWork work, long frame)
    {
        var run = new ProbeRun(this, device, commandBuffer, [(VoxelFillStage, 1)]);
        var cmd = run.Commands;
        var api = device.Api;
        var set = run.Set(VoxelFillStage);
        for (int b = 0; b < VoxelFillBuffers.Length; b++)
            run.Buffer(set, (uint)b, VkDescriptorType.StorageBuffer, b == VoxelCorners ? meshes.Corners : b == VoxelCopies ? meshes.Copies : store[VoxelFillBuffers[b]!]);
        api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, GiStages[VoxelFillStage].Layout, 0, 1, &set, 0, null);
        AfterVoxels(cmd);
        if (store.Anew || work.Clears)
        {
            foreach (var buffer in store.Anew ? store.Store : store.Index)
                api.vkCmdFillBuffer(cmd, ((VulkanBuffer)buffer).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
            store.Anew = false;
            AfterVoxels(cmd);
        }
        if (work.Batch.RegionCount > 0)
        {
            var from = ((VulkanBuffer)store.UploadsOf(frame)).Buffer;
            foreach (var (to, at, bytes) in store.Upload(device, work.Batch, frame))
            {
                var part = new VkBufferCopy { srcOffset = at, size = bytes };
                api.vkCmdCopyBuffer(cmd, from, ((VulkanBuffer)to).Buffer, 1, &part);
            }
            api.vkCmdFillBuffer(cmd, ((VulkanBuffer)store["touched"]).Buffer, 0, (ulong)work.Batch.RegionCount * 4 * VoxelBatch.TouchedUints, 0);
            AfterVoxels(cmd);
            RecordVoxelSteps(cmd, commandBuffer, store, work.Batch);
            var rows = new VkBufferCopy { size = (ulong)work.Batch.RegionCount * 4 * VoxelBatch.RegionUints };
            api.vkCmdCopyBuffer(cmd, ((VulkanBuffer)store["regions"]).Buffer, ((VulkanBuffer)store.RefusalsOf(frame)).Buffer, 1, &rows);
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.Host, VkAccessFlags2.HostRead);
            store.Ask(frame, work);
        }
        var shape = store.Shape;
        var across = (uint)(shape.Side / VoxelStoreShape.RegionCells);
        foreach (var stride in work.Strides)
        {
            var push = new BoxStep
            {
                Top = (uint)(stride.Level * shape.LevelRegions), Beside = (uint)boxes.Beside(stride.Level), Axis = (uint)stride.Axis, Up = stride.Up ? 1u : 0u,
                Across = across, BrickPagesAt = (uint)shape.Blocks / 32, RecordPagesAt = (uint)(shape.Blocks + shape.BrickPages) / 32,
            };
            foreach (var pass in (ReadOnlySpan<int>)[StepRead, StepWritten])
            {
                var (pipeline, layout, _) = GiStages[VoxelFillStage + pass];
                api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, pipeline);
                api.vkCmdPushConstants(cmd, layout, VkShaderStageFlags.Compute, 0, (uint)sizeof(BoxStep), &push);
                api.vkCmdDispatch(cmd, ((uint)shape.LevelRegions + across * across + 63) / 64, 1, 1);
                AfterVoxels(cmd);
            }
        }
        if (work.Strides.Count > 0) MarkGlobalIllumination(commandBuffer, "gi_voxels_step");
        if (work.After.LevelCount > 0)
        {
            var levels = work.After.Uints();
            fixed (uint* data = levels)
                api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)store["batch"]).Buffer, 0, (ulong)levels.Length * 4, data);
            AfterVoxels(cmd);
            RecordVoxelSteps(cmd, commandBuffer, store, work.After);
        }
        return run;
    }

    // Records a batch's passes, those over what the passes before them counted taking their
    // groups from the counts.
    private void RecordVoxelSteps(VkCommandBuffer cmd, ICommandBuffer commandBuffer, GpuVoxelStore store, VoxelBatch batch)
    {
        foreach (var step in batch.Steps())
        {
            device.Api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[VoxelFillStage + (int)step.Pass].Pipeline);
            if (step.CountsAt < 0) device.Api.vkCmdDispatch(cmd, (uint)step.Groups, 1, 1);
            else device.Api.vkCmdDispatchIndirect(cmd, ((VulkanBuffer)store["counts"]).Buffer, (ulong)step.CountsAt);
            AfterVoxels(cmd);
            MarkGlobalIllumination(commandBuffer, VoxelMarks[(int)step.Pass]);
        }
    }

    private static readonly string[] VoxelMarks = [.. Enum.GetNames<VoxelPass>().Select(name => $"gi_voxels_{name.ToLowerInvariant()}")];
    private static readonly string[] VoxelLightMarks = [.. Enum.GetNames<VoxelLightPass>().Select(name => $"gi_voxel_light_{name.ToLowerInvariant()}")];

    // Makes what the passes and copies before wrote ready for those after.
    private void AfterVoxels(VkCommandBuffer cmd) =>
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader | VkPipelineStageFlags2.Transfer, VkAccessFlags2.ShaderWrite | VkAccessFlags2.TransferWrite,
            VkPipelineStageFlags2.ComputeShader | VkPipelineStageFlags2.Transfer | VkPipelineStageFlags2.DrawIndirect,
            VkAccessFlags2.UniformRead | VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite | VkAccessFlags2.TransferRead | VkAccessFlags2.TransferWrite
            | VkAccessFlags2.IndirectCommandRead);

    /// <summary>What the passes over a view read of the frame beside the view.</summary>
    internal readonly record struct VoxelLit(GpuGiLights Lights, GpuSceneField Field, IImageView Environment, ISampler EnvironmentSampler, GpuRayScene? Rays);

    /// <summary>
    /// Records a frame of the light in <paramref name="store"/> as <paramref name="numbers"/> and
    /// <paramref name="steps"/> have it (<see cref="VoxelLightFrames"/>), the last of them writing
    /// the light each point of <paramref name="view"/> takes, its share of the sky and its
    /// normal. Where <paramref name="glowing"/> says, the shares of the glow lights' light let
    /// through to each point follow, as the split cascades' frame finds them. The copies of
    /// <paramref name="movers"/> are laid into their grids before the light. What the passes write
    /// is left ready for the model pass to read.
    /// </summary>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordVoxelLight(ICommandBuffer commandBuffer, GpuVoxelStore store, GpuVoxelLight light, in VoxelLit lit, SplitView view,
        ReadOnlySpan<float> numbers, IReadOnlyList<VoxelLightStep> steps, bool glowing, VoxelMovers? movers = null)
    {
        var meshes = lit.Rays is not null && SplitTracesRays;
        var shares = (meshes ? RaySplitStage : SplitStage) + GlowSharesKernel;
        var run = new ProbeRun(this, device, commandBuffer, glowing ? [(VoxelLightStage, 1), (shares, 1)] : [(VoxelLightStage, 1)]);
        var cmd = run.Commands;
        var api = device.Api;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers, VkAccessFlags2.UniformRead, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        WriteView(cmd, view.Surface, view.View);
        fixed (float* data = numbers)
            api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)light.Numbers).Buffer, 0, (ulong)numbers.Length * 4, data);
        if (movers is not null) WriteCopies(cmd, light.Copies, movers);
        AfterVoxels(cmd);
        if (light.Anew)
        {
            foreach (var buffer in light.Held) api.vkCmdFillBuffer(cmd, ((VulkanBuffer)buffer).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
            light.Anew = false;
            AfterVoxels(cmd);
        }
        TurnGathered(cmd, view.Surface, written: true);
        var set = VoxelLightSet(run, store, light, lit, view);
        api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, GiStages[VoxelLightStage].Layout, 0, 1, &set, 0, null);
        if (movers is { Copies: { EmptyGroups: > 0 } copies })
        {
            foreach (var (pass, groups) in (ReadOnlySpan<(int, int)>)[(GridsEmptied, copies.EmptyGroups), (CopiesStood, copies.StandGroups)])
            {
                api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[VoxelLightStage + pass].Pipeline);
                api.vkCmdDispatch(cmd, (uint)groups, 1, 1);
                AfterVoxels(cmd);
            }
            MarkGlobalIllumination(commandBuffer, "gi_voxel_light_copies");
        }
        var first = VoxelLightStage + (movers is { Read: true } ? VoxelLightPasses : 0);
        foreach (var step in steps)
        {
            api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[first + (int)step.Pass].Pipeline);
            api.vkCmdDispatch(cmd, (uint)step.GroupsX, (uint)step.GroupsY, 1);
            AfterVoxels(cmd);
            MarkGlobalIllumination(commandBuffer, VoxelLightMarks[(int)step.Pass]);
        }
        if (glowing)
        {
            var glow = SplitSet(run, shares, meshes, lit.Lights, view.Surface, null, lit.Field, view.Depth, view.DepthSampler, view.Normals, lit.Environment,
                lit.EnvironmentSampler, lit.Rays, view.Surface, light);
            var (pipeline, layout, _) = GiStages[shares];
            api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, pipeline);
            api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, layout, 0, 1, &glow, 0, null);
            var push = new SplitPush();
            SplitPass(cmd, layout, ref push, 14, 0, PointsOf(view.Surface));
            MarkGlobalIllumination(commandBuffer, "gi_split_glow");
        }
        TurnGathered(cmd, view.Surface, written: false);
        return run;
    }

    // Writes the frame's copies and the things' rows where one came, in parts of what one command
    // writes at most.
    private void WriteCopies(VkCommandBuffer cmd, IBuffer to, VoxelMovers movers)
    {
        const int most = 16_384;
        void Write(ReadOnlySpan<uint> uints, int at)
        {
            for (int from = 0; from < uints.Length; from += most)
            {
                var part = uints.Slice(from, Math.Min(most, uints.Length - from));
                fixed (uint* data = part)
                    device.Api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)to).Buffer, (ulong)(at + from) * 4, (ulong)part.Length * 4, data);
            }
        }
        Write(movers.Copies.Frame, 0);
        if (movers.ThingsAnew) Write(movers.Copies.Things, VoxelMovers.Shape.ThingsAt);
        movers.ThingsAnew = false;
    }

    private static VkDescriptorSet VoxelLightSet(ProbeRun run, GpuVoxelStore store, GpuVoxelLight light, in VoxelLit lit, SplitView view)
    {
        var set = run.Set(VoxelLightStage);
        void Buffer(uint binding, IBuffer buffer) => run.Buffer(set, binding, VoxelLightTypes[binding], buffer);
        void Image(uint binding, IImageView image, ISampler? sampler, VkImageLayout layout) =>
            run.Image(set, binding, VoxelLightTypes[binding], ((VulkanImageView)image).View, sampler, layout);
        Buffer(0, light.Numbers);
        Buffer(1, store["tops"]);
        Buffer(2, store["blocks"]);
        Buffer(3, store["bricks"]);
        Buffer(4, store["records"]);
        for (int b = 0; b < light.Held.Count; b++) Buffer((uint)(5 + b), light.Held[b]);
        Buffer(10, lit.Lights.Lights);
        Image(11, lit.Environment, lit.EnvironmentSampler, VkImageLayout.ShaderReadOnlyOptimal);
        Image(12, view.Depth, view.DepthSampler, VkImageLayout.ShaderReadOnlyOptimal);
        Image(13, view.Normals, null, VkImageLayout.ShaderReadOnlyOptimal);
        Image(14, view.Surface.LightView, null, VkImageLayout.General);
        Image(15, view.Surface.SkiesView, null, VkImageLayout.General);
        Buffer(16, view.Surface.View);
        Buffer(17, light.Copies);
        Buffer(18, light.Copies);
        return set;
    }
}

using System.Runtime.InteropServices;
using RadianceCascades;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

// The voxel store's fill (gi_voxel_fill.slang) and the light in it (gi_voxel_light.slang).
internal sealed unsafe partial class GlobalIlluminationStages
{
    // The fill's stages after the sweep's, the module's passes in their order and the two that
    // step a level's box, and the light's after them, its passes where nothing moves, those that
    // read the copies of what moves, and the two that lay the copies into their grids.
    private const int VoxelFillStage = SweepStage + SweepKernelCount, StepRead = 19, StepWritten = 20, VoxelFillPasses = 21,
        VoxelLightStage = VoxelFillStage + VoxelFillPasses, VoxelLightPasses = 23, GridsEmptied = 46, CopiesStood = 47,
        StageCount = VoxelLightStage + CopiesStood + 1;

    // The light's passes that send rays, keep the pose of a copy, take that of a cell or ask what
    // shows at a pixel. Each has a second pipeline that reads the copies of what moves, and the
    // others read none.
    private static readonly VoxelLightPass[] CopiesRead = [VoxelLightPass.Turn, VoxelLightPass.Claim, VoxelLightPass.Make, VoxelLightPass.Tie,
        VoxelLightPass.Renew, VoxelLightPass.Choose, VoxelLightPass.Cast, VoxelLightPass.Take, VoxelLightPass.Shade, VoxelLightPass.LightEnds,
        VoxelLightPass.LightEndsAgain, VoxelLightPass.Gather, VoxelLightPass.MixWide, VoxelLightPass.MixFine, VoxelLightPass.Pixels, VoxelLightPass.Sweep,
        VoxelLightPass.Ask];

    // The buffers gi_voxel_fill.slang binds in their order by the module's names, the scene's
    // corners and copies given apart, and the cells bound again by rows of four uints.
    private static readonly string?[] VoxelFillBuffers = ["batch", "chunks", "entries", null, null, "regions", "counts", "touched", "cuts", "pairs", "pieces",
        "cells", "cells", "fulls", "list", "picked", "tops", "blocks", "bricks", "records", "held", "pages", "kept"];
    private const int VoxelCorners = 3, VoxelCopies = 4;

    private static readonly VkDescriptorType[] VoxelFillTypes = [.. VoxelFillBuffers.Select(_ => VkDescriptorType.StorageBuffer)];

    // The bindings of gi_voxel_light.slang in their order, the frame's numbers, the store's
    // regions, blocks, bricks and records, the light's five buffers, the lights, the light from
    // all around, a view's depth and normals, the light and the shares of the sky it takes, its
    // camera, the copies of what moves, bound twice, to read and to lay into their grids, and the
    // view's occlusion.
    private static readonly VkDescriptorType[] VoxelLightTypes = [VkDescriptorType.UniformBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.UniformBuffer, VkDescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler, VkDescriptorType.SampledImage,
        VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.SampledImage];

    // What the passes that step a box are pushed, the level's first entry and the first beside
    // its box, the axis and whether the step goes up, the regions across, and where the taken
    // pages of the bricks and of the records lie.
    [StructLayout(LayoutKind.Sequential)]
    private struct BoxStep
    {
        public uint Top, Beside, Axis, Up, Across, BrickPagesAt, RecordPagesAt, Unused;
    }

    // What loads the fill's kernel and the light's kernels, asked the first time a frame lights
    // the voxels, so a program whose light is not taken from them loads and makes neither.
    private Func<(byte[]? Fill, IReadOnlyList<byte[]?> Light)>? _voxelKernels;

    // What loads the light's kernels that read the copies, asked once the store is shown or a
    // mesh moves, what makes their pipelines, and what has that stop before the next.
    private Func<IReadOnlyList<byte[]?>>? _copiesKernels;
    private Task<ComputeStage[]>? _copiesMade;
    private CancellationTokenSource? _copiesLeft;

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
                var (fill, light) = load();
                if (fill is { Length: > 0 } && light.All(kernel => kernel is { Length: > 0 })) MakeVoxels(fill, light!);
            }
            return _giStages[VoxelFillStage].Pipeline.Handle != 0;
        }
    }

    // The light's kernel that holds a pass, by its place in Renderer.VoxelLightKernels.
    private static int KernelOf(int pass) => (VoxelLightPass)pass switch
    {
        VoxelLightPass.Cast or VoxelLightPass.Shade => 1,
        VoxelLightPass.Pixels => 2,
        VoxelLightPass.Renew or VoxelLightPass.Choose or VoxelLightPass.Take => 3,
        _ => 0,
    };

    // Makes a pipeline for each pass of the fill and of the light together on workers, the frame
    // waiting for them, a pass told by the constant its kernel is made with.
    private void MakeVoxels(byte[] fill, IReadOnlyList<byte[]> light)
    {
        var made = new ComputeStage[VoxelFillPasses + VoxelLightPasses];
        Parallel.For(0, made.Length, i => made[i] = i < VoxelFillPasses
            ? device.MakeComputeStage(fill, VoxelFillTypes, (uint)sizeof(BoxStep), pass: (uint)i)
            : device.MakeComputeStage(light[KernelOf(i - VoxelFillPasses)], VoxelLightTypes, 0, pass: (uint)(i - VoxelFillPasses)));
        made.CopyTo(_giStages, VoxelFillStage);
    }

    // Starts a thread of its own that makes the pipelines that read the copies of what moves,
    // the first time it is asked.
    private void AskCopies()
    {
        if (_copiesKernels is not { } load) return;
        _copiesKernels = null;
        _copiesLeft = new CancellationTokenSource();
        var left = _copiesLeft.Token;
        _copiesMade = Task.Factory.StartNew(() => MakeCopies(load, left), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>
    /// Has the pipelines that read the copies made before a mesh moves. Where the device is the
    /// processor itself they wait for one that does, since the cores that make them draw the
    /// frames too and the program's own memory holds them.
    /// </summary>
    internal void ExpectCopies()
    {
        if (device.AdapterInfo.DeviceType != GraphicsDeviceType.Cpu) AskCopies();
    }

    /// <summary>
    /// Whether the light can read the copies of what moves. The pipelines that do are made beside
    /// the frames, from <see cref="ExpectCopies"/> or from the first time this is asked, and it
    /// says no until they stand, so no frame waits for them.
    /// </summary>
    internal bool ReadsCopies
    {
        get
        {
            AskCopies();
            if (_copiesMade is { IsCompleted: true } done)
            {
                if (done.IsCompletedSuccessfully)
                    for (int pass = VoxelLightPasses; pass < done.Result.Length; pass++) _giStages[VoxelLightStage + pass] = done.Result[pass];
                else Logger.Warn($"The driver made no pipeline that reads what moves in the voxels, so their light passes through it. {done.Exception?.GetBaseException().Message}");
                (_copiesMade, _copiesLeft) = (null, null);
            }
            return _giStages[VoxelLightStage + GridsEmptied].Pipeline.Handle != 0;
        }
    }

    /// <summary>Whether the pipelines that read the copies of what moves are being made.</summary>
    internal bool MakesCopies => _copiesMade is not null;

    // Makes the pipelines that read the copies and the two that lay them into their grids on
    // threads of their own, three at most and no more than half as many as the processors, so the
    // frames drawn meanwhile keep the rest and the pool's threads.
    private ComputeStage[] MakeCopies(Func<IReadOnlyList<byte[]?>> load, CancellationToken left)
    {
        var made = new ComputeStage[CopiesStood + 1];
        var light = load();
        if (light.Any(kernel => kernel is not { Length: > 0 })) return made;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var passes = new System.Collections.Concurrent.ConcurrentQueue<int>([.. CopiesRead.Select(pass => VoxelLightPasses + (int)pass), GridsEmptied, CopiesStood]);
        void Make()
        {
            while (!left.IsCancellationRequested && passes.TryDequeue(out var pass))
                made[pass] = device.MakeComputeStage(light[KernelOf(pass - VoxelLightPasses)]!, VoxelLightTypes, 0, pass: (uint)(pass - VoxelLightPasses));
        }
        try
        {
            Task.WaitAll([.. Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount / 2, 1, 3)).Select(_ =>
                Task.Factory.StartNew(Make, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))]);
        }
        catch
        {
            Destroy(made.Where(stage => stage.Pipeline.Handle != 0));
            throw;
        }
        Logger.Info($"The pipelines that read what moves in the voxels were made in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms beside the frames.");
        return made;
    }

    // Has the thread that makes them stop and lets go of what it made.
    private void ForgetCopies()
    {
        _copiesLeft?.Cancel();
        if (_copiesMade is { } making)
        {
            Task.WaitAny(making);
            if (making.IsCompletedSuccessfully) Destroy(making.Result.Where(stage => stage.Pipeline.Handle != 0));
        }
        (_copiesKernels, _copiesMade, _copiesLeft) = (null, null, null);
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
    internal readonly record struct VoxelLit(GpuGiLights Lights, IImageView Environment, ISampler EnvironmentSampler, IImageView? Occlusion);

    /// <summary>
    /// Records a frame of the light in <paramref name="store"/> as <paramref name="numbers"/> and
    /// <paramref name="steps"/> have it (<see cref="VoxelLightFrames"/>), the last of them writing
    /// the light each point of <paramref name="view"/> takes, the lamps' own with it, its share
    /// of the sky and its normal. The copies of <paramref name="movers"/> are laid into their
    /// grids before the light. What the passes write is left ready for the model pass to read.
    /// Where the window draws nothing, <paramref name="view"/> is one that was drawn in the frame
    /// before and <paramref name="seen"/> is false, and its points are not read again.
    /// </summary>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordVoxelLight(ICommandBuffer commandBuffer, GpuVoxelStore store, GpuVoxelLight light, in VoxelLit lit, SplitView view,
        ReadOnlySpan<float> numbers, IReadOnlyList<VoxelLightStep> steps, VoxelMovers? movers = null, bool seen = true)
    {
        var run = new ProbeRun(this, device, commandBuffer, [(VoxelLightStage, 1)]);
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
        var reads = movers is { Read: true };
        foreach (var step in steps)
        {
            if (!seen && step.Pass is VoxelLightPass.Pixels or VoxelLightPass.Ask) continue;
            var stage = VoxelLightStage + (int)step.Pass + (reads && CopiesRead.Contains(step.Pass) ? VoxelLightPasses : 0);
            api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[stage].Pipeline);
            api.vkCmdDispatch(cmd, (uint)step.GroupsX, (uint)step.GroupsY, 1);
            AfterVoxels(cmd);
            MarkGlobalIllumination(commandBuffer, VoxelLightMarks[(int)step.Pass]);
        }
        TurnGathered(cmd, view.Surface, written: false);
        return run;
    }

    /// <summary>
    /// Records the light each point of <paramref name="view"/> takes, a view drawn beside the
    /// window after the frame's light in <paramref name="store"/> (<see
    /// cref="RecordVoxelLight"/>), by the frame's numbers but for <paramref name="numbers"/>, its
    /// own (<see cref="VoxelLightFrames.WriteView"/>). The cells its points do not find are made
    /// in the frame after, and where <paramref name="count"/> gives a buffer and a place in it,
    /// the asks before it and after it are copied there.
    /// </summary>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordVoxelView(ICommandBuffer commandBuffer, GpuVoxelStore store, GpuVoxelLight light, in VoxelLit lit, SplitView view,
        ReadOnlySpan<float> numbers, bool copies, (IBuffer To, ulong At)? count)
    {
        // The view's shadow maps, its depth and its occlusion stand before its light, so the mark
        // after it holds its pass alone.
        MarkGlobalIllumination(commandBuffer, "view_depth");
        var run = new ProbeRun(this, device, commandBuffer, [(VoxelLightStage, 1)]);
        var cmd = run.Commands;
        var api = device.Api;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers | VkPipelineStageFlags2.Transfer, VkAccessFlags2.UniformRead | VkAccessFlags2.TransferRead,
            VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        WriteView(cmd, view.Surface, view.View);
        fixed (float* data = numbers)
            api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)light.Numbers).Buffer, 4 * VoxelLightFrames.ViewAt, (ulong)numbers.Length * 4, data);
        if (count is var (before, first)) CopyAsks(cmd, light, before, first);
        AfterVoxels(cmd);
        TurnGathered(cmd, view.Surface, written: true);
        var set = VoxelLightSet(run, store, light, lit, view);
        api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, GiStages[VoxelLightStage].Layout, 0, 1, &set, 0, null);
        api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[VoxelLightStage + (int)VoxelLightPass.Pixels + (copies ? VoxelLightPasses : 0)].Pipeline);
        api.vkCmdDispatch(cmd, (view.Surface.Width + 7) / 8, (view.Surface.Height + 7) / 8, 1);
        AfterVoxels(cmd);
        if (count is var (after, second))
        {
            CopyAsks(cmd, light, after, second + 4);
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.Host, VkAccessFlags2.HostRead);
        }
        MarkGlobalIllumination(commandBuffer, "gi_voxel_light_view");
        TurnGathered(cmd, view.Surface, written: false);
        return run;
    }

    // Copies how many asks the lists hold into a buffer at a place.
    private void CopyAsks(VkCommandBuffer cmd, GpuVoxelLight light, IBuffer to, ulong at)
    {
        var asks = new VkBufferCopy { dstOffset = at, size = 4 };
        device.Api.vkCmdCopyBuffer(cmd, ((VulkanBuffer)light.Lists).Buffer, ((VulkanBuffer)to).Buffer, 1, &asks);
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
        // The set must hold an image, and the numbers say whether the occlusion is read.
        Image(19, lit.Occlusion ?? view.Normals, null, VkImageLayout.ShaderReadOnlyOptimal);
        return set;
    }
}

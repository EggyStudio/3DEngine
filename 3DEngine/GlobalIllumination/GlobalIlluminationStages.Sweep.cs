using System.Runtime.InteropServices;
using RadianceCascades;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

// The light swept through the field's cells, one cascade a frame (gi_sweep.slang), and what each
// view reads of it.
internal sealed unsafe partial class GlobalIlluminationStages
{
    /// <summary>The push constants, <c>SweepPush</c> of <c>gi_sweep.slang</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SweepPush
    {
        public int Size, Cascades, Ways, Cascade, Set, Wave;
        public uint Turn, Round, Changed;
        public int Places;
    }

    // The sweep's kernels after the split's, by their place in Renderer.SweepKernels.
    private const int SweepStage = RaySplitStage + SplitKernelCount;
    private const int WallsKernel = 0, StopsKernel = 1, LampsKernel = 2, SendKernel = 3, SweepKernel = 4, SumsKernel = 5, ReadKernel = 6, FillKernel = 7,
        SweepKernelCount = 8;

    // The bindings of gi_sweep.slang in their order, the field's distance, its info and second
    // sheets, the volume's stops, sent, passed and taken light, the field's albedo and glow, the
    // lights, the field's faces, the turns the light last moved in, the frame's numbers, the sums,
    // the lamps' sums and the light from all around, and a view's depth, normals and camera with
    // the light and the shares of the sky it reads.
    private static readonly VkDescriptorType[] SweepTypes = [VkDescriptorType.CombinedImageSampler, VkDescriptorType.UniformBuffer, VkDescriptorType.SampledImage,
        VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler, VkDescriptorType.UniformBuffer, VkDescriptorType.SampledImage,
        VkDescriptorType.StorageBuffer, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
        VkDescriptorType.CombinedImageSampler, VkDescriptorType.CombinedImageSampler, VkDescriptorType.SampledImage, VkDescriptorType.UniformBuffer,
        VkDescriptorType.StorageImage, VkDescriptorType.StorageImage];

    // What loads the sweep's kernels, asked the first time a frame sweeps the light, so a program
    // whose light is not swept loads and makes none of them.
    private Func<IReadOnlyList<byte[]?>>? _sweepKernels;

    /// <summary>
    /// Whether the light can be swept through the field's cells, its kernels loaded and made into
    /// pipelines the first time it is asked, and not where one of them was not given.
    /// </summary>
    internal bool SweepsLight
    {
        get
        {
            if (_sweepKernels is { } load)
            {
                _sweepKernels = null;
                MakeSweep(load());
            }
            return _giStages[SweepStage].Pipeline.Handle != 0;
        }
    }

    // Makes the sweep's pipelines together on workers, the frame waiting for them, or none where a
    // kernel is missing.
    private void MakeSweep(IReadOnlyList<byte[]?> kernels)
    {
        if (kernels.Count != SweepKernelCount || kernels.Any(kernel => kernel is not { Length: > 0 })) return;
        var made = new ComputeStage[SweepKernelCount];
        Parallel.For(0, made.Length, i => made[i] = device.MakeComputeStage(kernels[i]!, SweepTypes, (uint)sizeof(SweepPush)));
        made.CopyTo(_giStages, SweepStage);
    }

    /// <summary>What the sweep's passes read of the frame beside its volume.</summary>
    internal readonly record struct SweepScene(GpuGiLights Lights, GpuSceneField Field, IImageView Environment, ISampler EnvironmentSampler);

    /// <summary>
    /// Records the frame's turn into <paramref name="volume"/>, its cascade's walls where they are
    /// made again, the lamps' light within <paramref name="places"/> of the places
    /// <paramref name="frame"/> names or in every cell below 0, the light the surfaces send, the
    /// waves and the sums, or nothing of them in a turn whose cascade rests.
    /// </summary>
    /// <remarks>
    /// The descriptor set goes with what it returns, let go once no frame in flight reads it.
    /// </remarks>
    public IDisposable RecordSweep(ICommandBuffer commandBuffer, GpuSweepVolume volume, in SweepScene scene, SweepTurns turns, ReadOnlySpan<byte> frame, int places)
    {
        var run = new ProbeRun(this, device, commandBuffer, [(SweepStage, 1)]);
        var cmd = run.Commands;
        var api = device.Api;
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.UniformRead | VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.Transfer,
            VkAccessFlags2.TransferWrite);
        fixed (byte* data = frame)
            api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)volume.Frame).Buffer, 0, (ulong)frame.Length, data);
        if (turns.Begins)
            foreach (var buffer in volume.Held)
                api.vkCmdFillBuffer(cmd, ((VulkanBuffer)buffer).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader,
            VkAccessFlags2.UniformRead | VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        if (!turns.Works) return run;

        var set = SweepSet(run, volume, scene);
        var layout = GiStages[SweepStage].Layout;
        api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, layout, 0, 1, &set, 0, null);
        var shape = volume.Shape;
        var push = new SweepPush
        {
            Size = shape.Size, Cascades = shape.Cascades, Ways = shape.Ways, Cascade = turns.Cascade, Set = turns.Set, Turn = turns.Turn,
            Round = SweepTurns.Round, Changed = turns.Changed, Places = places,
        };
        void Pass(int kernel, int x, int y, int z)
        {
            var p = push;
            api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[SweepStage + kernel].Pipeline);
            api.vkCmdPushConstants(cmd, layout, VkShaderStageFlags.Compute, 0, (uint)sizeof(SweepPush), &p);
            api.vkCmdDispatch(cmd, (uint)x, (uint)y, (uint)z);
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader,
                VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        }
        // The walls' kernels run over groups of four cells a side and the lamps' of a block.
        var (side, deep, fours) = (shape.Side, shape.Deep(turns.Turn, SweepTurns.Round), shape.Size / 4);
        if (turns.MakesWalls)
        {
            Pass(WallsKernel, fours, fours, fours);
            Pass(StopsKernel, fours, fours, fours);
            MarkGlobalIllumination(commandBuffer, "gi_sweep_walls");
        }
        if (places != 0 || turns.CornerOf(turns.Cascade) != turns.CornerBefore(turns.Cascade))
        {
            Pass(LampsKernel, side, side, side);
            MarkGlobalIllumination(commandBuffer, "gi_sweep_lamps");
        }
        Pass(SendKernel, side, side, deep);
        MarkGlobalIllumination(commandBuffer, "gi_sweep_send");
        for (int wave = 0; wave < shape.Waves; wave++)
        {
            push.Wave = wave;
            Pass(SweepKernel, side, side, deep);
        }
        MarkGlobalIllumination(commandBuffer, "gi_sweep_waves");
        Pass(SumsKernel, side, side, deep);
        MarkGlobalIllumination(commandBuffer, "gi_sweep_sums");
        return run;
    }

    /// <summary>
    /// Records what <paramref name="view"/> reads of the volume as the frame's turn left it, a
    /// texel for each of its depth's, and then the light of the texels the read found none for,
    /// taken from those around, timed under <paramref name="mark"/>.
    /// </summary>
    public IDisposable RecordSweptView(ICommandBuffer commandBuffer, GpuSweepVolume volume, in SweepScene scene, SplitView view, string mark)
    {
        var run = new ProbeRun(this, device, commandBuffer, [(SweepStage, 1)]);
        var cmd = run.Commands;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers, VkAccessFlags2.UniformRead, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        WriteView(cmd, view.Surface, view.View);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.UniformRead);
        VkImage[] images = [((VulkanImage)view.Surface.Light).Image, ((VulkanImage)view.Surface.Skies).Image];
        device.PipelineBarrier(cmd, [.. images.Select(image => ImageBarrier(image, ColorLevels(0, 1), VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            readers, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite))]);
        var layout = GiStages[SweepStage].Layout;
        var set = SweepSet(run, volume, scene, view);
        device.Api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, layout, 0, 1, &set, 0, null);
        var shape = volume.Shape;
        var push = new SweepPush { Size = shape.Size, Cascades = shape.Cascades, Ways = shape.Ways, Round = SweepTurns.Round };
        // The read, and the fill's two waves.
        for (int pass = 0; pass < 3; pass++)
        {
            if (pass > 0)
                device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader,
                    VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
            push.Wave = Math.Max(0, pass - 1);
            device.Api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, GiStages[SweepStage + (pass == 0 ? ReadKernel : FillKernel)].Pipeline);
            device.Api.vkCmdPushConstants(cmd, layout, VkShaderStageFlags.Compute, 0, (uint)sizeof(SweepPush), &push);
            device.Api.vkCmdDispatch(cmd, (view.Surface.Width + 7) / 8, (view.Surface.Height + 7) / 8, 1);
        }
        MarkGlobalIllumination(commandBuffer, mark);
        device.PipelineBarrier(cmd, [.. images.Select(image => ImageBarrier(image, ColorLevels(0, 1), VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite, readers, VkAccessFlags2.ShaderRead))]);
        return run;
    }

    // The set every kernel of a turn reads and writes the volume through, or a view's own, whose
    // depth and images the kernels of a turn leave alone.
    private static VkDescriptorSet SweepSet(ProbeRun run, GpuSweepVolume volume, in SweepScene scene, SplitView? view = null)
    {
        var set = run.Set(SweepStage);
        var field = scene.Field;
        void Read(uint binding, IImageView image, ISampler? sampler) => run.Image(set, binding, SweepTypes[binding], ((VulkanImageView)image).View, sampler,
            VkImageLayout.ShaderReadOnlyOptimal);
        void Buffer(uint binding, IBuffer buffer) => run.Buffer(set, binding, SweepTypes[binding], buffer);
        Read(0, field.View, field.Sampler);
        Buffer(1, field.Info);
        Read(2, field.SecondView, null);
        Buffer(3, volume.Stops);
        Buffer(4, volume.Sent);
        Buffer(5, volume.Passed);
        Buffer(6, volume.Taken);
        Read(7, field.AlbedoView, field.Sampler);
        Read(8, field.GlowView, field.Sampler);
        Buffer(9, scene.Lights.Lights);
        Read(10, field.FacesView, null);
        Buffer(11, volume.Moved);
        Buffer(12, volume.Frame);
        Buffer(13, volume.Total);
        Buffer(14, volume.LampSums);
        Read(15, scene.Environment, scene.EnvironmentSampler);
        if (view is not { } seen) return set;
        Read(16, seen.Depth, seen.DepthSampler);
        Read(17, seen.Normals, null);
        Buffer(18, seen.Surface.View);
        run.Image(set, 19, SweepTypes[19], ((VulkanImageView)seen.Surface.LightView).View, null, VkImageLayout.General);
        run.Image(set, 20, SweepTypes[20], ((VulkanImageView)seen.Surface.SkiesView).View, null, VkImageLayout.General);
        return set;
    }
}

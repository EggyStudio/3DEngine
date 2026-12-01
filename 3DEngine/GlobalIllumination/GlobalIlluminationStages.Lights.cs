using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

internal sealed unsafe partial class GlobalIlluminationStages
{
    /// <summary>
    /// Makes the buffers of the lights global illumination's passes read, holding no light and no
    /// glow light's faces decided.
    /// </summary>
    public GpuGiLights CreateLights()
    {
        var lights = device.CreateBuffer(new BufferDesc(GpuGiLights.LightsBytes, BufferUsage.Uniform | BufferUsage.Storage | BufferUsage.TransferDst | BufferUsage.TransferSrc));
        var glowFaces = device.CreateBuffer(new BufferDesc(GlowLights.Most * 4, BufferUsage.Storage | BufferUsage.TransferDst | BufferUsage.TransferSrc));
        var cmd = device.BeginSingleTimeCommands();
        device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)lights).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
        device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)glowFaces).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.AllCommands,
            VkAccessFlags2.UniformRead | VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        device.EndSingleTimeCommands(cmd);
        return new GpuGiLights(lights, glowFaces);
    }

    /// <summary>
    /// Records the frame's lights into <paramref name="gi"/>, with each glow light's faces read
    /// open or closed in the field, ahead of every pass of the frame that reads them.
    /// </summary>
    /// <param name="commandBuffer">The frame's commands.</param>
    /// <param name="gi">The lights' buffers.</param>
    /// <param name="field">The scene's distance field, built this frame.</param>
    /// <param name="lights">The lights, <see cref="GpuGiLights.LightsBytes"/> of them.</param>
    /// <param name="fieldBuilt">The cascades a build of the frame changed, a bit a cascade, none
    /// where no build did.</param>
    /// <param name="changedLow">The least corner of the box the frame's builds changed, against
    /// the frame's origin.</param>
    /// <param name="changedHigh">The most corner of that box.</param>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordLights(ICommandBuffer commandBuffer, GpuGiLights gi, GpuSceneField field, ReadOnlySpan<byte> lights, uint fieldBuilt,
        Vector3 changedLow, Vector3 changedHigh)
    {
        var faces = GiStages[GlowFacesStage].Pipeline.Handle != 0;
        var run = new ProbeRun(this, device, commandBuffer, faces ? [(GlowFacesStage, 1)] : []);
        var cmd = run.Commands;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers, VkAccessFlags2.UniformRead, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        var bytes = lights[..(Math.Min(lights.Length, GpuGiLights.LightsBytes) & ~3)];
        fixed (byte* data = bytes)
            device.Api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)gi.Lights).Buffer, 0, (ulong)bytes.Length, data);
        // Each glow light's faces read open or closed in the field, written into the lights before
        // any pass reads them.
        if (faces)
        {
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite,
                VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
            var set = run.Set(GlowFacesStage);
            run.Image(set, 0, VkDescriptorType.CombinedImageSampler, ((VulkanImageView)field.View).View, field.Sampler, VkImageLayout.ShaderReadOnlyOptimal);
            run.Buffer(set, 1, VkDescriptorType.UniformBuffer, field.Info);
            run.Buffer(set, 2, VkDescriptorType.StorageBuffer, gi.Lights);
            run.Buffer(set, 3, VkDescriptorType.StorageBuffer, gi.GlowFaces);
            var push = new GlowFacesPush
            {
                At = GlowLights.Offset, Bytes = GlowLights.Bytes, Built = fieldBuilt,
                ChangedLow = new Vector4(changedLow, 0), ChangedHigh = new Vector4(changedHigh, 0),
            };
            run.Dispatch(GlowFacesStage, set, MemoryMarshal.AsBytes(new ReadOnlySpan<GlowFacesPush>(in push)), GlowLights.Most);
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.UniformRead);
            MarkGlobalIllumination(commandBuffer, "gi_glow_faces");
        }
        return run;
    }
}

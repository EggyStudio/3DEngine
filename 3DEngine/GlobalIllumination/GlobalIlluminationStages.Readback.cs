using System.Runtime.InteropServices;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

// The split cascades' images read back whole, for the tests and the console, with the frames in
// flight finished.
internal sealed unsafe partial class GlobalIlluminationStages
{
    // An image of half floats, so many a texel, read back from the general layout it stays in,
    // which a copy reads.
    private float[] ReadGeneralImage(VkImage image, VkExtent3D extent, int channels)
    {
        device.FlushUploads();
        device.Api.vkDeviceWaitIdle().CheckResult();
        var buffer = (VulkanBuffer)device.CreateBuffer(new BufferDesc(extent.width * extent.height * extent.depth * (uint)channels * 2, BufferUsage.TransferDst, CpuAccessMode.Read));
        try
        {
            var cmd = device.BeginSingleTimeCommands();
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferRead);
            var region = new VkBufferImageCopy { imageSubresource = new VkImageSubresourceLayers(VkImageAspectFlags.Color, 0, 0, 1), imageExtent = extent };
            device.Api.vkCmdCopyImageToBuffer(cmd, image, VkImageLayout.General, buffer.Buffer, 1, &region);
            device.EndSingleTimeCommands(cmd);
            return Halves(buffer);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <summary>
    /// What each pixel's gather from the split cascades was read by
    /// (<see cref="GpuSurfaceGather.Causes"/>), four floats a pixel, row by row, read back with the
    /// frames in flight finished.
    /// </summary>
    internal float[] ReadSplitCauses(GpuSurfaceGather surface) =>
        ReadGeneralImage(((VulkanImage)surface.Causes!).Image, new VkExtent3D(surface.Width, surface.Height, 1), 4);

    /// <summary>
    /// The light the window's surfaces gathered, four floats a pixel, row by row, read back for a
    /// test with the frames in flight finished.
    /// </summary>
    internal float[] ReadSurfaceGather(GpuSurfaceGather surface)
    {
        device.FlushUploads();
        device.Api.vkDeviceWaitIdle().CheckResult();
        var image = ((VulkanImage)surface.Light).Image;
        var buffer = (VulkanBuffer)device.CreateBuffer(new BufferDesc(8UL * surface.Width * surface.Height, BufferUsage.TransferDst, CpuAccessMode.Read));
        try
        {
            var cmd = device.BeginSingleTimeCommands();
            var whole = ColorLevels(0, 1);
            device.PipelineBarrier(cmd, ImageBarrier(image, whole, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.TransferSrcOptimal,
                VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferRead));
            var region = new VkBufferImageCopy
            {
                imageSubresource = new VkImageSubresourceLayers(VkImageAspectFlags.Color, 0, 0, 1),
                imageExtent = new VkExtent3D(surface.Width, surface.Height, 1),
            };
            device.Api.vkCmdCopyImageToBuffer(cmd, image, VkImageLayout.TransferSrcOptimal, buffer.Buffer, 1, &region);
            device.PipelineBarrier(cmd, ImageBarrier(image, whole, VkImageLayout.TransferSrcOptimal, VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferRead, VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderRead));
            device.EndSingleTimeCommands(cmd);
            return Halves(buffer);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    // A buffer of half floats read as floats.
    private float[] Halves(VulkanBuffer buffer)
    {
        var halves = MemoryMarshal.Cast<byte, Half>(device.Read(buffer));
        var values = new float[halves.Length];
        for (int i = 0; i < halves.Length; i++) values[i] = (float)halves[i];
        return values;
    }
}

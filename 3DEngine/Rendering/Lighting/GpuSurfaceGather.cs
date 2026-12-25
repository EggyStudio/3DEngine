using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

/// <summary>
/// A view's surfaces lit by the split cascades as the RadianceCascades module gathers a surface
/// point, which <c>gi_split.slang</c> writes, or by the light swept through the field's cells,
/// which <c>gi_sweep.slang</c> writes, a texel for each of the view's depth's, as the model pass
/// reads it for its indirect light, with the share of the glow lights' light let through to each
/// point the split gathers, and the view it was gathered through.
/// </summary>
internal sealed unsafe class GpuSurfaceGather : IDisposable
{
    private GpuSurfaceGather(uint width, uint height, Extent2D pixels, IImage light, IImageView lightView, IImage skies, IImageView skiesView,
        IImage? glowShares, IImageView? glowSharesView, IBuffer view, ISampler sampler, IBuffer? corners, IImage? causes, IImageView? causesView) =>
        (Width, Height, Pixels, Light, LightView, Skies, SkiesView, GlowShares, GlowSharesView, View, Sampler, Corners, Causes, CausesView) =
        (width, height, pixels, light, lightView, skies, skiesView, glowShares, glowSharesView, view, sampler, corners, causes, causesView);

    /// <summary>
    /// The bytes of the view a gather reads its points through, as <c>screenmarch.slang</c>'s
    /// <c>ScreenView</c> lays them out, three matrices and two float4s.
    /// </summary>
    public const int ViewBytes = 3 * 64 + 2 * 16;

    /// <summary>The texels across, the view's depth's.</summary>
    public uint Width { get; }

    /// <summary>The texels down, the view's depth's.</summary>
    public uint Height { get; }

    /// <summary>The view's pixels, each of which traces a ray of the split's a frame.</summary>
    public Extent2D Pixels { get; }

    /// <summary>
    /// The light each texel's point takes over pi in rgb, -1 where the depth holds no surface or
    /// the store holds no probe about the point, and the point's distance from the eye in alpha, -1
    /// where the depth holds no surface.
    /// </summary>
    public IImage Light { get; }

    /// <summary>The view of <see cref="Light"/>.</summary>
    public IImageView LightView { get; }

    /// <summary>
    /// The share of the sky the split's store lets through along the way each texel's point
    /// reflects the eye's in red, which the model pass weighs the environment's reflection by, 1
    /// where the depth holds no surface or the store does not hold the point, and the point's
    /// normal in green, blue and alpha, each axis halved and raised by a half, by which the model
    /// pass tells the gather of its own surface where two faces meet at one distance.
    /// </summary>
    public IImage Skies { get; }

    /// <summary>The view of <see cref="Skies"/>.</summary>
    public IImageView SkiesView { get; }

    /// <summary>
    /// The share of the glow lights' light at each texel's point that what stands between lets
    /// through in rgb, -1 where the lights send it none or the depth holds no surface, and the
    /// point's distance from the eye in alpha, or none where the light is not the split's.
    /// </summary>
    public IImage? GlowShares { get; }

    /// <summary>The view of <see cref="GlowShares"/>, or none.</summary>
    public IImageView? GlowSharesView { get; }

    /// <summary>
    /// What each texel's gather from the split cascades is read by, four half floats a texel kept
    /// in the general layout, as <c>gi_split.slang</c> writes it where <c>gi.split_cause</c> asks,
    /// or none.
    /// </summary>
    public IImage? Causes { get; }

    /// <summary>The view of <see cref="Causes"/>, or none.</summary>
    public IImageView? CausesView { get; }

    /// <summary>
    /// The view the light was gathered through, <see cref="ViewBytes"/> long.
    /// </summary>
    public IBuffer View { get; }

    /// <summary>A sampler that reads a texel as it is.</summary>
    public ISampler Sampler { get; }

    /// <summary>
    /// Which of the eight probes of the finest cascade about each texel's point its rays go to,
    /// kept as the probe's cell by its low two bits on each axis, six bits of a byte a texel and
    /// four texels to a uint, which the ask writes for a point and the trace reads back in the
    /// same frame, or none where the light is not the split's.
    /// </summary>
    /// <remarks>
    /// It is never cleared, since the trace reads only a point the ask kept a corner for in the
    /// same frame, after the ask has written it. The bits name the cell rather than its step
    /// from the ask's floor of the point, since the ask and the trace are kernels compiled apart
    /// and may floor a place at a cell's face to cells a float step apart.
    /// </remarks>
    public IBuffer? Corners { get; }

    /// <summary>
    /// Makes the gather of a view of <paramref name="pixels"/> whose depth is
    /// <paramref name="width"/> by <paramref name="height"/> texels, every texel -1 until the first
    /// frame gathers it, so the model pass takes the light from beyond the probes there and marches
    /// to the glow lights, and its sky's share 1, and where <paramref name="causes"/> is set the
    /// image its causes are read into. The clear is recorded into <paramref name="frame"/> where it
    /// is given, the frame's own commands, as a view first drawn in a frame makes its gather, and
    /// else submitted alone and waited for. <paramref name="split"/> is set where the split gathers
    /// it, which keeps the corners and the glow lights' shares.
    /// </summary>
    public static GpuSurfaceGather Create(GraphicsDevice device, uint width, uint height, Extent2D pixels, bool causes = false, ICommandBuffer? frame = null,
        bool split = true)
    {
        // Copied out too, where a test reads what each pixel gathered.
        var light = device.CreateImage(new ImageDesc(new Extent2D(width, height), ImageFormat.R16G16B16A16_Float,
            ImageUsage.Sampled | ImageUsage.Storage | ImageUsage.TransferDst | ImageUsage.TransferSrc));
        device.Name(light, "Surfaces' light as the module gathers it");
        var lightView = device.CreateImageView(light);
        var view = device.CreateBuffer(new BufferDesc(ViewBytes, BufferUsage.Uniform | BufferUsage.TransferDst));
        var sampler = device.CreateSampler(new SamplerDesc(SamplerFilter.Nearest, SamplerFilter.Nearest,
            SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge));
        var kept = split ? device.CreateBuffer(new BufferDesc(Math.Max(1, ((ulong)width * height + 3) / 4) * 4, BufferUsage.Storage)) : null;
        if (kept is not null) device.Name(kept, "Surfaces' corners of the probes their rays go to");
        var own = (frame as VulkanCommandBuffer)?.Handle;
        var cmd = own ?? device.BeginSingleTimeCommands();
        var whole = ColorLevels(0, 1);
        void Clear(IImage cleared, float to)
        {
            var image = ((VulkanImage)cleared).Image;
            device.PipelineBarrier(cmd, [ImageBarrier(image, whole, VkImageLayout.Undefined, VkImageLayout.General,
                VkPipelineStageFlags2.None, VkAccessFlags2.None, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite)]);
            var color = new VkClearColorValue(to, to, to, to);
            var levels = whole;
            device.Api.vkCmdClearColorImage(cmd, image, VkImageLayout.General, &color, 1, &levels);
            device.PipelineBarrier(cmd, [ImageBarrier(image, whole, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderRead)]);
            ((VulkanImage)cleared).Layout = VkImageLayout.ShaderReadOnlyOptimal;
        }
        Clear(light, -1f);
        var skies = device.CreateImage(new ImageDesc(new Extent2D(width, height), ImageFormat.R8G8B8A8_UNorm,
            ImageUsage.Sampled | ImageUsage.Storage | ImageUsage.TransferDst));
        device.Name(skies, "Surfaces' share of the sky along their mirror ways");
        Clear(skies, 1f);
        IImage? shares = null;
        if (split)
        {
            shares = device.CreateImage(new ImageDesc(new Extent2D(width, height), ImageFormat.R16G16B16A16_Float,
                ImageUsage.Sampled | ImageUsage.Storage | ImageUsage.TransferDst));
            device.Name(shares, "Surfaces' share of the glow lights' light let through");
            Clear(shares, -1f);
        }
        IImage? cause = null;
        if (causes)
        {
            cause = device.CreateImage(new ImageDesc(new Extent2D(width, height), ImageFormat.R16G16B16A16_Float, ImageUsage.Storage | ImageUsage.TransferSrc));
            device.Name(cause, "Surfaces' gather read by its causes");
            device.PipelineBarrier(cmd, [ImageBarrier(((VulkanImage)cause).Image, whole, VkImageLayout.Undefined, VkImageLayout.General,
                VkPipelineStageFlags2.None, VkAccessFlags2.None, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite)]);
        }
        if (own is null) device.EndSingleTimeCommands(cmd);
        if (cause is not null) ((VulkanImage)cause).Layout = VkImageLayout.General;
        return new GpuSurfaceGather(width, height, pixels, light, lightView, skies, device.CreateImageView(skies), shares,
            shares is null ? null : device.CreateImageView(shares), view, sampler, kept, cause, cause is null ? null : device.CreateImageView(cause));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Sampler.Dispose();
        View.Dispose();
        Corners?.Dispose();
        LightView.Dispose();
        Light.Dispose();
        SkiesView.Dispose();
        Skies.Dispose();
        GlowSharesView?.Dispose();
        GlowShares?.Dispose();
        CausesView?.Dispose();
        Causes?.Dispose();
    }
}

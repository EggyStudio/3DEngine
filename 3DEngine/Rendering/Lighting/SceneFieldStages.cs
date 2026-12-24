using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

/// <summary>
/// The scene field's compute stages on the device and the passes that build, repaint, stamp and
/// read it, with the shift of a cascade's cells (SceneFieldStages.Shift.cs), a part the device
/// keeps (<see cref="GraphicsDevice.Part{T}"/>) and lets go with itself.
/// </summary>
internal sealed unsafe partial class SceneFieldStages(GraphicsDevice device) : IDisposable
{
    /// <summary>The device's field stages, made the first time they are asked for.</summary>
    internal static SceneFieldStages Of(GraphicsDevice device) => device.Part(static device => new SceneFieldStages(device));

    private const int SplatStage = 0, ResolveStage = 1, StampStage = 2;
    private readonly ComputeStage[] _fieldStages = new ComputeStage[3];

    /// <summary>What <c>field_splat.slang</c> is pushed.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SplatPush
    {
        public Vector4 OriginAndCell;
        public uint Size, Instances, Triangles, Band;
        public uint GroupsX, Paint, KeptFrom, Cascade;
        // The first and the last cell along each axis a triangle may write, w unused.
        public uint FirstX, FirstY, FirstZ, FirstW, LastX, LastY, LastZ, LastW;

        // Every cell of a cascade of `size` cells a side, or those of `cells` and a cell around
        // them.
        public void Clip(uint size, SceneFieldPlan.CellBox? cells)
        {
            var top = (int)size - 1;
            (FirstX, FirstY, FirstZ, LastX, LastY, LastZ) = cells is { } c
                ? ((uint)Math.Max(c.X0 - 1, 0), (uint)Math.Max(c.Y0 - 1, 0), (uint)Math.Max(c.Z0 - 1, 0),
                    (uint)Math.Min(c.X1 + 1, top), (uint)Math.Min(c.Y1 + 1, top), (uint)Math.Min(c.Z1 + 1, top))
                : (0u, 0u, 0u, (uint)top, (uint)top, (uint)top);
        }
    }

    /// <summary>Whether the field's shaders have been given, so a field can be built.</summary>
    public bool CanBuildSceneField => _fieldSpirv is not null;

    // The field's kernels as InitializeSceneField was given them, made into pipelines the first
    // time a frame builds the field, so an app that never builds one compiles none of them.
    private byte[][]? _fieldSpirv;

    private ComputeStage[] FieldStages
    {
        get
        {
            if (_fieldStages[StampStage].Pipeline.Handle != 0 || _fieldSpirv is not { } spirv) return _fieldStages;
            _fieldStages[SplatStage] = device.MakeComputeStage(spirv[0], [VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
                VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
                VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer,
                VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer], (uint)sizeof(SplatPush));
            _fieldStages[ResolveStage] = device.MakeComputeStage(spirv[1], [VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage,
                VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage,
                VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer,
                VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage,
                VkDescriptorType.StorageBuffer, VkDescriptorType.StorageImage, VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer], 64);
            _fieldStages[StampStage] = device.MakeComputeStage(spirv[2], [VkDescriptorType.StorageBuffer, VkDescriptorType.StorageBuffer,
                VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.UniformBuffer, VkDescriptorType.StorageImage,
                VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.StorageImage, VkDescriptorType.StorageImage,
                VkDescriptorType.StorageImage], 16);
            return _fieldStages;
        }
    }

    /// <summary>
    /// The distance a cell of a cleared field holds, which reads as nothing near, in world units,
    /// past any band a field is built with.
    /// </summary>
    public const float FarFieldDistance = 10000;

    /// <summary>Makes the field's pipelines from <c>field_splat.slang</c>,
    /// <c>field_resolve.slang</c> and <c>field_stamp.slang</c>, once.</summary>
    public void InitializeSceneField(ReadOnlySpan<byte> splat, ReadOnlySpan<byte> resolve, ReadOnlySpan<byte> stamp)
    {
        if (!device.IsInitialized || CanBuildSceneField) return;
        _fieldSpirv = [splat.ToArray(), resolve.ToArray(), stamp.ToArray()];
    }

    /// <summary>
    /// Makes a field of <paramref name="cascades"/> cascades of <paramref name="resolution"/>
    /// cells a side, every cell far from anything and the info saying the field is off until a
    /// frame writes it.
    /// </summary>
    public GpuSceneField CreateSceneField(int cascades, int resolution)
    {
        var size = (uint)Math.Max(1, resolution);
        var depth = size * (uint)Math.Max(1, cascades);
        // The distances in the first channel, and in the other three the plane of a double-sided
        // face whose inside is a cell's nearest point (field_resolve.slang).
        var (still, stillMemory, stillView) = FieldImage(size, depth, VkFormat.R16G16B16A16Sfloat);
        var (stillPaint, stillPaintMemory, stillPaintView) = FieldImage(size, depth, VkFormat.R8G8B8A8Unorm);
        var (field, fieldMemory, fieldView) = FieldImage(size, depth, VkFormat.R16G16B16A16Sfloat);
        var (albedoImage, albedoMemory, albedoView) = FieldImage(size, depth, VkFormat.R8G8B8A8Unorm);
        var (glowImage, glowMemory, glowView) = FieldImage(size, depth, VkFormat.R16G16B16A16Sfloat);
        var (stillGlow, stillGlowMemory, stillGlowView) = FieldImage(size, depth, VkFormat.R16G16B16A16Sfloat);
        var (facesImage, facesMemory, facesView) = FieldImage(size, depth, VkFormat.R32Uint);
        var (stillFaces, stillFacesMemory, stillFacesView) = FieldImage(size, depth, VkFormat.R32Uint);
        // A second plane where two double-sided faces lie as near a cell, as where two walls cross.
        var (secondImage, secondMemory, secondView) = FieldImage(size, depth, VkFormat.R16G16B16A16Sfloat);
        var info = device.CreateBuffer(new BufferDesc(GpuSceneField.InfoBytes, BufferUsage.Uniform | BufferUsage.TransferDst));
        var cells = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 4, BufferUsage.Storage | BufferUsage.TransferDst | BufferUsage.TransferSrc));
        var albedo = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 4, BufferUsage.Storage | BufferUsage.TransferDst));
        var glow = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 8, BufferUsage.Storage | BufferUsage.TransferDst));
        var behind = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 4, BufferUsage.Storage | BufferUsage.TransferDst));
        var second = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 4, BufferUsage.Storage | BufferUsage.TransferDst));
        var gloss = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 4, BufferUsage.Storage | BufferUsage.TransferDst));
        var sheetWays = device.CreateBuffer(new BufferDesc((ulong)size * size * size * 4, BufferUsage.Storage | BufferUsage.TransferDst));

        // The distances cleared to far and the colors to none, the still images left in the general
        // layout and the ones the passes read ready to be sampled, and the info zeroed, which
        // reads as no cascade.
        var cmd = device.BeginSingleTimeCommands();
        var whole = ColorLevels(0, 1);
        VkImage[] read = [field, albedoImage, glowImage, facesImage, secondImage];
        VkImage[] kept = [still, stillPaint, stillFaces, stillGlow];
        device.PipelineBarrier(cmd, [
            .. kept.Select(image => ImageBarrier(image, ColorLevels(0, 1), VkImageLayout.Undefined, VkImageLayout.General, VkPipelineStageFlags2.None,
                VkAccessFlags2.None, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite)),
            .. read.Select(image => ImageBarrier(image, ColorLevels(0, 1), VkImageLayout.Undefined, VkImageLayout.General, VkPipelineStageFlags2.None, VkAccessFlags2.None,
                VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite)),
        ]);
        // Far from every surface, and no plane of a double-sided face in the other three channels.
        var far = new VkClearColorValue(FarFieldDistance, 0f, 0f, 0f);
        var none = new VkClearColorValue(0f, 0f, 0f, 0f);
        device.Api.vkCmdClearColorImage(cmd, still, VkImageLayout.General, &far, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, field, VkImageLayout.General, &far, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, albedoImage, VkImageLayout.General, &none, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, stillPaint, VkImageLayout.General, &none, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, glowImage, VkImageLayout.General, &none, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, stillGlow, VkImageLayout.General, &none, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, secondImage, VkImageLayout.General, &none, 1, &whole);
        var noFace = new VkClearColorValue(0u, 0u, 0u, 0u);
        device.Api.vkCmdClearColorImage(cmd, facesImage, VkImageLayout.General, &noFace, 1, &whole);
        device.Api.vkCmdClearColorImage(cmd, stillFaces, VkImageLayout.General, &noFace, 1, &whole);
        device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)info).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
        device.PipelineBarrier(cmd, [
            .. kept.Select(image => ImageBarrier(image, ColorLevels(0, 1), VkImageLayout.General, VkImageLayout.General, VkPipelineStageFlags2.Transfer,
                VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite)),
            .. read.Select(image => ImageBarrier(image, ColorLevels(0, 1), VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderRead)),
        ], new VkMemoryBarrier2
        {
            srcStageMask = VkPipelineStageFlags2.Transfer,
            srcAccessMask = VkAccessFlags2.TransferWrite,
            dstStageMask = VkPipelineStageFlags2.AllCommands,
            dstAccessMask = VkAccessFlags2.UniformRead,
        });
        device.EndSingleTimeCommands(cmd);

        var owner = new VulkanImage(device, field, fieldMemory,
            new ImageDesc(new Extent2D(size, depth), ImageFormat.Undefined, ImageUsage.Sampled | ImageUsage.Storage));
        var sampler = device.CreateSampler(new SamplerDesc(SamplerFilter.Linear, SamplerFilter.Linear,
            SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge));
        device.Name(owner, "Scene distance field");
        var albedoOwner = new VulkanImage(device, albedoImage, albedoMemory,
            new ImageDesc(new Extent2D(size, depth), ImageFormat.R8G8B8A8_UNorm, ImageUsage.Sampled | ImageUsage.Storage));
        var glowOwner = new VulkanImage(device, glowImage, glowMemory,
            new ImageDesc(new Extent2D(size, depth), ImageFormat.R16G16B16A16_Float, ImageUsage.Sampled | ImageUsage.Storage));
        var facesOwner = new VulkanImage(device, facesImage, facesMemory,
            new ImageDesc(new Extent2D(size, depth), ImageFormat.Undefined, ImageUsage.Sampled | ImageUsage.Storage));
        device.Name(albedoOwner, "Scene distance field colors");
        device.Name(glowOwner, "Scene distance field emission");
        device.Name(facesOwner, "Scene distance field faces");
        var secondOwner = new VulkanImage(device, secondImage, secondMemory,
            new ImageDesc(new Extent2D(size, depth), ImageFormat.R16G16B16A16_Float, ImageUsage.Sampled | ImageUsage.Storage));
        device.Name(secondOwner, "Scene distance field second planes");
        return new GpuSceneField(cascades, (int)size, new VulkanImageView(device, owner, fieldView), sampler, info, cells,
            still, stillView, field, fieldView, () =>
            {
                sampler.Dispose();
                cells.Dispose();
                albedo.Dispose();
                glow.Dispose();
                behind.Dispose();
                second.Dispose();
                gloss.Dispose();
                sheetWays.Dispose();
                info.Dispose();
                device.Api.vkDestroyImageView(secondView);
                secondOwner.Dispose();
                device.Api.vkDestroyImageView(fieldView);
                owner.Dispose();
                device.Api.vkDestroyImageView(albedoView);
                albedoOwner.Dispose();
                device.Api.vkDestroyImageView(glowView);
                glowOwner.Dispose();
                device.Api.vkDestroyImageView(facesView);
                facesOwner.Dispose();
                device.Api.vkDestroyImageView(stillFacesView);
                DeviceObjects.Gone(DeviceObjects.Kind.Image);
                device.Api.vkDestroyImage(stillFaces);
                DeviceObjects.Gone(DeviceObjects.Kind.Memory);
                device.Api.vkFreeMemory(stillFacesMemory);
                device.Api.vkDestroyImageView(stillView);
                DeviceObjects.Gone(DeviceObjects.Kind.Image);
                device.Api.vkDestroyImage(still);
                DeviceObjects.Gone(DeviceObjects.Kind.Memory);
                device.Api.vkFreeMemory(stillMemory);
                device.Api.vkDestroyImageView(stillPaintView);
                DeviceObjects.Gone(DeviceObjects.Kind.Image);
                device.Api.vkDestroyImage(stillPaint);
                DeviceObjects.Gone(DeviceObjects.Kind.Memory);
                device.Api.vkFreeMemory(stillPaintMemory);
                device.Api.vkDestroyImageView(stillGlowView);
                DeviceObjects.Gone(DeviceObjects.Kind.Image);
                device.Api.vkDestroyImage(stillGlow);
                DeviceObjects.Gone(DeviceObjects.Kind.Memory);
                device.Api.vkFreeMemory(stillGlowMemory);
            }, albedo, glow, albedoImage, new VulkanImageView(device, albedoOwner, albedoView), glowImage, new VulkanImageView(device, glowOwner, glowView), behind,
            stillPaint, stillPaintView, facesImage, new VulkanImageView(device, facesOwner, facesView), stillFaces, stillFacesView)
        {
            Second = second,
            Gloss = gloss,
            SheetWays = sheetWays,
            SecondImage = secondImage,
            SecondView = new VulkanImageView(device, secondOwner, secondView),
            StillGlow = stillGlow,
            StillGlowView = stillGlowView,
        };
    }

    // A 3D image a compute shader writes and a pass samples, of half floats unless another format
    // is given, with its view.
    private (VkImage Image, VkDeviceMemory Memory, VkImageView View) FieldImage(uint size, uint depth, VkFormat format = VkFormat.R16Sfloat)
    {
        var info = new VkImageCreateInfo
        {
            imageType = VkImageType.Image3D,
            format = format,
            extent = new VkExtent3D(size, size, depth),
            mipLevels = 1,
            arrayLayers = 1,
            samples = VkSampleCountFlags.Count1,
            tiling = VkImageTiling.Optimal,
            usage = VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage | VkImageUsageFlags.TransferSrc | VkImageUsageFlags.TransferDst,
            sharingMode = VkSharingMode.Exclusive,
            initialLayout = VkImageLayout.Undefined,
        };
        device.Api.vkCreateImage(&info, null, out VkImage image).CheckResult();
        DeviceObjects.Made(DeviceObjects.Kind.Image);
        device.Api.vkGetImageMemoryRequirements(image, out VkMemoryRequirements requirements);
        var allocation = new VkMemoryAllocateInfo
        {
            allocationSize = requirements.size,
            memoryTypeIndex = device.FindMemoryType(requirements.memoryTypeBits, VkMemoryPropertyFlags.DeviceLocal),
        };
        device.Api.vkAllocateMemory(&allocation, null, out VkDeviceMemory memory).CheckResult();
        DeviceObjects.Made(DeviceObjects.Kind.Memory);
        device.Api.vkBindImageMemory(image, memory, 0).CheckResult();
        var viewInfo = new VkImageViewCreateInfo
        {
            image = image,
            viewType = VkImageViewType.Image3D,
            format = format,
            components = VkComponentMapping.Rgba,
            subresourceRange = ColorLevels(0, 1),
        };
        device.Api.vkCreateImageView(&viewInfo, null, out VkImageView view).CheckResult();
        return (image, memory, view);
    }

    /// <summary>
    /// Records the writing of <paramref name="info"/> into the field's uniform buffer, after the
    /// passes of the frames before have read it and before this frame's do.
    /// </summary>
    public void RecordSceneFieldInfo(ICommandBuffer commandBuffer, GpuSceneField field, ReadOnlySpan<byte> info)
    {
        if (commandBuffer is not VulkanCommandBuffer vkCmd) return;
        var cmd = vkCmd.Handle;
        var readers = VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader;
        device.MemoryBarrier(cmd, readers, VkAccessFlags2.UniformRead, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        // The update's size is whole words, which the info is.
        var bytes = info[..(Math.Min(info.Length, GpuSceneField.InfoBytes) & ~3)];
        fixed (byte* data = bytes)
            device.Api.vkCmdUpdateBuffer(cmd, ((VulkanBuffer)field.Info).Buffer, 0, (ulong)bytes.Length, data);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, readers, VkAccessFlags2.UniformRead);
    }

    /// <summary>
    /// Records the field the passes read going to the general layout for the frame's builds and
    /// stamps to write, after the frames before have sampled it.
    /// </summary>
    public void RecordSceneFieldOpen(ICommandBuffer commandBuffer, GpuSceneField field)
    {
        if (commandBuffer is not VulkanCommandBuffer vkCmd) return;
        device.PipelineBarrier(vkCmd.Handle, [.. new[] { field.Field, field.AlbedoImage, field.GlowImage, field.FacesImage, field.SecondImage }.Select(image => ImageBarrier(image, ColorLevels(0, 1),
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite))]);
    }

    /// <summary>Records the field the passes read going back to be sampled, once the frame's builds
    /// and stamps have written it.</summary>
    public void RecordSceneFieldClose(ICommandBuffer commandBuffer, GpuSceneField field)
    {
        if (commandBuffer is not VulkanCommandBuffer vkCmd) return;
        device.PipelineBarrier(vkCmd.Handle, [.. new[] { field.Field, field.AlbedoImage, field.GlowImage, field.FacesImage, field.SecondImage }.Select(image => ImageBarrier(image, ColorLevels(0, 1),
            VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.VertexShader | VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead))]);
    }

    /// <summary>
    /// Records, between <see cref="RecordSceneFieldOpen"/> and <see cref="RecordSceneFieldClose"/>,
    /// the building of cascade <paramref name="cascade"/> from the triangles of
    /// <paramref name="instanceCount"/> instances, <paramref name="triangleCount"/> triangles in
    /// all, its corner at <paramref name="origin"/> and its cells <paramref name="cell"/> wide,
    /// exact within <paramref name="band"/> cells of a surface.
    /// </summary>
    /// <param name="commandBuffer">The frame's commands.</param>
    /// <param name="field">The field.</param>
    /// <param name="corners">Every triangle the instances use, three float4 corners each in its
    /// mesh's own space.</param>
    /// <param name="instances">The instances, as <c>field_splat.slang</c>'s
    /// <c>FieldInstance</c>.</param>
    /// <param name="instanceCount">How many instances.</param>
    /// <param name="triangleCount">How many triangles they have in all.</param>
    /// <param name="cascade">The cascade built.</param>
    /// <param name="origin">The cascade's corner, in the numbers the instances' rows place their
    /// meshes in, nothing where the rows take a place against the corner.</param>
    /// <param name="cell">The width of its cells.</param>
    /// <param name="band">How many cells from a surface the distances are exact.</param>
    /// <param name="thinGlow">Whether an instance is emissive and thinner than a cell, whose light
    /// the cells near it are lent.</param>
    /// <param name="first">Whether this is the build's first part, which clears the cascade's words
    /// before it splats.</param>
    /// <param name="last">Whether this is the build's last part, which turns the words into the
    /// cascade's distances after it splats.</param>
    /// <param name="lend">
    /// Whether the build lends the cells the light of emitters thinner than a cell, which its first
    /// part clears and its last reads, <paramref name="thinGlow"/> for a build in one part.
    /// </param>
    /// <param name="sheet">
    /// How far either side of its middle a wall thinner than a cell is held, or 0 for half a cell,
    /// which the far cascade's build keeps to half the last counted cascade's cell. A double-sided
    /// face is held by its plane in the cells it is nearest (<c>sheetOf</c>, the
    /// RadianceCascades module's).
    /// </param>
    /// <param name="cells">
    /// The cells the build turns into distances, or null for the whole cascade. Its triangles write
    /// those cells and a cell around them alone, which the distance of a cell is read beside, so
    /// the instances given are every still mesh within the band of those, and the rest of the
    /// cascade stays as it was built.
    /// </param>
    /// <param name="shiftAxis">
    /// The axis the last part moves the cascade along, 0 for x, 1 for y and 2 for z.
    /// </param>
    /// <param name="shiftCells">
    /// How many of its cells the last part moves the cascade by before it turns
    /// <paramref name="cells"/>, the slab that move brings in, into distances, or 0 for none.
    /// </param>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    /// <remarks>
    /// A build of more triangles than a frame splats is recorded in parts over frames, the
    /// cascade's words kept from one part to the next, each part painting where its triangles are
    /// nearest as the words stand, and a later part nearer paints over it, so the parts leave the
    /// cascade as one build of all the triangles would.
    /// </remarks>
    public IDisposable RecordSceneFieldBuild(ICommandBuffer commandBuffer, GpuSceneField field, IBuffer corners, IBuffer instances,
        int instanceCount, int triangleCount, int cascade, Vector3 origin, float cell, int band, bool thinGlow = false,
        bool first = true, bool last = true, bool? lend = null, float sheet = 0, SceneFieldPlan.CellBox? cells = null,
        int shiftAxis = -1, int shiftCells = 0)
    {
        var lent = lend ?? thinGlow;
        var splats = instanceCount > 0 && triangleCount > 0;
        var run = new FieldRun(this, device, commandBuffer, (splats, last) switch
        {
            (true, true) => [SplatStage, ResolveStage],
            (true, false) => [SplatStage],
            (false, true) => [ResolveStage],
            _ => [],
        });
        var cmd = run.Commands;
        var words = ((VulkanBuffer)field.Cells).Buffer;
        var size = (uint)field.Resolution;
        var kept = (ulong)size * size * size * 4;
        field.KeptCells ??= device.CreateBuffer(new BufferDesc(kept * (ulong)field.Cascades, BufferUsage.Storage | BufferUsage.TransferDst | BufferUsage.TransferSrc));

        if (first)
        {
            // The words of the build before are read by its resolve before this fills them, and the
            // fill is seen by the splat.
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
            // The code of a cell no triangle comes within the band of, the band's distance in
            // front, in 1024ths of a cell above the bits that say whether a double-sided triangle's
            // nearest point lies on its rim, whether its triangle is double-sided and whether the
            // cell is in front, and eight bits of its face's way.
            device.Api.vkCmdFillBuffer(cmd, words, 0, Vulkan.VK_WHOLE_SIZE, ((uint)band * 1024 << 19) | 1 << 16);
            // No second face as near as the nearest, until the painting pass finds one.
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.Second).Buffer, 0, Vulkan.VK_WHOLE_SIZE, uint.MaxValue);
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.Albedo).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.Gloss).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
            // No sheet's way kept, until the painting pass keeps one (EmptySheetWay).
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.SheetWays).Buffer, 0, Vulkan.VK_WHOLE_SIZE, uint.MaxValue);
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.Glow).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.Behind).Buffer, 0, Vulkan.VK_WHOLE_SIZE, uint.MaxValue);
            // The emitters' light cleared, and later read, where a build lends it alone, since
            // clearing and reading it adds to every cascade's build.
            if (lent)
            {
                field.Emitted ??= device.CreateBuffer(new BufferDesc((ulong)size * size * size * 24, BufferUsage.Storage | BufferUsage.TransferDst));
                device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)field.Emitted).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
            }
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite,
                VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        }
        else
            // The part before's splat and paint are seen by this one's, a frame or more later.
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);

        if (splats)
        {
            var splat = run.Set(SplatStage);
            run.Buffer(splat, 0, VkDescriptorType.StorageBuffer, corners);
            run.Buffer(splat, 1, VkDescriptorType.StorageBuffer, instances);
            run.Buffer(splat, 2, VkDescriptorType.StorageBuffer, field.Cells);
            run.Buffer(splat, 3, VkDescriptorType.StorageBuffer, field.Albedo);
            run.Buffer(splat, 4, VkDescriptorType.StorageBuffer, field.Glow);
            run.Buffer(splat, 5, VkDescriptorType.StorageBuffer, field.Behind);
            // A build with no such emitter reads none of it, and binds another buffer in its place.
            run.Buffer(splat, 6, VkDescriptorType.StorageBuffer, field.Emitted ?? field.Behind);
            run.Image(splat, 7, field.StillPaintView);
            run.Image(splat, 8, ((VulkanImageView)field.AlbedoView).View);
            run.Buffer(splat, 9, VkDescriptorType.StorageBuffer, field.Second);
            run.Buffer(splat, 10, VkDescriptorType.StorageBuffer, field.Gloss);
            run.Buffer(splat, 11, VkDescriptorType.StorageBuffer, field.SheetWays);
            var groupsX = (uint)Math.Min(triangleCount, 65535);
            var push = new SplatPush
            {
                OriginAndCell = new Vector4(origin, cell),
                Size = size,
                Instances = (uint)instanceCount,
                Triangles = (uint)triangleCount,
                Band = (uint)band,
                GroupsX = groupsX,
            };
            push.Clip(size, cells);
            var groupsY = ((uint)triangleCount + groupsX - 1) / groupsX;
            run.Dispatch(SplatStage, splat, MemoryMarshal.AsBytes(new ReadOnlySpan<SplatPush>(in push)), groupsX, groupsY, 1);
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead);
            // The same triangles again, each painting the cells whose least word is its own, and
            // once more, an emitter thinner than a cell lending its light to the cells near it.
            push.Paint = 1;
            run.Dispatch(SplatStage, splat, MemoryMarshal.AsBytes(new ReadOnlySpan<SplatPush>(in push)), groupsX, groupsY, 1);
            if (thinGlow)
            {
                push.Paint = 2;
                run.Dispatch(SplatStage, splat, MemoryMarshal.AsBytes(new ReadOnlySpan<SplatPush>(in push)), groupsX, groupsY, 1);
            }
            device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead);
        }

        // The last part turns the cells' codes into the cascade's distances, and keeps them for a
        // mesh painted again in a later frame, since the next build fills these with its own. A
        // shift moves the cells its cascade keeps first, which leaves the slab's codes as splatted.
        if (last)
        {
            RecordSceneFieldShift(commandBuffer, field, cascade, shiftAxis, shiftCells);
            Resolve(run, field, cascade, cell, band, lent, sheet, cells);
        }
        return run;
    }

    // Turns the words of a build of cascade `cascade` into its distances over `cells`, or the whole
    // cascade, keeping each cell's word, and makes them seen by what reads them after.
    private void Resolve(FieldRun run, GpuSceneField field, int cascade, float cell, int band, bool lent, float sheet, SceneFieldPlan.CellBox? cells)
    {
        var size = (uint)field.Resolution;
        var resolve = run.Set(ResolveStage);
        run.Buffer(resolve, 0, VkDescriptorType.StorageBuffer, field.Cells);
        run.Image(resolve, 1, field.StillView);
        run.Image(resolve, 2, field.FieldView);
        run.Buffer(resolve, 3, VkDescriptorType.StorageBuffer, field.Albedo);
        run.Buffer(resolve, 4, VkDescriptorType.StorageBuffer, field.Glow);
        run.Image(resolve, 5, ((VulkanImageView)field.AlbedoView).View);
        run.Image(resolve, 6, ((VulkanImageView)field.GlowView).View);
        run.Buffer(resolve, 7, VkDescriptorType.StorageBuffer, field.Behind);
        run.Image(resolve, 8, field.StillPaintView);
        run.Buffer(resolve, 9, VkDescriptorType.StorageBuffer, field.Emitted ?? field.Behind);
        run.Image(resolve, 10, ((VulkanImageView)field.FacesView).View);
        run.Image(resolve, 11, field.StillFacesView);
        run.Buffer(resolve, 12, VkDescriptorType.StorageBuffer, field.Second);
        run.Image(resolve, 13, ((VulkanImageView)field.SecondView).View);
        run.Buffer(resolve, 14, VkDescriptorType.StorageBuffer, field.KeptCells!);
        run.Image(resolve, 15, field.StillGlowView);
        run.Buffer(resolve, 16, VkDescriptorType.StorageBuffer, field.Gloss);
        run.Buffer(resolve, 17, VkDescriptorType.StorageBuffer, field.SheetWays);
        var (from, to) = cells is { } c
            ? (new Vector4(c.X0, c.Y0, c.Z0, 0), new Vector4(c.X1, c.Y1, c.Z1, 0))
            : (Vector4.Zero, new Vector4(size - 1, size - 1, size - 1, 0));
        ReadOnlySpan<Vector4> push = [new Vector4(cascade, size, cell, band), new Vector4(lent ? 1 : 0, sheet > 0 ? sheet : cell * 0.5f, 0, 0), from, to];
        var extent = to - from + Vector4.One;
        run.Dispatch(ResolveStage, resolve, MemoryMarshal.AsBytes(push), ((uint)extent.X + 3) / 4, ((uint)extent.Y + 3) / 4, ((uint)extent.Z + 3) / 4);
        device.MemoryBarrier(run.Commands, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.ComputeShader | VkPipelineStageFlags2.Transfer, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite | VkAccessFlags2.TransferRead);
    }

    /// <summary>
    /// Records, between <see cref="RecordSceneFieldOpen"/> and <see cref="RecordSceneFieldClose"/>,
    /// the cells of cascade <paramref name="cascade"/> that the triangles of
    /// <paramref name="instanceCount"/> instances are nearest painted again with their colors as
    /// the corners now hold them, as the cascade's last build found them nearest, without finding
    /// their distances again, for a mesh whose colors were written in place.
    /// </summary>
    /// <param name="commandBuffer">The frame's commands.</param>
    /// <param name="field">The field, a build of whose cascade has kept its words.</param>
    /// <param name="corners">Every triangle the instances use, as <see
    /// cref="RecordSceneFieldBuild"/> takes them.</param>
    /// <param name="instances">The instances painted again, as <c>field_splat.slang</c>'s
    /// <c>FieldInstance</c>.</param>
    /// <param name="instanceCount">How many instances.</param>
    /// <param name="triangleCount">How many triangles they have in all.</param>
    /// <param name="cascade">The cascade.</param>
    /// <param name="origin">Its corner as its last build had it, in the numbers the instances' rows
    /// place their meshes in, nothing where the rows take a place against the corner.</param>
    /// <param name="cell">The width of its cells.</param>
    /// <param name="band">How many cells from a surface the distances are exact.</param>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordSceneFieldRepaint(ICommandBuffer commandBuffer, GpuSceneField field, IBuffer corners, IBuffer instances,
        int instanceCount, int triangleCount, int cascade, Vector3 origin, float cell, int band)
    {
        if (field.KeptCells is not { } kept || instanceCount <= 0 || triangleCount <= 0) return new FieldRun(this, device, commandBuffer, []);
        var run = new FieldRun(this, device, commandBuffer, [SplatStage]);
        var size = (uint)field.Resolution;
        var splat = run.Set(SplatStage);
        run.Buffer(splat, 0, VkDescriptorType.StorageBuffer, corners);
        run.Buffer(splat, 1, VkDescriptorType.StorageBuffer, instances);
        run.Buffer(splat, 2, VkDescriptorType.StorageBuffer, kept);
        run.Buffer(splat, 3, VkDescriptorType.StorageBuffer, field.Albedo);
        run.Buffer(splat, 4, VkDescriptorType.StorageBuffer, field.Glow);
        run.Buffer(splat, 5, VkDescriptorType.StorageBuffer, field.Behind);
        run.Buffer(splat, 6, VkDescriptorType.StorageBuffer, field.Emitted ?? field.Behind);
        run.Image(splat, 7, field.StillPaintView);
        run.Image(splat, 8, ((VulkanImageView)field.AlbedoView).View);
        run.Buffer(splat, 9, VkDescriptorType.StorageBuffer, field.Second);
        // Painting again keeps the gloss and the sheets' ways the build kept, though the splat's
        // layout names their buffers.
        run.Buffer(splat, 10, VkDescriptorType.StorageBuffer, field.Gloss);
        run.Buffer(splat, 11, VkDescriptorType.StorageBuffer, field.SheetWays);
        var groupsX = (uint)Math.Min(triangleCount, 65535);
        var push = new SplatPush
        {
            OriginAndCell = new Vector4(origin, cell),
            Size = size,
            Instances = (uint)instanceCount,
            Triangles = (uint)triangleCount,
            Band = (uint)band,
            GroupsX = groupsX,
            Paint = 3,
            KeptFrom = size * size * size * (uint)cascade,
            Cascade = (uint)cascade,
        };
        push.Clip(size, null);
        device.MemoryBarrier(run.Commands, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        run.Dispatch(SplatStage, splat, MemoryMarshal.AsBytes(new ReadOnlySpan<SplatPush>(in push)), groupsX, ((uint)triangleCount + groupsX - 1) / groupsX, 1);
        device.MemoryBarrier(run.Commands, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        return run;
    }

    /// <summary>
    /// Records, between <see cref="RecordSceneFieldOpen"/> and <see cref="RecordSceneFieldClose"/>
    /// and after the frame's info is written, the stamping of <paramref name="shapeCount"/> shapes
    /// into <paramref name="brickCount"/> bricks of the field the passes read, each brick's cells
    /// the least of the still field's and the shapes' and painted the color and the emission of the
    /// nearer.
    /// </summary>
    /// <param name="commandBuffer">The frame's commands.</param>
    /// <param name="field">The field.</param>
    /// <param name="bricks">The bricks, a uint4 each of the cascade and the brick's place in
    /// it.</param>
    /// <param name="brickCount">How many bricks.</param>
    /// <param name="shapes">The shapes, as the RadianceCascades module's <c>StampShape</c>, at
    /// least one even where none is stamped.</param>
    /// <param name="shapeCount">How many shapes.</param>
    /// <returns>What the recording holds, to free once no frame in flight reads it.</returns>
    public IDisposable RecordSceneFieldStamp(ICommandBuffer commandBuffer, GpuSceneField field, IBuffer bricks, int brickCount, IBuffer shapes, int shapeCount)
    {
        var run = new FieldRun(this, device, commandBuffer, [StampStage]);
        var set = run.Set(StampStage);
        run.Buffer(set, 0, VkDescriptorType.StorageBuffer, bricks);
        run.Buffer(set, 1, VkDescriptorType.StorageBuffer, shapes);
        run.Image(set, 2, field.StillView);
        run.Image(set, 3, field.FieldView);
        run.Buffer(set, 4, VkDescriptorType.UniformBuffer, field.Info);
        run.Image(set, 5, field.StillPaintView);
        run.Image(set, 6, ((VulkanImageView)field.AlbedoView).View);
        run.Image(set, 7, field.StillFacesView);
        run.Image(set, 8, ((VulkanImageView)field.FacesView).View);
        run.Image(set, 9, field.StillGlowView);
        run.Image(set, 10, ((VulkanImageView)field.GlowView).View);
        ReadOnlySpan<uint> counts = [(uint)brickCount, (uint)shapeCount, 0, 0];
        run.Dispatch(StampStage, set, MemoryMarshal.AsBytes(counts), (uint)brickCount, 1, 1);
        device.MemoryBarrier(run.Commands, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        return run;
    }

    /// <summary>
    /// The field the passes read as distances, cascade after cascade, each a z of rows of cells,
    /// read back once the frames in flight have finished, for a test of what was built.
    /// </summary>
    internal float[] ReadSceneField(GpuSceneField field)
    {
        var halves = MemoryMarshal.Cast<byte, Half>(ReadFieldImage(field, field.Field, 8));
        var distances = new float[halves.Length / 4];
        for (int i = 0; i < distances.Length; i++) distances[i] = (float)halves[i * 4];
        return distances;
    }

    /// <summary>
    /// The planes of the double-sided faces the field keeps in its cells, laid out as
    /// <see cref="ReadSceneField"/> lays the distances, three floats a cell, the face's way times
    /// two cells more than its plane's offset from the cell's middle along it, or none, the second
    /// planes kept where two faces lie as near a cell where <paramref name="second"/> is set.
    /// </summary>
    internal float[] ReadSceneFieldSheets(GpuSceneField field, bool second = false)
    {
        // The field keeps its plane after the distance, and the second planes' image from its first
        // channel.
        var halves = MemoryMarshal.Cast<byte, Half>(ReadFieldImage(field, second ? field.SecondImage : field.Field, 8));
        var (start, sheets) = (second ? 0 : 1, new float[halves.Length / 4 * 3]);
        for (int i = 0; i < halves.Length / 4; i++)
            for (int c = 0; c < 3; c++) sheets[i * 3 + c] = (float)halves[i * 4 + start + c];
        return sheets;
    }

    /// <summary>
    /// The colors of the cells' nearest surfaces, four floats a cell from 0 to 1, and their
    /// emission, four a cell, laid out as <see cref="ReadSceneField"/> lays the distances.
    /// </summary>
    internal (float[] Albedo, float[] Glow) ReadSceneFieldColors(GpuSceneField field)
    {
        var bytes = ReadFieldImage(field, field.AlbedoImage, 4);
        var albedo = new float[bytes.Length];
        for (int i = 0; i < bytes.Length; i++) albedo[i] = bytes[i] / 255f;
        var halves = MemoryMarshal.Cast<byte, Half>(ReadFieldImage(field, field.GlowImage, 8));
        var glow = new float[halves.Length];
        for (int i = 0; i < halves.Length; i++) glow[i] = (float)halves[i];
        return (albedo, glow);
    }

    // One of the images the passes read, copied out with the frames in flight finished.
    private byte[] ReadFieldImage(GpuSceneField field, VkImage image, int bytesPerCell)
    {
        var size = (uint)field.Resolution;
        var depth = size * (uint)field.Cascades;
        device.FlushUploads();
        device.Api.vkDeviceWaitIdle().CheckResult();
        var buffer = (VulkanBuffer)device.CreateBuffer(new BufferDesc((ulong)size * size * depth * (ulong)bytesPerCell, BufferUsage.TransferDst, CpuAccessMode.Read));
        try
        {
            var cmd = device.BeginSingleTimeCommands();
            var whole = ColorLevels(0, 1);
            device.PipelineBarrier(cmd, ImageBarrier(image, whole, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.TransferSrcOptimal,
                VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferRead));
            var region = new VkBufferImageCopy
            {
                imageSubresource = new VkImageSubresourceLayers(VkImageAspectFlags.Color, 0, 0, 1),
                imageExtent = new VkExtent3D(size, size, depth),
            };
            device.Api.vkCmdCopyImageToBuffer(cmd, image, VkImageLayout.TransferSrcOptimal, buffer.Buffer, 1, &region);
            device.PipelineBarrier(cmd, ImageBarrier(image, whole, VkImageLayout.TransferSrcOptimal, VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferRead, VkPipelineStageFlags2.AllCommands, VkAccessFlags2.ShaderRead));
            device.EndSingleTimeCommands(cmd);
            return device.Read(buffer).ToArray();
        }
        finally
        {
            buffer.Dispose();
        }
    }

    // One recording of the field's work, the descriptor pool its sets come from, a set of each
    // stage it is made for, freed once no frame in flight reads them.
    private sealed class FieldRun : IDisposable
    {
        private readonly SceneFieldStages _stages;
        private readonly GraphicsDevice _device;
        private readonly VkDescriptorPool _pool;

        public FieldRun(SceneFieldStages stages, GraphicsDevice device, ICommandBuffer commandBuffer, int[] used)
        {
            if (commandBuffer is not VulkanCommandBuffer vkCmd) throw new ArgumentException("Command buffer was not created by this device.", nameof(commandBuffer));
            (_stages, _device) = (stages, device);
            Commands = vkCmd.Handle;
            _pool = device.MakeDescriptorPool(used.Select(stage => (stages.FieldStages[stage].Descriptors, 1)));
        }

        public VkCommandBuffer Commands { get; }

        public VkDescriptorSet Set(int stage)
        {
            var layout = _stages.FieldStages[stage].SetLayout;
            var allocInfo = new VkDescriptorSetAllocateInfo { descriptorPool = _pool, descriptorSetCount = 1, pSetLayouts = &layout };
            VkDescriptorSet set;
            _device.Api.vkAllocateDescriptorSets(&allocInfo, &set).CheckResult();
            return set;
        }

        public void Image(VkDescriptorSet set, uint binding, VkImageView view)
        {
            var image = new VkDescriptorImageInfo { imageView = view, imageLayout = VkImageLayout.General };
            var write = new VkWriteDescriptorSet { dstSet = set, dstBinding = binding, descriptorCount = 1, descriptorType = VkDescriptorType.StorageImage, pImageInfo = &image };
            _device.Api.vkUpdateDescriptorSets(1, &write, 0, null);
        }

        public void Buffer(VkDescriptorSet set, uint binding, VkDescriptorType type, IBuffer buffer)
        {
            var vk = (VulkanBuffer)buffer;
            var info = new VkDescriptorBufferInfo { buffer = vk.Buffer, offset = 0, range = vk.Description.Size };
            var write = new VkWriteDescriptorSet { dstSet = set, dstBinding = binding, descriptorCount = 1, descriptorType = type, pBufferInfo = &info };
            _device.Api.vkUpdateDescriptorSets(1, &write, 0, null);
        }

        public void Dispatch(int stage, VkDescriptorSet set, ReadOnlySpan<byte> push, uint x, uint y, uint z)
        {
            var (pipeline, layout, _) = _stages.FieldStages[stage];
            _device.Api.vkCmdBindPipeline(Commands, VkPipelineBindPoint.Compute, pipeline);
            _device.Api.vkCmdBindDescriptorSets(Commands, VkPipelineBindPoint.Compute, layout, 0, 1, &set, 0, null);
            fixed (byte* p = push)
                _device.Api.vkCmdPushConstants(Commands, layout, VkShaderStageFlags.Compute, 0, (uint)push.Length, p);
            _device.Api.vkCmdDispatch(Commands, Math.Max(1, x), Math.Max(1, y), Math.Max(1, z));
        }

        public void Dispose() => _device.DestroyDescriptorPool(_pool);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (pipeline, layout, setLayout) in _fieldStages.Where(s => s.Pipeline.Handle != 0))
        {
            DeviceObjects.Gone(DeviceObjects.Kind.Pipeline);
            device.Api.vkDestroyPipeline(pipeline);
            device.Api.vkDestroyPipelineLayout(layout);
            device.Api.vkDestroyDescriptorSetLayout(setLayout);
        }
        Array.Clear(_fieldStages);
        _fieldSpirv = null;
        DisposeFieldShift();
        _fieldShift = null;
    }
}

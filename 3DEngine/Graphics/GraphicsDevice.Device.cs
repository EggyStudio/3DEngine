using System.Linq;
using Vortice.Vulkan;
using static Vortice.Vulkan.Vulkan;

namespace Engine;

internal sealed unsafe partial class GraphicsDevice
{
    /// <summary>Whether a compute shader can write a texture, which needs images read and written with no format named.</summary>
    public bool CanWriteImages { get; private set; }

    /// <summary>Whether a pipeline can draw triangles as points at their corners, which needs the device's fillModeNonSolid.</summary>
    public bool CanDrawPoints { get; private set; }

    /// <summary>
    /// Whether a pipeline can clamp depths onto its near and far planes rather than clip them
    /// (<see cref="GraphicsPipelineDesc.DepthClamp"/>), which every desktop driver, lavapipe and
    /// MoltenVK can.
    /// </summary>
    public bool CanClampDepth { get; private set; }

    /// <summary>
    /// Whether lines are drawn by the diamond rule OpenGL draws raylib's lines by, which needs a line
    /// rasterization extension with its bresenhamLines.
    /// </summary>
    public bool CanDrawBresenhamLines { get; private set; }

    /// <summary>Whether a sampler can mirror a texture once and clamp past it, Vulkan 1.2's feature for it being on, which raylib's <c>TEXTURE_WRAP_MIRROR_CLAMP</c> needs.</summary>
    public bool CanMirrorClamp { get; private set; }

    /// <summary>
    /// Whether a shader traces rays through acceleration structures of the scene's triangles
    /// (<c>VK_KHR_ray_query</c>), which the device turns on where the driver has it. A device that
    /// draws on its CPU leaves them off unless <see cref="RaysOnCpu"/> asks for them.
    /// </summary>
    public bool CanQueryRays { get; private set; }

    /// <summary>
    /// Whether a device made from here on that draws on its CPU traces rays from a shader too,
    /// where its driver runs the split cascades' kernels
    /// (<see cref="GraphicsAdapterInfo.FaultsSplitTrace"/>). Off by default, so the cascades' rays
    /// march the scene's field there, as on a GPU that traces none. The ray scene's tests turn it
    /// on for themselves where a build asks for it.
    /// </summary>
    internal static bool RaysOnCpu { get; set; }

    /// <summary>
    /// Whether a shader indexes an array of textures by a value that differs from one invocation to
    /// the next, Vulkan 1.2's shaderSampledImageArrayNonUniformIndexing, which the device turns on
    /// where the driver has it and the path traced reference reads each copy's textures through.
    /// </summary>
    public bool CanIndexTextures { get; private set; }

    /// <summary>
    /// Whether a pipeline can blend and mask each color attachment of its own, which needs the
    /// device's independentBlend, so a target of several images keeps those past a shader's outputs.
    /// </summary>
    public bool CanBlendEachAttachment { get; private set; }

    /// <summary>The Vulkan device extensions a device that presents must have, <c>VK_KHR_swapchain</c> alone.</summary>
    private static readonly string[] DeviceExtensions =
    {
        Utf8(VK_KHR_SWAPCHAIN_EXTENSION_NAME)
    };

    private bool HasDeviceExtension(string name)
    {
        _instanceApi.vkEnumerateDeviceExtensionProperties(_physicalDevice, out uint count).CheckResult();
        if (count == 0) return false;
        var properties = new VkExtensionProperties[(int)count];
        _instanceApi.vkEnumerateDeviceExtensionProperties(_physicalDevice, properties).CheckResult();
        for (int i = 0; i < (int)count; i++)
            fixed (byte* namePtr = properties[i].extensionName)
                if (System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)namePtr) == name) return true;
        return false;
    }

    /// <summary>Creates the Vulkan logical device and retrieves the graphics and present queues.</summary>
    private partial void CreateLogicalDevice()
    {
        Logger.Debug("Setting up device queue create infos...");
        float priority = 1.0f;
        var families = UniqueQueueFamilies().ToArray();
        Logger.Debug($"Unique queue families: [{string.Join(", ", families)}]");

        VkDeviceQueueCreateInfo* queueInfos = stackalloc VkDeviceQueueCreateInfo[families.Length];
        for (int i = 0; i < families.Length; i++)
        {
            queueInfos[i] = new VkDeviceQueueCreateInfo
            {
                queueFamilyIndex = families[i],
                queueCount = 1,
                pQueuePriorities = &priority
            };
        }

        // Drawing offscreen presents nothing, so it needs no swapchain extension. A device of the
        // portability subset, as MoltenVK is, must have the subset enabled to be used at all.
        var extensionNames = (_offscreen ? [] : DeviceExtensions).ToList();
        var subset = Utf8(VK_KHR_PORTABILITY_SUBSET_EXTENSION_NAME);
        if (HasDeviceExtension(subset)) extensionNames.Add(subset);
        // How much of its own memory the device has free, which the large allocations ask before
        // they take it (FreeDeviceMemory), where the driver says.
        var budget = Utf8(VK_EXT_MEMORY_BUDGET_EXTENSION_NAME);
        _knowsMemoryBudget = HasDeviceExtension(budget);
        if (_knowsMemoryBudget) extensionNames.Add(budget);

        // A compute shader's RWTexture2D carries no format of its own, as Slang writes it, which
        // these let it read and write, on every desktop driver that has them.
        _instanceApi.vkGetPhysicalDeviceFeatures(_physicalDevice, out var supported);
        CanWriteImages = supported.shaderStorageImageReadWithoutFormat && supported.shaderStorageImageWriteWithoutFormat;
        // Triangles drawn as points, as rlgl's point mode draws a model, where the driver has it.
        CanDrawPoints = supported.fillModeNonSolid;
        // Each image of a target of several masked apart, which every desktop driver and lavapipe have.
        CanBlendEachAttachment = supported.independentBlend;
        // Depths clamped rather than clipped, which a shadow map's pipelines take, on every desktop
        // driver, lavapipe and MoltenVK.
        CanClampDepth = supported.depthClamp;
        // Blocks of BC1, BC5 and BC7 sampled as they are, which every desktop driver and lavapipe have.
        CanSampleBlockCompressed = supported.textureCompressionBC;
        VkPhysicalDeviceFeatures features = new()
        {
            textureCompressionBC = CanSampleBlockCompressed,
            samplerAnisotropy = true,
            shaderStorageImageReadWithoutFormat = CanWriteImages,
            shaderStorageImageWriteWithoutFormat = CanWriteImages,
            fillModeNonSolid = CanDrawPoints,
            independentBlend = CanBlendEachAttachment,
            depthClamp = CanClampDepth,
        };

        // A shader reading SV_InstanceID counts from the draw's first instance, which Slang reads
        // through the draw parameters, so the capability it declares needs this on.
        // Passes begin with dynamic rendering, and barriers are synchronization2's, both core since
        // Vulkan 1.3.
        // A model drawn as points writes no point size, which maintenance5, core in Vulkan 1.4,
        // makes one pixel, as rlgl's points are. A line takes the pixels OpenGL's would, raylib's
        // being drawn by the rule its diamonds give, where the driver has Bresenham's lines, which
        // every desktop driver in use and lavapipe do. Without them a line is the driver's own.
        // The GPU's own ray tracing from a shader, where the driver has the three extensions it
        // takes, which the split cascades' rays at the top quality and the path traced references
        // are traced with. Every desktop driver with ray tracing and lavapipe since Mesa 25 have
        // them.
        var rayExtensions = new[]
        {
            Utf8(VK_KHR_ACCELERATION_STRUCTURE_EXTENSION_NAME), Utf8(VK_KHR_RAY_QUERY_EXTENSION_NAME),
            Utf8(VK_KHR_DEFERRED_HOST_OPERATIONS_EXTENSION_NAME),
        };
        var rayQuery = new VkPhysicalDeviceRayQueryFeaturesKHR();
        var structures = new VkPhysicalDeviceAccelerationStructureFeaturesKHR { pNext = &rayQuery };
        var hasRayExtensions = rayExtensions.All(HasDeviceExtension);
        var vulkan14 = new VkPhysicalDeviceVulkan14Features { pNext = hasRayExtensions ? &structures : null };
        var vulkan13 = new VkPhysicalDeviceVulkan13Features { pNext = &vulkan14 };
        var vulkan12 = new VkPhysicalDeviceVulkan12Features { pNext = &vulkan13 };
        var vulkan11 = new VkPhysicalDeviceVulkan11Features { pNext = &vulkan12 };
        var supported2 = new VkPhysicalDeviceFeatures2 { pNext = &vulkan11 };
        _instanceApi.vkGetPhysicalDeviceFeatures2(_physicalDevice, &supported2);
        if (!vulkan13.dynamicRendering || !vulkan13.synchronization2)
            throw new InvalidOperationException("The GPU's driver lacks Vulkan 1.3's dynamic rendering or synchronization2, which the engine draws with.");
        CanDrawBresenhamLines = vulkan14.bresenhamLines;
        // Textures the CPU writes copied into their images by the CPU, where the device has
        // Vulkan 1.4's host image copy, which 1.4 leaves optional (ChooseHostCopy).
        ChooseHostCopy(vulkan14.hostImageCopy);
        ChoosePackedPositions();
        // Rays are left off on a device that draws on its CPU unless RaysOnCpu asks for them.
        // Lavapipe of Mesa 25.2 to 26.3 crashes in a fragment shader that reads a uniform buffer in
        // a loop after a ray query (build/mesa/ray-query-fragment). The engine's ray queries stand
        // in compute shaders alone, which lavapipe of Mesa 26.3 runs.
        _instanceApi.vkGetPhysicalDeviceProperties(_physicalDevice, out var device);
        var onCpu = device.deviceType == VkPhysicalDeviceType.Cpu;
        // No samples along a slant on a device that draws on its CPU, since lavapipe's sixteen blur
        // a texture drawn at its own size, which a GPU's leave whole.
        _maxAnisotropy = onCpu ? 1 : Math.Max(1, device.limits.maxSamplerAnisotropy);
        _samplerLimit = Math.Max(1, device.limits.maxSamplerAllocationCount);
        CanQueryRays = hasRayExtensions && structures.accelerationStructure && rayQuery.rayQuery && vulkan12.bufferDeviceAddress
            && (!onCpu || RaysOnCpu && !_adapterInfo.FaultsSplitTrace);
        if (CanQueryRays) extensionNames.AddRange(rayExtensions);
        var enabledRayQuery = new VkPhysicalDeviceRayQueryFeaturesKHR { rayQuery = true };
        var enabledStructures = new VkPhysicalDeviceAccelerationStructureFeaturesKHR { accelerationStructure = true, pNext = &enabledRayQuery };
        var enabled14 = new VkPhysicalDeviceVulkan14Features
        {
            pNext = CanQueryRays ? &enabledStructures : null,
            maintenance5 = vulkan14.maintenance5,
            bresenhamLines = CanDrawBresenhamLines,
            hostImageCopy = CopiesOnHost,
        };
        var enabled13 = new VkPhysicalDeviceVulkan13Features
        {
            pNext = &enabled14,
            dynamicRendering = true,
            synchronization2 = true,
        };
        CanMirrorClamp = vulkan12.samplerMirrorClampToEdge;
        CanIndexTextures = vulkan12.shaderSampledImageArrayNonUniformIndexing;
        var enabled12 = new VkPhysicalDeviceVulkan12Features
        {
            pNext = &enabled13,
            samplerMirrorClampToEdge = CanMirrorClamp,
            bufferDeviceAddress = CanQueryRays,
            shaderSampledImageArrayNonUniformIndexing = CanIndexTextures,
        };
        var enabled11 = new VkPhysicalDeviceVulkan11Features { pNext = &enabled12, shaderDrawParameters = vulkan11.shaderDrawParameters };

        Logger.Debug($"Enabling device extensions: {string.Join(", ", extensionNames)}");
        Logger.Info(CanQueryRays ? "Ray queries: on"
            : hasRayExtensions && onCpu ? "Ray queries: off on a device that draws on its CPU, since lavapipe of Mesa 25.2 to 26.3 crashes in a fragment shader that reads a uniform buffer in a loop after one"
            : "Ray queries: off, the driver lacks them");
        using var deviceExts = new VkStringArray(extensionNames);
        VkDeviceCreateInfo createInfo = new()
        {
            pNext = &enabled11,
            queueCreateInfoCount = (uint)families.Length,
            pQueueCreateInfos = queueInfos,
            enabledExtensionCount = deviceExts.Length,
            ppEnabledExtensionNames = deviceExts,
            pEnabledFeatures = &features
        };

        // No device layers, since Vulkan ignores them from 1.0.13 on and the instance's layers cover
        // the device.

        Logger.Debug("Calling vkCreateDevice...");
        _instanceApi.vkCreateDevice(_physicalDevice, &createInfo, null, out _device).CheckResult();
        DeviceObjects.Made(DeviceObjects.Kind.Device);
        Logger.Debug($"VkDevice created (handle=0x{_device.Handle:X}).");

        // Made directly for the same reason as the instance's table, since GetApi's cache outlives the device.
        _deviceApi = new VkDeviceApi(_instanceApi, _device);
        var (samplers, images) = StageLimits;
        Logger.Info($"A shader stage may read {samplers} samplers and {images} images.");
        Logger.Info($"A compute group may share {device.limits.maxComputeSharedMemorySize} bytes of memory.");

        Logger.Debug("Retrieving graphics and present device queues...");
        _deviceApi.vkGetDeviceQueue(_graphicsQueueFamily, 0, out _graphicsQueue);
        _deviceApi.vkGetDeviceQueue(_presentQueueFamily, 0, out _presentQueue);
        Logger.Debug($"Queues retrieved, graphics=family {_graphicsQueueFamily}, present=family {_presentQueueFamily}");
    }

    /// <summary>Destroys the Vulkan logical device.</summary>
    private partial void DestroyLogicalDevice()
    {
        if (_device.Handle != 0)
        {
            Logger.Debug("Destroying VkDevice...");
            _deviceApi.vkDestroyDevice();
            DeviceObjects.Gone(DeviceObjects.Kind.Device);
            _device = default;
            Logger.Debug("VkDevice destroyed.");
        }
    }

    /// <summary>Yields the deduplicated graphics and present queue family indices.</summary>
    private IEnumerable<uint> UniqueQueueFamilies()
    {
        if (_graphicsQueueFamily == _presentQueueFamily)
        {
            yield return _graphicsQueueFamily;
        }
        else
        {
            yield return _graphicsQueueFamily;
            yield return _presentQueueFamily;
        }
    }
}

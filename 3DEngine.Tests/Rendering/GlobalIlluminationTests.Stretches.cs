using System.Numerics;
using System.Runtime.InteropServices;
using FluentAssertions;
using Vortice.Vulkan;
using static Engine.E3D;
using static Engine.GraphicsDevice;

namespace Engine.Tests.Rendering;

// A ray traced in stretches through the window's meshes, as each cascade traces its own part of
// one, and a face that lies right where two of them meet.
public sealed partial class GlobalIlluminationTests
{
    // Rays from places about the eye to places on the front of the slab, each traced whole to find
    // how far the slab lies along it, then in two stretches that meet there, and a float's step or
    // two before it and past it. A ray that meets the slab in neither stretch is counted at that
    // step. A stretch begun a hundredth of a unit past the slab's front goes on to its back, which
    // lies a fifth of a unit behind.
    private const string StretchKernel = """
        import meshrays;

        struct Push { float4 from; float4 slab; };
        [[vk::push_constant]] Push push;
        [[vk::binding(0, 0)]] RWStructuredBuffer<uint> counted;

        float drawn(uint seed)
        {
            seed = (seed ^ (seed >> 16u)) * 0x45d9f3bu;
            seed = (seed ^ (seed >> 16u)) * 0x45d9f3bu;
            return float((seed ^ (seed >> 16u)) >> 8u) / 16777216.0;
        }

        float metFrom(float3 origin, float3 way, float start, float end)
        {
            float3 n, color, glow;
            float2 gloss;
            return meshHit(origin, way, start, end, n, color, gloss, glow);
        }

        [shader("compute")]
        [numthreads(64, 1, 1)]
        void computeMain(uint3 id : SV_DispatchThreadID)
        {
            uint seed = id.x * 5u + 1u;
            float3 origin = push.from.xyz + float3(drawn(seed), drawn(seed + 1u), drawn(seed + 2u)) - 0.5;
            float3 there = push.slab.xyz + float3(3.0 * drawn(seed + 3u) - 1.5, 2.0 * drawn(seed + 4u) - 1.0, 0.0);
            float3 way = normalize(there - origin);
            float whole = metFrom(origin, way, 0.0, 100.0);
            if (whole < 0.0)
                return;
            InterlockedAdd(counted[0], 1u);
            for (int step = -2; step <= 2; step++)
            {
                float meets = asfloat(uint(int(asuint(whole)) + step));
                float first = metFrom(origin, way, 0.0, meets), second = metFrom(origin, way, meets, 100.0);
                if (first < 0.0 && (second < 0.0 || second > whole + 0.1))
                    InterlockedAdd(counted[uint(3 + step)], 1u);
            }
            if (metFrom(origin, way, whole + 0.01, 100.0) > whole + 0.1)
                InterlockedAdd(counted[6], 1u);
        }
        """;

    [NeedsRayQueryFact]
    [Trait("Category", "Render")]
    public void A_Face_Right_Where_Two_Stretches_Of_A_Ray_Meet_Is_Met_By_One_Of_Them()
    {
        // A cascade traces its part of a ray from where the one below ends, so a wall may lie right
        // there. The two ends are rounded apart, and where neither stretch meets the wall the ray
        // goes on into what stands behind it and brings that light into the room.
        const int Rays = 65536;
        var scene = OpenRayRoom(out var mirror);
        var counted = Stretches(scene, new Vector3(0, 1.5f, 3.5f), new Vector3(0, 1.2f, -1.4f), Rays);
        output.WriteLine($"{counted[0]} of {Rays} rays meet the slab whole, and in two stretches that meet at the slab, from two steps before it to two past it, {string.Join(", ", counted[1..6])} pass it; {counted[6]} begun behind its front go on to its back");
        counted[0].Should().Be(Rays, "every ray is aimed at the slab");
        counted[1..6].Should().AllBeEquivalentTo(0u, "a face where two stretches meet is met by one of them");
        counted[6].Should().Be(Rays, "a stretch begun past a face does not meet it");
        UnloadModel(mirror);
    }

    // The kernel's counts over the scene as the last frame left it.
    private static unsafe uint[] Stretches(GpuRayScene scene, Vector3 from, Vector3 slab, int rays)
    {
        var device = (GraphicsDevice)GetApp().World.Resource<Engine.Renderer>().Context.Graphics!;
        var shaders = Path.Combine(AppContext.BaseDirectory, "source", "shaders");
        var spirv = SlangCompiler.CompileStage(StretchKernel, "stretches.slang", "computeMain", ShaderStage.Compute, null, shaders,
            SlangCompiler.CompilerPath, ["RAY_QUERY"]).Spirv;
        // The counts at 0 and the scene where meshrays.slang binds it, nothing bound between.
        var types = Enumerable.Repeat(VkDescriptorType.StorageBuffer, 21).ToArray();
        types[18] = VkDescriptorType.AccelerationStructureKHR;
        var each = Enumerable.Range(0, types.Length).Select(b => b is 0 or >= 18 ? 1u : 0u).ToArray();
        var stage = device.MakeComputeStage(spirv, types, 32, each);
        var pool = device.MakeDescriptorPool([(types, 1)]);
        using var counts = (VulkanBuffer)device.CreateBuffer(new BufferDesc(7 * sizeof(uint), BufferUsage.Storage, CpuAccessMode.ReadWrite));
        device.Map(counts).Clear();
        device.FlushUploads();
        device.Api.vkDeviceWaitIdle().CheckResult();

        var setLayout = stage.SetLayout;
        var allocation = new VkDescriptorSetAllocateInfo { descriptorPool = pool, descriptorSetCount = 1, pSetLayouts = &setLayout };
        VkDescriptorSet set;
        device.Api.vkAllocateDescriptorSets(&allocation, &set).CheckResult();
        var top = scene.Top;
        var structure = new VkWriteDescriptorSetAccelerationStructureKHR { accelerationStructureCount = 1, pAccelerationStructures = &top };
        var buffers = stackalloc VkDescriptorBufferInfo[]
        {
            new() { buffer = counts.Buffer, offset = 0, range = counts.Description.Size },
            new() { buffer = scene.Surfaces!.Buffer, offset = (ulong)scene.Slot * scene.SurfaceSlotBytes, range = scene.SurfaceSlotBytes },
            new() { buffer = scene.Corners!.Buffer, offset = 0, range = scene.Corners.Size },
        };
        var writes = stackalloc VkWriteDescriptorSet[]
        {
            new() { dstSet = set, dstBinding = 0, descriptorCount = 1, descriptorType = VkDescriptorType.StorageBuffer, pBufferInfo = &buffers[0] },
            new() { pNext = &structure, dstSet = set, dstBinding = 18, descriptorCount = 1, descriptorType = VkDescriptorType.AccelerationStructureKHR },
            new() { dstSet = set, dstBinding = 19, descriptorCount = 1, descriptorType = VkDescriptorType.StorageBuffer, pBufferInfo = &buffers[1] },
            new() { dstSet = set, dstBinding = 20, descriptorCount = 1, descriptorType = VkDescriptorType.StorageBuffer, pBufferInfo = &buffers[2] },
        };
        device.Api.vkUpdateDescriptorSets(4, writes, 0, null);

        var push = stackalloc Vector4[] { new(scene.Origin.Against(from), 0), new(scene.Origin.Against(slab), 0) };
        var cmd = device.BeginSingleTimeCommands();
        device.Api.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, stage.Pipeline);
        device.Api.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, stage.Layout, 0, 1, &set, 0, null);
        device.Api.vkCmdPushConstants(cmd, stage.Layout, VkShaderStageFlags.Compute, 0, 32, push);
        device.Api.vkCmdDispatch(cmd, (uint)rays / 64, 1, 1);
        device.EndSingleTimeCommands(cmd);
        var read = MemoryMarshal.Cast<byte, uint>(device.Read(counts)).ToArray();

        device.DestroyDescriptorPool(pool);
        device.Api.vkDestroyPipeline(stage.Pipeline);
        DeviceObjects.Gone(DeviceObjects.Kind.Pipeline);
        device.Api.vkDestroyPipelineLayout(stage.Layout);
        device.Api.vkDestroyDescriptorSetLayout(stage.SetLayout);
        return read;
    }
}

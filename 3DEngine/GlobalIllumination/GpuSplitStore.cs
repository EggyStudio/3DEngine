using System.Numerics;
using System.Runtime.InteropServices;
using RadianceCascades;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

/// <summary>
/// The RadianceCascades module's split cascades' store on the device, its uints, its rays' sums and
/// its light laid out by <see cref="Shape"/>, empty when made and kept from frame to frame, which
/// <c>gi_split.slang</c> keeps the window's probes in.
/// </summary>
internal sealed class GpuSplitStore : IDisposable
{
    private GpuSplitStore(SplitStoreShape shape, IBuffer uints, IBuffer sumsLight, IBuffer sumsRays, IBuffer light, IBuffer merged,
        IBuffer coarse, IBuffer changes) =>
        (Shape, Uints, SumsLight, SumsRays, Light, Merged, Coarse, Changes) = (shape, uints, sumsLight, sumsRays, light, merged, coarse, changes);

    /// <summary>
    /// The most boxes of changes a frame gives the store, a frame of more giving the box around
    /// those past the last but one as its last.
    /// </summary>
    public const int MostChanges = 16;

    /// <summary>
    /// The bytes of <see cref="Changes"/>, a count and the least and greatest corners of
    /// <see cref="MostChanges"/> boxes, a float4 each.
    /// </summary>
    public const int ChangesBytes = 16 + 32 * MostChanges;

    /// <summary>
    /// The least range of a storage buffer's binding Vulkan lets a device hold, which lavapipe
    /// holds, so every buffer of the store binds whole within it on any device.
    /// </summary>
    internal const ulong LeastStorageRange = 1UL << 27;

    /// <summary>
    /// The store's shape, which its passes are pushed and its buffers are laid out by.
    /// </summary>
    public SplitStoreShape Shape { get; }

    /// <summary>
    /// The store's uints, its counts, table, pools and free lists.
    /// </summary>
    public IBuffer Uints { get; }

    /// <summary>
    /// The light the frame's rays add to each probe's ways and the share of them that left the
    /// world, <see cref="SplitStoreShape.SumUints"/> uints a way, the first half of the sums the
    /// module lays out.
    /// </summary>
    public IBuffer SumsLight { get; }

    /// <summary>
    /// The share the frame's rays let through along each probe's ways, their count, the squares of
    /// the light its frames brought and the share that left the world the way's kept light holds,
    /// laid out as <see cref="SumsLight"/> is, the second half of
    /// the sums, kept apart so each half binds within <see cref="LeastStorageRange"/>.
    /// </summary>
    public IBuffer SumsRays { get; }

    /// <summary>
    /// The store's light its probes keep along their ways, a float4 a way, the first of the three
    /// parts of the light the module lays out, each kept apart so it binds within
    /// <see cref="LeastStorageRange"/> where the whole light need not.
    /// </summary>
    public IBuffer Light { get; }

    /// <summary>
    /// The finest probes' light merged from the cascades above, a float4 along each of their merged
    /// ways and past them a float4 for the mean of the four within each of their own ways
    /// (<see cref="SplitStoreShape.MergedSlots"/>), the second part of the light.
    /// </summary>
    public IBuffer Merged { get; }

    /// <summary>
    /// The coarser cascades' light merged from those above them, the third part of the light.
    /// </summary>
    public IBuffer Coarse { get; }

    /// <summary>
    /// The boxes of the world whose surfaces or light changed at the frame, in the store's places,
    /// which each way whose rays may cross one lets its light go by (<c>gi_split.slang</c>).
    /// </summary>
    public IBuffer Changes { get; }

    /// <summary>
    /// The bytes <see cref="Changes"/> holds for <paramref name="boxes"/>, each taken from the
    /// frame's places to the store's by <paramref name="origin"/>.
    /// </summary>
    public static byte[] ChangesOf(IReadOnlyList<SceneFieldPlan.Box> boxes, Vector3 origin)
    {
        var bytes = new byte[ChangesBytes];
        var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        var count = Math.Min(boxes.Count, MostChanges);
        BitConverter.TryWriteBytes(bytes, (uint)count);
        for (int k = 0; k < boxes.Count; k++)
        {
            var (min, max) = (boxes[k].Min + origin, boxes[k].Max + origin);
            var at = Math.Min(k, MostChanges - 1);
            if (k >= MostChanges)
                (min, max) = (Vector3.Min(min, Corner(floats, 4 + 4 * at)), Vector3.Max(max, Corner(floats, 4 + 4 * (MostChanges + at))));
            (floats[4 + 4 * at], floats[5 + 4 * at], floats[6 + 4 * at]) = (min.X, min.Y, min.Z);
            (floats[4 + 4 * (MostChanges + at)], floats[5 + 4 * (MostChanges + at)], floats[6 + 4 * (MostChanges + at)]) = (max.X, max.Y, max.Z);
        }
        return bytes;

        static Vector3 Corner(Span<float> floats, int at) => new(floats[at], floats[at + 1], floats[at + 2]);
    }

    /// <summary>
    /// The bytes of the store's buffers of <paramref name="shape"/>, its uints, its light's sums
    /// and its rays', its own light, the finest probes' merged light and the coarser cascades', as
    /// <see cref="Create"/> makes them.
    /// </summary>
    public static ulong[] Bytes(SplitStoreShape shape) =>
        [4UL * (ulong)shape.Uints, 4UL * (ulong)shape.Sums, 4UL * (ulong)shape.Sums, 16UL * (ulong)shape.OwnLights,
            16UL * (ulong)shape.FinestMergedLights, 16UL * (ulong)shape.CoarseMergedLights];

    /// <summary>
    /// The span along each axis over which every probe's key repeats, 512 of the coarsest
    /// cascade's spacing, since a key keeps the nine low bits of its cell along each axis, and a
    /// whole count of 512 of every finer spacing, so places moved by it keep every probe's key.
    /// </summary>
    public static double Repeat(SplitStoreShape shape) => 512.0 * shape.Spacing * Math.Pow(2, shape.Cascades - 1);

    /// <summary>
    /// How far from the eye along each axis the store holds a point, 254 of the finest cascade's
    /// spacings, since a key tells apart the cells within 256 of the eye's, and past it the
    /// module's gather takes no light (<c>splitHolds</c> in <c>rc_split.slang</c>).
    /// </summary>
    public static double Reach(SplitStoreShape shape) => 254.0 * shape.Spacing;

    /// <summary>
    /// The frame's origin against the store's, which stands at the frame's origin rounded to the
    /// nearest whole count of <see cref="Repeat"/> along each axis, so the store's places stay
    /// within half of it of the eye and the frame's origin moving with the eye moves no probe.
    /// </summary>
    /// <remarks>
    /// An entry keeps its probe's whole cell beside its key, so where the store's origin steps by
    /// a repeat no probe reads back as its cell, and the store fills again from the points seen.
    /// </remarks>
    public static Vector3 OriginAgainst(SplitStoreShape shape, RenderOrigin origin)
    {
        var repeat = Repeat(shape);
        float Less(double at) => (float)(at - Math.Floor(at / repeat + 0.5) * repeat);
        return new Vector3(Less(origin.X), Less(origin.Y), Less(origin.Z));
    }

    /// <summary>
    /// Makes the store of <paramref name="shape"/>, every uint and every light 0. The clear is
    /// recorded into <paramref name="frame"/> where it is given, the frame's own commands, as the
    /// frame that first runs the split makes its store, and else submitted alone and waited for.
    /// </summary>
    public static GpuSplitStore Create(GraphicsDevice device, SplitStoreShape shape, ICommandBuffer? frame = null)
    {
        var bytes = Bytes(shape);
        var buffers = new IBuffer[bytes.Length];
        string[] names = ["Split cascades' uints", "Split cascades' light sums", "Split cascades' rays' sums", "Split cascades' own light",
            "Split cascades' finest merged light", "Split cascades' coarse merged light"];
        var own = (frame as VulkanCommandBuffer)?.Handle;
        var cmd = own ?? device.BeginSingleTimeCommands();
        for (int i = 0; i < buffers.Length; i++)
        {
            buffers[i] = device.CreateBuffer(new BufferDesc(bytes[i], BufferUsage.Storage | BufferUsage.TransferDst));
            device.Name(buffers[i], names[i]);
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)buffers[i]).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
        }
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader,
            VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
        if (own is null) device.EndSingleTimeCommands(cmd);
        var changes = device.CreateBuffer(new BufferDesc(ChangesBytes, BufferUsage.Uniform | BufferUsage.TransferDst));
        device.Name(changes, "Split cascades' changes");
        return new GpuSplitStore(shape, buffers[0], buffers[1], buffers[2], buffers[3], buffers[4], buffers[5], changes);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Changes.Dispose();
        Coarse.Dispose();
        Merged.Dispose();
        Light.Dispose();
        SumsRays.Dispose();
        SumsLight.Dispose();
        Uints.Dispose();
    }
}

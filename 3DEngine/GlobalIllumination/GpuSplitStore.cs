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
    private GpuSplitStore(SplitStoreShape shape, IBuffer[] buffers, IBuffer changes)
    {
        (Shape, Changes) = (shape, changes);
        (Uints, SumsLight, SumsLightPast, SumsRays, SumsRaysPast) = (buffers[0], buffers[1], buffers[2], buffers[3], buffers[4]);
        (Light, LightPast, Merged, Coarse, CoarsePast) = (buffers[5], buffers[6], buffers[7], buffers[8], buffers[9]);
        _buffers = buffers;
        Pools = [(uint)shape.PoolSide, .. Enumerable.Range(1, 8).Select(c => (uint)shape.PoolFirst(c))];
    }

    // The store's buffers in the order Bytes gives them.
    private readonly IBuffer[] _buffers;

    /// <summary>
    /// The most boxes of changes a frame gives the store, a frame of more joining the nearest
    /// (<see cref="ChangedBoxes"/>).
    /// </summary>
    public const int MostChanges = ChangedBoxes.Most;

    /// <summary>
    /// The bytes of <see cref="Changes"/>, a count and the least and greatest corners of
    /// <see cref="MostChanges"/> boxes, a float4 each.
    /// </summary>
    public const int ChangesBytes = 16 + 32 * MostChanges;

    /// <summary>
    /// The least range of a storage buffer's binding Vulkan lets a device hold, which lavapipe
    /// holds, so every buffer of the store binds whole within it on any device, as
    /// <see cref="SplitStoreShape.BindingBytes"/> lays the store out for.
    /// </summary>
    internal const ulong LeastStorageRange = SplitStoreShape.BindingBytes;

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
    /// module lays out, for the ways of the own light below the cut
    /// (<see cref="SplitStoreShape.LightCut"/>).
    /// </summary>
    public IBuffer SumsLight { get; }

    /// <summary>
    /// The first half of the sums for the ways of the own light from the cut, kept apart from
    /// <see cref="SumsLight"/> so each part binds within <see cref="LeastStorageRange"/>.
    /// </summary>
    public IBuffer SumsLightPast { get; }

    /// <summary>
    /// The share the frame's rays let through along each probe's ways, their count, the squares of
    /// the light its frames brought and the share that left the world the way's kept light holds,
    /// laid out as <see cref="SumsLight"/> is, the second half of the sums, for the ways of the own
    /// light below the cut.
    /// </summary>
    public IBuffer SumsRays { get; }

    /// <summary>
    /// The second half of the sums for the ways of the own light from the cut.
    /// </summary>
    public IBuffer SumsRaysPast { get; }

    /// <summary>
    /// The store's light its probes keep along their ways, a float4 a way, below the cut, the first
    /// of the five parts of the light the module lays out, each kept apart so it binds within
    /// <see cref="LeastStorageRange"/> where the whole light need not. The cut falls past the
    /// finest cascade, so this part holds every finest probe's own light.
    /// </summary>
    public IBuffer Light { get; }

    /// <summary>
    /// The light the probes of the cascades from the cut keep along their ways, the second part of
    /// the light.
    /// </summary>
    public IBuffer LightPast { get; }

    /// <summary>
    /// The finest probes' light merged from the cascades above, a float4 along each of their merged
    /// ways, past them a float4 for the mean of the four within each of their own ways and past
    /// those a float4 for their light facing each of the facing normals
    /// (<see cref="SplitStoreShape.MergedSlots"/>), the third part of the light.
    /// </summary>
    public IBuffer Merged { get; }

    /// <summary>
    /// The light of the coarser cascades below the cut merged from those above them, the fourth
    /// part of the light.
    /// </summary>
    public IBuffer Coarse { get; }

    /// <summary>
    /// The light of the cascades from the cut merged from those above them, the fifth part of the
    /// light.
    /// </summary>
    public IBuffer CoarsePast { get; }

    /// <summary>
    /// Where the own light's part from the cut starts in the store's light, the float4 of the own
    /// light below <see cref="SplitStoreShape.LightCut"/>, as the module's <c>splitLightCut</c>
    /// lays the store out for the least device.
    /// </summary>
    public static int OwnCut(SplitStoreShape shape) => shape.LightFirst(shape.LightCut);

    /// <summary>
    /// Where the coarser cascades' merged light's part from the cut starts in the store's light,
    /// past the own light and the merged light of the cascades below the cut.
    /// </summary>
    public static int CoarseCut(SplitStoreShape shape) => shape.OwnLights + shape.MergedFirst(shape.LightCut);

    /// <summary>
    /// The pools' layout the passes are pushed, the probes along a side of the square the finest
    /// pool's slots cover (<see cref="SplitStoreShape.PoolSide"/>) and after it the first entries
    /// of the pools of cascades 1 to 8 (<see cref="SplitStoreShape.PoolFirst"/>), laid out once
    /// for the store since each first sums the pools below it.
    /// </summary>
    public uint[] Pools { get; }

    /// <summary>
    /// The boxes of the world whose surfaces or light changed at the frame, taken against the
    /// window's eye, which each way whose rays may cross one lets its light go by
    /// (<c>gi_split.slang</c>).
    /// </summary>
    public IBuffer Changes { get; }

    /// <summary>
    /// The bytes <see cref="Changes"/> holds for <paramref name="boxes"/>, no more of them than
    /// <see cref="MostChanges"/>, each taken from the frame's places to those against the window's
    /// eye by <paramref name="origin"/>, the frame's origin against the eye.
    /// </summary>
    public static byte[] ChangesOf(IReadOnlyList<SceneFieldPlan.Box> boxes, Vector3 origin)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(boxes.Count, MostChanges);
        var bytes = new byte[ChangesBytes];
        var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        BitConverter.TryWriteBytes(bytes, (uint)boxes.Count);
        for (int k = 0; k < boxes.Count; k++)
        {
            var (min, max) = (boxes[k].Min + origin, boxes[k].Max + origin);
            (floats[4 + 4 * k], floats[5 + 4 * k], floats[6 + 4 * k]) = (min.X, min.Y, min.Z);
            (floats[4 + 4 * (MostChanges + k)], floats[5 + 4 * (MostChanges + k)], floats[6 + 4 * (MostChanges + k)]) = (max.X, max.Y, max.Z);
        }
        return bytes;
    }

    /// <summary>
    /// The bytes of the store's buffers of <paramref name="shape"/>, its uints, its light's sums
    /// below the cut and from it and its rays' below the cut and from it, its own light below the
    /// cut and from it, the finest probes' merged light, and the coarser cascades' below the cut
    /// and from it, as <see cref="Create"/> makes them.
    /// </summary>
    public static ulong[] Bytes(SplitStoreShape shape)
    {
        var (own, cut) = ((ulong)shape.OwnLights, (ulong)OwnCut(shape));
        var sums = 4UL * SplitStoreShape.SumUints;
        var coarse = (ulong)CoarseCut(shape) - (ulong)shape.OwnLights - (ulong)shape.FinestMergedLights;
        return [4UL * (ulong)shape.Uints, sums * cut, sums * (own - cut), sums * cut, sums * (own - cut), 16UL * cut, 16UL * (own - cut),
            16UL * (ulong)shape.FinestMergedLights, 16UL * coarse, 16UL * ((ulong)shape.CoarseMergedLights - coarse)];
    }

    /// <summary>
    /// How far from the eye along each axis the store holds a point, 254 of the finest cascade's
    /// spacings, since a key tells apart the cells within 256 of the eye's, and past it the
    /// module's gather takes no light (<c>splitHolds</c> in <c>rc_split.slang</c>).
    /// </summary>
    public static double Reach(SplitStoreShape shape) => 254.0 * shape.Spacing;

    /// <summary>
    /// The store's origin for a frame whose eye stands at <paramref name="x"/>,
    /// <paramref name="y"/> and <paramref name="z"/>, followed from <paramref name="held"/> by
    /// whole steps of <see cref="SplitStoreShape.OriginStep"/>, 512 of the coarsest cascade's
    /// spacings, over which every probe's key repeats, with the steps it took along each axis,
    /// which the store's probes are moved by (<c>moveSplitOrigin</c>). With none held, as for a
    /// store not yet made, the origin follows the eye from <see cref="FrameOrigin.Zero"/>, to the
    /// higher step where the eye stands midway between two, and takes no steps.
    /// </summary>
    /// <remarks>
    /// The origin keeps its place along an axis until the eye lies more than three quarters of a
    /// step from it (<see cref="FrameOrigin.Following"/>), so an eye moving to and fro about the
    /// middle between two steps moves no probe, and the store's places stay within a step and its
    /// reach of the origin. An entry keeps its probe's whole cell beside its key, which the move
    /// shifts by whole repeats of the key, so the store reads against the new origin as it read
    /// against the old one and keeps its light. A store made with the eye midway between two steps
    /// takes the higher one, so a room midway stands on the same side of the origin at every step.
    /// </remarks>
    public static (FrameOrigin Origin, (int X, int Y, int Z) Steps) OriginFollowing(SplitStoreShape shape, FrameOrigin? held, double x, double y,
        double z)
    {
        var step = shape.OriginStep;
        double First(double eye) => Math.Abs(eye) > 0.75 * step ? Math.Floor(eye / step + 0.5) * step : 0.0;
        var from = held ?? new FrameOrigin(First(x), First(y), First(z));
        var next = from.Following(x, y, z, step);
        return (next, next.StepsFrom(from, step));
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
        string[] names = ["Split cascades' uints", "Split cascades' light sums", "Split cascades' light sums past the cut", "Split cascades' rays' sums",
            "Split cascades' rays' sums past the cut", "Split cascades' own light", "Split cascades' own light past the cut",
            "Split cascades' finest merged light", "Split cascades' coarse merged light", "Split cascades' coarse merged light past the cut"];
        var own = (frame as VulkanCommandBuffer)?.Handle;
        var cmd = own ?? device.BeginSingleTimeCommands();
        for (int i = 0; i < buffers.Length; i++)
        {
            buffers[i] = device.CreateBuffer(new BufferDesc(bytes[i], BufferUsage.Storage | BufferUsage.TransferDst));
            device.Name(buffers[i], names[i]);
        }
        Clear(device, cmd, buffers);
        if (own is null) device.EndSingleTimeCommands(cmd);
        var changes = device.CreateBuffer(new BufferDesc(ChangesBytes, BufferUsage.Uniform | BufferUsage.TransferDst));
        device.Name(changes, "Split cascades' changes");
        return new GpuSplitStore(shape, buffers, changes);
    }

    /// <summary>
    /// Sets every uint and every light to 0 in a frame's own commands, once the passes of the
    /// frames before it are done with them, so a store is emptied with no second one beside it.
    /// </summary>
    public void Empty(GraphicsDevice device, ICommandBuffer frame)
    {
        var cmd = ((VulkanCommandBuffer)frame).Handle;
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.ComputeShader, VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite);
        Clear(device, cmd, _buffers);
    }

    // Fills the buffers with 0 for the frame's passes to read and write after.
    private static void Clear(GraphicsDevice device, VkCommandBuffer cmd, IBuffer[] buffers)
    {
        foreach (var buffer in buffers)
            device.Api.vkCmdFillBuffer(cmd, ((VulkanBuffer)buffer).Buffer, 0, Vulkan.VK_WHOLE_SIZE, 0);
        device.MemoryBarrier(cmd, VkPipelineStageFlags2.Transfer, VkAccessFlags2.TransferWrite, VkPipelineStageFlags2.ComputeShader,
            VkAccessFlags2.ShaderRead | VkAccessFlags2.ShaderWrite);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Changes.Dispose();
        for (int i = _buffers.Length - 1; i >= 0; i--)
            _buffers[i].Dispose();
    }
}

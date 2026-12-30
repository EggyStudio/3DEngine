using System.Runtime.InteropServices;
using RadianceCascades;

namespace Engine;

/// <summary>
/// The voxel store on the GPU and the pools its fill works in (<c>gi_voxel_fill.slang</c>), of
/// the sizes the module gives for its shape (<see cref="VoxelStoreShape"/>).
/// </summary>
internal sealed class GpuVoxelStore : IDisposable
{
    /// <summary>
    /// The shape of the store, the module's defaults with room for a side of each level's box
    /// beside it and for what moves, a thousand widths of cells of which a mesh takes five at
    /// most.
    /// </summary>
    public static readonly VoxelStoreShape Form = Beside(new VoxelStoreShape { ThingWidths = 1024 });

    // The buffers by the names the module gives them, those that keep the store first.
    private static readonly string[] Names = ["tops", "blocks", "bricks", "records", "held", "pages", "batch", "entries", "regions", "counts", "touched", "cuts",
        "pairs", "pieces", "cells", "fulls", "list", "picked"];

    private const int StoreBuffers = 6;

    // The uints a step of a box keeps of each region it moves, its pages and what stands at its
    // entry.
    private const int KeptUints = VoxelStoreShape.HeldUints + 1;

    private readonly Dictionary<string, IBuffer> _buffers;
    private readonly IBuffer[] _up, _down;
    private readonly VoxelWork?[] _asked = new VoxelWork?[GpuTextures.RetireFrames];

    private GpuVoxelStore(VoxelStoreShape shape, Dictionary<string, IBuffer> buffers, IBuffer[] up, IBuffer[] down) =>
        (Shape, _buffers, _up, _down) = (shape, buffers, up, down);

    /// <summary>The shape the buffers were made for.</summary>
    public VoxelStoreShape Shape { get; }

    /// <summary>
    /// Whether no frame has filled it yet, so the first clears what its memory held.
    /// </summary>
    public bool Anew { get; set; } = true;

    /// <summary>A buffer by the name the module gives it.</summary>
    public IBuffer this[string name] => _buffers[name];

    /// <summary>The chunks of triangles of a batch, which the engine counts.</summary>
    public IBuffer Chunks => _buffers["chunks"];

    /// <summary>What a step of a box keeps of its regions.</summary>
    public IBuffer Kept => _buffers["kept"];

    /// <summary>
    /// The buffers that hold the store, all nought before its first batch.
    /// </summary>
    public IEnumerable<IBuffer> Store => Names.Take(StoreBuffers).Select(name => _buffers[name]);

    /// <summary>
    /// The buffers that say which regions stand and which pages are taken, by which all of them
    /// are let go.
    /// </summary>
    public IReadOnlyList<IBuffer> Index => [_buffers["tops"], _buffers["held"], _buffers["pages"]];

    /// <summary>The bytes of GPU memory it takes.</summary>
    public ulong Bytes => _buffers.Values.Aggregate(0UL, (sum, buffer) => sum + buffer.Description.Size);

    private static VoxelStoreShape Beside(VoxelStoreShape shape) => shape with { SpareEntries = VoxelBoxes.SpareEntries(shape.Levels, shape.Side) };

    /// <summary>Makes the buffers for a shape, what they hold not yet written.</summary>
    public static GpuVoxelStore Create(GraphicsDevice device, VoxelStoreShape shape)
    {
        var across = shape.Side / VoxelStoreShape.RegionCells;
        var buffers = new Dictionary<string, IBuffer>();
        var (up, down) = (new IBuffer[GpuTextures.RetireFrames], new IBuffer[GpuTextures.RetireFrames]);
        try
        {
            foreach (var name in Names) Make(name, shape.Bytes[name]);
            Make("chunks", ChunkBytes);
            Make("kept", 4L * KeptUints * (shape.LevelRegions + across * across));
            for (int i = 0; i < up.Length; i++)
            {
                up[i] = device.CreateBuffer(new BufferDesc((ulong)UploadBytes(shape), BufferUsage.TransferSrc, CpuAccessMode.Write));
                device.Name(up[i], "Voxel store's uploads");
                down[i] = device.CreateBuffer(new BufferDesc((ulong)shape.Bytes["regions"], BufferUsage.TransferDst, CpuAccessMode.Read));
                device.Name(down[i], "Voxel store's refusals");
            }
        }
        catch
        {
            foreach (var buffer in buffers.Values.Concat(up).Concat(down)) buffer?.Dispose();
            throw;
        }
        return new GpuVoxelStore(shape, buffers, up, down);

        void Make(string name, long bytes)
        {
            var more = name == "counts" ? BufferUsage.Indirect : name == "regions" ? BufferUsage.TransferSrc : 0;
            var made = device.CreateBuffer(new BufferDesc((ulong)bytes, BufferUsage.Storage | BufferUsage.TransferDst | more));
            device.Name(made, $"Voxel store's {name}");
            buffers[name] = made;
        }
    }

    private const int ChunkUints = 6;
    private const long ChunkBytes = 4L * ChunkUints * VoxelStoreShape.MostGroups;

    private static long UploadBytes(VoxelStoreShape shape) =>
        ChunkBytes + shape.Bytes["batch"] + shape.Bytes["entries"] + shape.Bytes["regions"] + shape.Bytes["counts"];

    /// <summary>
    /// Writes what a batch asks for into the uploads of a frame and says where each buffer's part
    /// of them lies.
    /// </summary>
    public IReadOnlyList<(IBuffer To, ulong At, ulong Bytes)> Upload(GraphicsDevice device, VoxelBatch batch, long frame)
    {
        var up = _up[frame % _up.Length];
        var parts = new List<(IBuffer, ulong, ulong)>();
        var mapped = device.Map(up);
        var at = 0;
        foreach (var (name, uints) in ((string, uint[])[])[("batch", batch.Uints()), ("entries", batch.Entries()), ("regions", batch.Regions()),
                     ("counts", VoxelBatch.Counts()), ("chunks", batch.Chunks())])
        {
            if (uints.Length == 0) continue;
            var bytes = MemoryMarshal.AsBytes(uints.AsSpan());
            mapped[at..].CopyFrom(bytes);
            parts.Add((_buffers[name], (ulong)at, (ulong)bytes.Length));
            at += bytes.Length;
        }
        device.Unmap(up);
        return parts;
    }

    /// <summary>The buffer a frame's uploads lie in.</summary>
    public IBuffer UploadsOf(long frame) => _up[frame % _up.Length];

    /// <summary>
    /// The buffer a frame's regions are copied to as its batch leaves them, read once the frame
    /// is done.
    /// </summary>
    public IBuffer RefusalsOf(long frame) => _down[frame % _down.Length];

    /// <summary>Keeps the work a frame records until its regions are read.</summary>
    public void Ask(long frame, VoxelWork work) => _asked[frame % _asked.Length] = work;

    /// <summary>
    /// The work of the frame whose buffers <paramref name="frame"/> takes and the regions of it
    /// that a pool had no room for, or none where it filled nothing or all had room.
    /// </summary>
    public (VoxelWork Work, IReadOnlyList<(int Region, VoxelRefusal By)> Refused)? Refused(GraphicsDevice device, long frame)
    {
        var slot = frame % _asked.Length;
        if (_asked[slot] is not { } work) return null;
        _asked[slot] = null;
        if (work.Batch.RegionCount == 0) return null;
        var rows = MemoryMarshal.Cast<byte, uint>(device.Read(_down[slot]))[..(work.Batch.RegionCount * VoxelBatch.RegionUints)];
        var refused = VoxelBatch.Refused(rows);
        device.Unmap(_down[slot]);
        return refused.Count == 0 ? null : (work, refused);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var buffer in _buffers.Values.Concat(_up).Concat(_down)) buffer.Dispose();
    }
}

/// <summary>
/// The still meshes' corners and their copies on the GPU, as <c>gi_voxel_fill.slang</c> reads
/// them.
/// </summary>
internal sealed class GpuVoxelMeshes(IBuffer corners, IBuffer copies) : IDisposable
{
    // The corners written in one upload, in bytes, so no upload takes memory for all of a large
    // scene's at once.
    private const int UploadBytes = 16 << 20;

    /// <summary>
    /// Each mesh's corners once, a place and a color with a bit where the edge from the corner to
    /// the next is open.
    /// </summary>
    public IBuffer Corners { get; } = corners;

    /// <summary>Four rows a copy (<see cref="VoxelScene.WriteCopies"/>).</summary>
    public IBuffer Copies { get; } = copies;

    /// <summary>
    /// Writes a scene, its corners those of <paramref name="before"/> where the scene keeps its
    /// meshes.
    /// </summary>
    public static GpuVoxelMeshes Create(GraphicsDevice device, VoxelScene scene, SceneFieldRenderer fields, GpuVoxelMeshes? before)
    {
        var floats = scene.WriteCopies();
        var copies = device.CreateBuffer(new BufferDesc((ulong)floats.Length * 4, BufferUsage.Storage | BufferUsage.TransferDst));
        device.Name(copies, "Voxel store's copies");
        device.FillBuffer(copies, 0, MemoryMarshal.AsBytes(floats.AsSpan()));
        if (scene.KeepsMeshes && before is not null)
        {
            before.Lends();
            return new GpuVoxelMeshes(before.Corners, copies);
        }
        IBuffer corners;
        try
        {
            corners = device.CreateBuffer(new BufferDesc((ulong)Math.Max(1, scene.Triangles) * 4 * VoxelScene.TriangleUints, BufferUsage.Storage | BufferUsage.TransferDst));
        }
        catch
        {
            copies.Dispose();
            throw;
        }
        device.Name(corners, "Voxel store's corners");
        var (written, block) = (0UL, new List<uint>());
        void Send()
        {
            if (block.Count == 0) return;
            device.FillBuffer(corners, written, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(block)));
            written += (ulong)block.Count * 4;
            block.Clear();
        }
        foreach (var mesh in scene.Meshes)
        {
            var from = block.Count;
            CollectionsMarshal.SetCount(block, from + mesh.Triangles * VoxelScene.TriangleUints);
            fields.PackCorners(mesh.Mesh, mesh.Vertices, mesh.Indices, CollectionsMarshal.AsSpan(block)[from..]);
            if (block.Count * 4 >= UploadBytes) Send();
        }
        Send();
        return new GpuVoxelMeshes(corners, copies);
    }

    private bool _lent;

    // Leaves the corners to the scene that keeps them.
    private void Lends() => _lent = true;

    /// <inheritdoc />
    public void Dispose()
    {
        Copies.Dispose();
        if (!_lent) Corners.Dispose();
    }
}

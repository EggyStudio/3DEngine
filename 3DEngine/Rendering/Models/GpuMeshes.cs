using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine;

/// <summary>The vertex and index buffers of every mesh in the <see cref="MeshStore"/>.</summary>
/// <remarks>
/// A mesh whose vertices are replaced, as an animated one is each frame, moves into a ring of
/// <see cref="GpuTextures.RetireFrames"/> and one vertex buffers kept mapped, more than there are
/// frames in flight, and each update is written into the next, since creating a buffer for each
/// update would put the driver's allocation in every update (RENDERING.md §6). A stream written in
/// place moves into a ring of its own the same way. Once RetireFrames frames pass with no write, a
/// ring is given back for one buffer in the device's own memory holding its last write, so a mesh
/// written now and then holds one copy rather than a ring's in the memory the CPU sees, which
/// every pass that draws it reads across the bus.
/// </remarks>
internal sealed class GpuMeshes : IDisposable
{
    /// <summary>One mesh's buffers, with the ring its vertices move through once they are replaced.</summary>
    public sealed record Entry(IBuffer Vertices, IBuffer Indices, uint IndexCount)
    {
        /// <summary>Its colors, four bytes a vertex, or null for a mesh with neither these nor second texture coordinates.</summary>
        internal IBuffer? Colors { get; init; }

        /// <summary>Its second texture coordinates, eight bytes a vertex, or null for a mesh with neither these nor colors.</summary>
        internal IBuffer? Texcoords2 { get; init; }

        internal IBuffer[]? Ring { get; init; }
        internal int Slot { get; init; }

        /// <summary>The width of each index in <see cref="Indices"/>, two bytes for a mesh of 65,536 vertices or fewer and four for a larger one.</summary>
        internal IndexType IndexType { get; init; } = IndexType.UInt32;

        /// <summary>Whether <see cref="Vertices"/> holds positions alone, twelve bytes a vertex or packed, the normal and texture coordinate read as zero.</summary>
        internal bool PositionsOnly { get; init; }

        /// <summary>The format of a mesh of positions alone's positions, three floats or the device's packed one (<see cref="PositionPacking"/>).</summary>
        internal VertexFormat PositionFormat { get; init; } = VertexFormat.Float3;

        /// <summary>The power of two a packed position's integers are multiples of, which its instances' rows are scaled by, or 1.</summary>
        internal float Quantum { get; init; } = 1;

        /// <summary>The positions' format of a mesh of positions alone, or null for a mesh of whole vertices.</summary>
        internal VertexFormat? Positions => PositionsOnly ? PositionFormat : null;

        /// <summary>Its stream of the program's own and the stream's format, or null for a mesh without one.</summary>
        internal (IBuffer Buffer, MeshStreamFormat Format)? Custom { get; init; }

        // The ring the stream moves through once it is written in place.
        internal IBuffer[]? CustomRing { get; init; }
        internal int CustomSlot { get; init; }

        // The frame of the last write into either ring, and what each ring holds last, from which
        // the one buffer given back for it is made.
        internal long Written { get; init; }
        internal ModelVertex[]? RingVertices { get; init; }
        internal MeshStream? RingStream { get; init; }

        /// <summary>The GPU side of a skinned mesh, whose posed vertices are <see cref="Vertices"/>, or null.</summary>
        internal GpuSkin? Skin { get; init; }

        /// <summary>
        /// The box around its positions, which a pass leaves its draws out by when the box is outside
        /// what the pass sees, or null where the CPU does not know them, as a skin the GPU poses.
        /// </summary>
        internal (Vector3 Min, Vector3 Max)? Box { get; init; }

        /// <summary>
        /// Whether its vertices lie in one plane, so no face of it hides another, false where the
        /// CPU does not know them.
        /// </summary>
        internal bool Flat { get; init; }

        /// <summary>
        /// Its indices in runs of <see cref="PartTriangles"/> triangles, the last holding the rest,
        /// each with the box around the positions it reads, and in groups of
        /// <see cref="RunsInGroup"/> runs, so a pass drawing the mesh once draws the runs it sees
        /// alone, or null for a mesh of one run or with no box.
        /// </summary>
        internal MeshParts? Parts { get; init; }

        /// <summary>
        /// The buffer a shader writes the vertex count into, the most vertices drawn, the first vertex
        /// and the count's byte in the buffer, for a mesh over shader buffers, drawn without indices
        /// by an indirect draw, or null for any other. Its buffers are the program's, freed by it.
        /// </summary>
        internal (IBuffer Count, uint Capacity, uint First, uint CountOffset)? Counted { get; init; }
    }

    /// <summary>
    /// A run of a mesh's indices, the first of them and how many, and the box around the positions
    /// they read.
    /// </summary>
    public readonly record struct MeshPart(uint FirstIndex, uint IndexCount, Vector3 Min, Vector3 Max);

    /// <summary>
    /// A mesh's runs of indices and the groups they are taken in, each group the indices of its
    /// runs and the box around theirs.
    /// </summary>
    internal sealed record MeshParts(MeshPart[] Runs, MeshPart[] Groups);

    /// <summary>
    /// The triangles in each of a mesh's parts but the last (<see cref="Entry.Parts"/>).
    /// </summary>
    internal const int PartTriangles = 1024;

    /// <summary>
    /// The runs in each group of a mesh's runs but the last (<see cref="MeshParts.Groups"/>).
    /// </summary>
    internal const int RunsInGroup = 8;

    private readonly Dictionary<int, Entry> _entries = [];
    // The meshes holding a ring, each given back once its writes stop.
    private readonly HashSet<int> _ringed = [];
    private readonly List<(long Frame, IDisposable Owned)> _retired = [];
    private long _frame;

    // Zero second texture coordinates for the meshes over shader buffers that have colors, which
    // the model pass binds beside the colors, one buffer for them all as long as the furthest vertex
    // any of them draws, since such a mesh may lie anywhere in a large buffer.
    private IBuffer? _zeros;

    /// <summary>The skinned meshes posed for this frame, with their joints' matrices, which the skinning node records.</summary>
    internal List<(int Id, System.Numerics.Matrix4x4[] Joints, float[]? Weights)> Poses { get; } = [];

    // Each skinned mesh's joints as it was last posed, which the GPU holds it in until the next.
    private readonly Dictionary<int, System.Numerics.Matrix4x4[]> _joints = [];

    /// <summary>
    /// The joints mesh <paramref name="id"/> was last posed by, or <c>null</c> where it stands as
    /// it rests.
    /// </summary>
    internal System.Numerics.Matrix4x4[]? JointsOf(int id) => _joints.GetValueOrDefault(id);

    /// <summary>The buffers of mesh <paramref name="id"/>, or <c>null</c> when it is not loaded.</summary>
    public Entry? Get(int id) => _entries.GetValueOrDefault(id);

    /// <summary>Uploads queued meshes, retires unloaded ones, and destroys what has been retired long enough.</summary>
    public void Update(IGraphicsDevice gfx, MeshStore? store)
    {
        _frame++;
        if (store is not null)
        {
            Poses.Clear();
            store.TakePoses(Poses);
            foreach (var (id, joints, _) in Poses) _joints[id] = joints;
            var (uploads, removals) = store.Take();
            foreach (var id in removals)
            {
                _joints.Remove(id);
                if (_entries.Remove(id, out var gone)) Retire(gone, vertices: true);
            }

            // A mesh over shader buffers draws them as they are, its positions in place of the
            // indices it has none of, which no draw binds.
            var (counted, boxes) = store.TakeCounted();
            foreach (var made in counted)
                _entries[made.Id] = new Entry(made.Positions, made.Positions, 0)
                {
                    PositionsOnly = true, Custom = made.Stream, Counted = (made.Count, made.Capacity, made.First, made.CountAt * 4),
                    Colors = made.Colors, Texcoords2 = made.Colors is null ? null : Zeros(gfx, made.First + made.Capacity),
                };
            foreach (var (id, box) in boxes)
                if (_entries.TryGetValue(id, out var boxed)) _entries[id] = boxed with { Box = (box.Min, box.Max) };

            foreach (var upload in uploads)
            {
                var bytes = VertexBytes(gfx, upload.Vertices, upload.PositionsOnly, out var positionFormat, out var quantum);
                if ((upload.VerticesOnly || upload.CustomOnly) && _entries.TryGetValue(upload.Id, out var old))
                {
                    var entry = old;
                    if (upload.VerticesOnly)
                    {
                        var (ring, slot) = Advance(gfx, entry.Ring, entry.Slot, bytes, () => Retire(entry, vertices: true, indices: false));
                        entry = entry with
                        {
                            Vertices = ring[slot], Ring = ring, Slot = slot, Box = entry.Skin is null ? BoxOf(upload.Vertices) : null,
                            Parts = entry.Skin is null ? PartsOf(upload.Vertices, upload.Indices) : null,
                            Flat = entry.Skin is null && IsFlat(upload.Vertices),
                            PositionFormat = positionFormat, Quantum = quantum, Written = _frame, RingVertices = upload.Vertices,
                        };
                    }
                    if (upload.CustomOnly && upload.Custom is { } custom)
                    {
                        var (ring, slot) = Advance(gfx, entry.CustomRing, entry.CustomSlot, custom.Data,
                            () => { if (entry.Custom is { } held) _retired.Add((_frame, held.Buffer)); });
                        entry = entry with { Custom = (ring[slot], custom.Format), CustomRing = ring, CustomSlot = slot, Written = _frame, RingStream = custom };
                    }
                    _entries[upload.Id] = entry;
                    _ringed.Add(upload.Id);
                    continue;
                }

                if (_entries.Remove(upload.Id, out var replaced)) Retire(replaced, vertices: true);
                // Two bytes an index where every index a mesh has fits in them, a mesh of 65,536
                // vertices or fewer, so a draw reads and the upload carries half the bytes, the CPU
                // keeping its four-byte ones for picking, bodies and the scene's field.
                var (indices, indexType) = upload.Vertices.Length <= 65536
                    ? (Buffer(gfx, MemoryMarshal.AsBytes(Narrowed(upload.Indices).AsSpan()), BufferUsage.Index), IndexType.UInt16)
                    : (Buffer(gfx, MemoryMarshal.AsBytes(upload.Indices.AsSpan()), BufferUsage.Index), IndexType.UInt32);
                // A mesh with one of the two is given the other at its default, white or zero, so
                // the model pass reads both a vertex at a time, which draws faster than reading the
                // missing one from a buffer of a single element.
                var (colors, texcoords2) = upload.Streams is { } streams
                    ? (Buffer(gfx, streams.Colors is { } c ? MemoryMarshal.AsBytes(c.AsSpan()) : Filled(upload.Vertices.Length * 4, 255), BufferUsage.Vertex),
                       Buffer(gfx, streams.Texcoords2 is { } t ? MemoryMarshal.AsBytes(t.AsSpan()) : new byte[upload.Vertices.Length * 8], BufferUsage.Vertex))
                    : ((IBuffer?)null, (IBuffer?)null);
                (IBuffer, MeshStreamFormat)? own = upload.Custom is { } stream ? (Buffer(gfx, stream.Data, BufferUsage.Vertex), stream.Format) : null;
                // A skin the GPU poses writes its vertices into a buffer of its own.
                if (upload.Skin is { } skinData && gfx is GraphicsDevice { CanSkin: true } device)
                {
                    var skin = device.CreateSkin(upload.Vertices, skinData.Joints, skinData.Weights, skinData.JointCount, GpuTextures.RetireFrames + 1,
                        skinData.Morphs, skinData.MorphCount);
                    _entries[upload.Id] = new Entry(skin.Output, indices, (uint)upload.Indices.Length)
                        { Skin = skin, Colors = colors, Texcoords2 = texcoords2, Custom = own, IndexType = indexType };
                    continue;
                }
                _entries[upload.Id] = new Entry(Buffer(gfx, bytes, BufferUsage.Vertex), indices, (uint)upload.Indices.Length)
                    {
                        Colors = colors, Texcoords2 = texcoords2, Custom = own, Box = BoxOf(upload.Vertices), Parts = PartsOf(upload.Vertices, upload.Indices),
                        Flat = IsFlat(upload.Vertices), PositionsOnly = upload.PositionsOnly, IndexType = indexType,
                        PositionFormat = positionFormat, Quantum = quantum,
                    };
            }
        }

        if (_ringed.Count > 0) GiveBackRinged(gfx);

        for (int i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame < GpuTextures.RetireFrames) continue;
            _retired[i].Owned.Dispose();
            _retired.RemoveAt(i);
        }
    }

    // The bytes the GPU is given for a mesh's vertices. A mesh uploaded from its positions is given
    // them alone, packed where they lie on a grid 16-bit integers hold and the device reads such
    // (PositionPacking).
    private static ReadOnlySpan<byte> VertexBytes(IGraphicsDevice gfx, ModelVertex[] vertices, bool positionsOnly, out VertexFormat format, out float quantum)
    {
        (format, quantum) = (VertexFormat.Float3, 1f);
        if (!positionsOnly) return MemoryMarshal.AsBytes(vertices.AsSpan());
        if (gfx is GraphicsDevice { PackedPositions: { } packed } && PositionPacking.Quantum(vertices) is > 0 and var grid)
        {
            (format, quantum) = (packed, grid);
            return PositionPacking.Pack(vertices, grid, packed == VertexFormat.SScaled16x3 ? 3 : 4);
        }
        return MemoryMarshal.AsBytes(PositionsOf(vertices).AsSpan());
    }

    // Apart from Update, so the lambda and what it reads are made only in a frame with meshes on
    // their rings.
    private void GiveBackRinged(IGraphicsDevice gfx) =>
        _ringed.RemoveWhere(id => !_entries.TryGetValue(id, out var entry) || GaveBack(gfx, id, entry));

    // Gives a mesh's rings back for one buffer each holding their last write, once RetireFrames
    // frames pass with no write, the ring's buffers handed to the retired list, since a frame in
    // flight may still read the last. A write after makes the ring again, which takes its buffers
    // from the memory blocks the device already holds.
    private bool GaveBack(IGraphicsDevice gfx, int id, Entry entry)
    {
        if (_frame - entry.Written <= GpuTextures.RetireFrames) return false;
        // A skinned mesh keeps its ring, since it is retired by its skin's buffers.
        if (entry is { Ring: { } ring, RingVertices: { } vertices, Skin: null })
        {
            foreach (var buffer in ring) _retired.Add((_frame, buffer));
            entry = entry with { Vertices = Buffer(gfx, VertexBytes(gfx, vertices, entry.PositionsOnly, out _, out _), BufferUsage.Vertex), Ring = null, Slot = 0, RingVertices = null };
        }
        if (entry is { CustomRing: { } customRing, RingStream: { } stream })
        {
            foreach (var buffer in customRing) _retired.Add((_frame, buffer));
            entry = entry with { Custom = (Buffer(gfx, stream.Data, BufferUsage.Vertex), stream.Format), CustomRing = null, CustomSlot = 0, RingStream = null };
        }
        _entries[id] = entry;
        return true;
    }

    // A mesh's indices as two bytes each, every one under 65,536.
    private static ushort[] Narrowed(uint[] indices)
    {
        var narrow = new ushort[indices.Length];
        for (int i = 0; i < indices.Length; i++) narrow[i] = (ushort)indices[i];
        return narrow;
    }

    // Writes replaced vertices, or a stream written in place, into the next buffer of its ring,
    // making the ring the first time after retiring what it replaces. A buffer comes round again
    // only after RetireFrames more updates, at most one a frame, by which time no frame in flight
    // reads it.
    private static (IBuffer[] Ring, int Slot) Advance(IGraphicsDevice gfx, IBuffer[]? ring, int slot, ReadOnlySpan<byte> data, Action retire)
    {
        if (ring is null || ring[0].Description.Size != (ulong)data.Length)
        {
            retire();
            ring = new IBuffer[GpuTextures.RetireFrames + 1];
            for (int i = 0; i < ring.Length; i++)
                ring[i] = gfx.CreateBuffer(new BufferDesc((ulong)data.Length, BufferUsage.Vertex, CpuAccessMode.Write));
            slot = -1;
        }

        slot = (slot + 1) % ring.Length;
        gfx.Map(ring[slot]).CopyFrom(data);
        return (ring, slot);
    }

    private static Vector3[] PositionsOf(ModelVertex[] vertices)
    {
        var positions = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) positions[i] = vertices[i].Position;
        return positions;
    }

    // The box around a mesh's positions, or null for a mesh with none.
    private static (Vector3 Min, Vector3 Max)? BoxOf(ModelVertex[] vertices)
    {
        if (vertices.Length == 0) return null;
        var (min, max) = (vertices[0].Position, vertices[0].Position);
        foreach (ref readonly var vertex in vertices.AsSpan())
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }
        return (min, max);
    }

    // Whether a mesh's vertices lie in one plane, the one its first vertex, the first apart from
    // it and the first off the line through those two lie in, each within a ten thousandth of its
    // distance from the first vertex. The first vertex off that plane ends the search.
    internal static bool IsFlat(ModelVertex[] vertices)
    {
        if (vertices.Length < 4) return true;
        var first = vertices[0].Position;
        var (along, normal) = (Vector3.Zero, Vector3.Zero);
        foreach (ref readonly var vertex in vertices.AsSpan(1))
        {
            var to = vertex.Position - first;
            if (normal != Vector3.Zero)
            {
                if (MathF.Abs(Vector3.Dot(to, normal)) > 1e-4f * to.Length()) return false;
                continue;
            }
            var across = Vector3.Cross(along, to);
            if (along == Vector3.Zero) along = to;
            else if (across.LengthSquared() > 1e-8f * along.LengthSquared() * to.LengthSquared()) normal = Vector3.Normalize(across);
        }
        return true;
    }

    // A mesh's indices in runs of PartTriangles triangles, each with the box around the positions
    // it reads, and the runs in groups of RunsInGroup, or null for a mesh of one run. An index
    // past the vertices leaves the mesh without parts, drawn whole as the device reads it.
    internal static MeshParts? PartsOf(ModelVertex[] vertices, uint[] indices)
    {
        const int run = PartTriangles * 3;
        if (indices.Length <= run) return null;
        var runs = new MeshPart[(indices.Length + run - 1) / run];
        for (int p = 0; p < runs.Length; p++)
        {
            var (first, end) = (p * run, Math.Min(indices.Length, (p + 1) * run));
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            for (int i = first; i < end; i++)
            {
                if (indices[i] >= (uint)vertices.Length) return null;
                var at = vertices[indices[i]].Position;
                min = Vector3.Min(min, at);
                max = Vector3.Max(max, at);
            }
            runs[p] = new MeshPart((uint)first, (uint)(end - first), min, max);
        }
        var groups = new MeshPart[(runs.Length + RunsInGroup - 1) / RunsInGroup];
        for (int g = 0; g < groups.Length; g++)
        {
            var (from, end) = (g * RunsInGroup, Math.Min(runs.Length, (g + 1) * RunsInGroup));
            var group = runs[from];
            for (int i = from + 1; i < end; i++)
                group = group with { IndexCount = group.IndexCount + runs[i].IndexCount, Min = Vector3.Min(group.Min, runs[i].Min), Max = Vector3.Max(group.Max, runs[i].Max) };
            groups[g] = group;
        }
        return new MeshParts(runs, groups);
    }

    // The zero second texture coordinates for vertices up to that many, made larger where a mesh
    // reaches further and given to every mesh that held the smaller, which is retired.
    private IBuffer Zeros(IGraphicsDevice gfx, uint vertices)
    {
        var bytes = (ulong)Math.Max(1u, vertices) * 8;
        if (_zeros is { } held && held.Description.Size >= bytes) return held;
        var made = Buffer(gfx, new byte[Math.Max(bytes, (_zeros?.Description.Size ?? 0) * 2)], BufferUsage.Vertex);
        if (_zeros is { } old)
        {
            foreach (var (id, entry) in _entries.ToArray())
                if (ReferenceEquals(entry.Texcoords2, old)) _entries[id] = entry with { Texcoords2 = made };
            _retired.Add((_frame, old));
        }
        return _zeros = made;
    }

    // Hands a mesh's buffers to the retired list, which destroys them once no frame can read them.
    private void Retire(Entry entry, bool vertices, bool indices = true)
    {
        // A mesh over shader buffers holds the program's buffers, which it frees.
        if (entry.Counted is not null) return;
        if (vertices)
        {
            // A skin owns its vertex buffer.
            if (entry.Skin is { } skin) _retired.Add((_frame, skin));
            else if (entry.Ring is { } ring)
                foreach (var buffer in ring) _retired.Add((_frame, buffer));
            else _retired.Add((_frame, entry.Vertices));
        }
        if (indices)
        {
            _retired.Add((_frame, entry.Indices));
            if (entry.Colors is { } colors) _retired.Add((_frame, colors));
            if (entry.Texcoords2 is { } texcoords2) _retired.Add((_frame, texcoords2));
            if (entry.CustomRing is { } customRing)
                foreach (var buffer in customRing) _retired.Add((_frame, buffer));
            else if (entry.Custom is { } custom) _retired.Add((_frame, custom.Buffer));
        }
    }

    // Host-visible buffers written through a mapping. A device-local buffer behind a staging copy
    // would draw faster, which RENDERING.md lists with the move to the memory allocator.
    private static byte[] Filled(int length, byte value)
    {
        var bytes = new byte[length];
        bytes.AsSpan().Fill(value);
        return bytes;
    }

    // A buffer written once, in the device's own memory where the device is Vulkan's, since one in
    // memory the CPU sees is read across the bus by every pass that draws it
    // (GraphicsDevice.CreateFilledBuffer).
    private static IBuffer Buffer(IGraphicsDevice gfx, ReadOnlySpan<byte> data, BufferUsage usage)
    {
        if (gfx is GraphicsDevice device) return device.CreateFilledBuffer(data, usage);
        var buffer = gfx.CreateBuffer(new BufferDesc((ulong)data.Length, usage, CpuAccessMode.Write));
        gfx.Map(buffer).CopyFrom(data);
        gfx.Unmap(buffer);
        return buffer;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, owned) in _retired) owned.Dispose();
        _zeros?.Dispose();
        _zeros = null;
        foreach (var entry in _entries.Values)
        {
            if (entry.Skin is { } skin) skin.Dispose();
            else if (entry.Ring is { } ring)
                foreach (var buffer in ring) buffer.Dispose();
            else entry.Vertices.Dispose();
            entry.Indices.Dispose();
            entry.Colors?.Dispose();
            entry.Texcoords2?.Dispose();
            if (entry.CustomRing is { } customRing)
                foreach (var buffer in customRing) buffer.Dispose();
            else entry.Custom?.Buffer.Dispose();
        }
        _retired.Clear();
        _entries.Clear();
    }
}

/// <summary>Prepare system that brings <see cref="GpuMeshes"/> up to date and hands it to the render world.</summary>
internal sealed class GpuMeshesPrepare : IPrepareSystem, IDisposable
{
    private readonly GpuMeshes _meshes = new();

    /// <inheritdoc />
    public void Run(RenderWorld renderWorld, RenderContext renderContext)
    {
        _meshes.Update(renderContext.Device, renderWorld.TryGet<MeshStore>());
        renderWorld.Set(_meshes);
    }

    /// <inheritdoc />
    public void Dispose() => _meshes.Dispose();
}

/// <summary>
/// Render graph node that poses the frame's skinned meshes on the GPU, before anything that draws
/// them, the shadow map first.
/// </summary>
internal sealed class SkinningNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld)
    {
        if (renderWorld.TryGet<GpuMeshes>() is not { } meshes || renderContext.Device is not GraphicsDevice device) return;
        foreach (var (id, joints, weights) in meshes.Poses)
            if (meshes.Get(id)?.Skin is { } skin)
                device.RecordSkin(renderContext.CommandBuffer, skin, joints, weights);
    }
}

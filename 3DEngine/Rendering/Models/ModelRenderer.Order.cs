using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine;

// The order the model pass draws a view's batches in, those the view sees planned with the pipeline
// each draws with before any is drawn.
internal sealed partial class ModelRenderer
{
    // Each view's batches, the window's at 0 and each render target's by its id, with where their
    // instances are and the blocks they are culled by, made once a frame by whichever of its
    // shadow and model passes comes first and drawn by both, since the shadow reads the same
    // instances through each light.
    private sealed class View
    {
        public readonly List<Batch> Batches = [];
        public IBuffer? Ring;
        public ulong Offset;
        public Block[] Blocks = new Block[64];
        public long Frame = -1;
        // How many of the batches are opaque, the translucent ones after them.
        public int Opaque;
    }

    /// <summary>How many times the model passes of the frame's views bound a pipeline, the window's and each render target's.</summary>
    internal int PipelinesBound { get; private set; }

    // A batch the view sees, by its index in the view's batches, with what it is drawn with.
    private readonly record struct Planned(int Batch, IPipeline Pipeline, ShaderProgram? Program, Streams Streams, StreamFeed? Feed, bool Positions);

    private readonly List<Planned> _planned = [];

    // Plans a batch the view sees, in a call of its own, so the copy of the plan, which the
    // compiler makes through the wide registers, ends in its own code's clearing of their upper
    // halves before the pass records.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Plan(int batch, IPipeline pipeline, ShaderProgram? program, Streams streams, in StreamFeed? feed, bool positions) =>
        _planned.Add(new Planned(batch, pipeline, program, streams, feed, positions));
    private readonly Dictionary<IPipeline, int> _pipelineRanks = new(ReferenceEqualityComparer.Instance);
    private long[] _orderKeys = [];
    private Planned[] _orderRun = [];
    // How many batches the last gather made before the translucent ones.
    private int _opaqueBatches;

    // Orders the opaque batches planned by the pipeline each draws with, in the order each pipeline
    // first comes, and within a pipeline the nearest first, each run between two batches that write
    // no depth apart, so a sky drawn first with depth writes off stays under what follows it, and
    // the translucent batches after them as they were recorded. Meshes drawn through DrawMesh with
    // different pipelines by turns, such as a mesh's solid faces, its faces cut out and its liquid,
    // so have each pipeline bound once rather than at every turn, and nearest first within a
    // pipeline the GPU's early depth test leaves more behind. The order is a sort of one key a
    // batch, which adds little to the pass's recording.
    private void OrderOpaque(ReadOnlySpan<Batch> batches, int opaque, Block[] blocks, Matrix4x4? viewProjection)
    {
        var planned = CollectionsMarshal.AsSpan(_planned);
        for (int start = 0; start < planned.Length && planned[start].Batch < opaque;)
        {
            if (!batches[planned[start].Batch].Depth)
            {
                start++;
                continue;
            }
            var end = start + 1;
            while (end < planned.Length && planned[end].Batch < opaque && batches[planned[end].Batch].Depth) end++;
            Order(planned[start..end], batches, blocks, viewProjection);
            start = end;
        }
    }

    private void Order(Span<Planned> run, ReadOnlySpan<Batch> batches, Block[] blocks, Matrix4x4? viewProjection)
    {
        if (run.Length < 2 || run.Length > 0xFFFFF) return;
        if (_orderKeys.Length < run.Length)
        {
            _orderKeys = new long[Math.Max(run.Length, _orderKeys.Length * 2)];
            _orderRun = new Planned[_orderKeys.Length];
        }
        _pipelineRanks.Clear();
        // Each key the pipeline's rank in its top bits, the distance in the next 32, ordered as its
        // float is, and the batch's place in the run in the last 20, so equal keys keep their order.
        var (last, rank) = (default(IPipeline), 0);
        for (int i = 0; i < run.Length; i++)
        {
            if (!ReferenceEquals(run[i].Pipeline, last) && !_pipelineRanks.TryGetValue(last = run[i].Pipeline, out rank))
                _pipelineRanks[last] = rank = _pipelineRanks.Count;
            var bits = BitConverter.SingleToUInt32Bits(Nearest(batches[run[i].Batch], blocks, viewProjection));
            var near = (bits & 0x80000000u) != 0 ? ~bits : bits | 0x80000000u;
            _orderKeys[i] = (long)Math.Min(rank, 0x7FF) << 52 | (long)near << 20 | (uint)i;
        }
        Array.Sort(_orderKeys, 0, run.Length);
        run.CopyTo(_orderRun);
        for (int i = 0; i < run.Length; i++) run[i] = _orderRun[(int)(_orderKeys[i] & 0xFFFFF)];
    }

    // How far along the view the middle of a batch's nearest block lies, or minus infinity for a
    // batch with no blocks, which comes first among its pipeline's in its recorded place, the
    // blocks and the view both against the frame's origin.
    private float Nearest(in Batch batch, Block[] blocks, Matrix4x4? viewProjection)
    {
        if (batch.BlockCount == 0) return float.NegativeInfinity;
        var through = Placed(viewProjection ?? batch.ViewProjection);
        var w = new Vector3(through.M14, through.M24, through.M34);
        var near = float.PositiveInfinity;
        for (int i = batch.BlockStart; i < batch.BlockStart + batch.BlockCount; i++)
            near = MathF.Min(near, Vector3.Dot((blocks[i].Min + blocks[i].Max) * 0.5f, w));
        return near + through.M44;
    }

    // Marks a translucent draw until the opaque batches are made.
    private const int Translucent = -2;

    private int AddBatch(GpuMeshes.Entry mesh, IDescriptorSet? set, int custom, (CullMode Cull, bool Points, bool Blend, bool Depth, bool Solid, bool Masked) faces, ShadowKind shadow, in Matrix4x4 viewProjection,
        ScissorRect? scissor, Vector4 subsurface = default, float thickness = 0, ShaderProgram? program = null, bool keeps = false, float? reach = null)
    {
        _batches.Add(new Batch
        {
            Mesh = mesh, Set = set, Custom = custom, Program = program, KeepsPositions = keeps, LightReach = reach, Group = -1, Cull = faces.Cull, Points = faces.Points, Blend = faces.Blend, Depth = faces.Depth, Solid = faces.Solid, Masked = faces.Masked, Shadow = shadow, ViewProjection = viewProjection,
            Scissor = scissor, Subsurface = subsurface, Thickness = thickness,
            Count = custom >= 0 ? 1u : 0u,
        });
        return _batches.Count - 1;
    }

    // A draw's parts' thickness where it scatters, so draws that differ only where nothing scatters share a batch.
    private static float ThicknessOf(in ModelDraw draw) => draw.Subsurface.W > 0 ? draw.SubsurfaceThickness : 0;

    private int Join(GpuMeshes.Entry mesh, (int Mesh, IDescriptorSet? Set, (CullMode Cull, bool Points, bool Blend, bool Depth, bool Solid, bool Masked) Faces, ShadowKind Shadow, Matrix4x4 ViewProjection, ScissorRect? Scissor, Vector4 Subsurface, float Thickness) key)
    {
        if (!_batchOf.TryGetValue(key, out var index))
            _batchOf[key] = index = AddBatch(mesh, key.Set, -1, key.Faces, key.Shadow, key.ViewProjection, key.Scissor, key.Subsurface, key.Thickness);
        Grow(index);
        return index;
    }

    private void Grow(int index)
    {
        var batch = _batches[index];
        batch.Count++;
        _batches[index] = batch;
    }
}

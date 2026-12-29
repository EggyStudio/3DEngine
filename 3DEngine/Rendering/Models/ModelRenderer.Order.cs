using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine;

// The batches a frame's draws are gathered into, and the order the model pass draws a view's
// batches in, those the view sees planned with the pipeline each draws with before any is drawn.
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

    // A batch the view sees, by its index in the view's batches, with what it is drawn with, and
    // the pipeline its depth is drawn with first where the pass draws it so.
    private readonly record struct Planned(int Batch, IPipeline Pipeline, ShaderProgram? Program, Streams Streams, StreamFeed? Feed, bool Positions,
        IPipeline? Depth);

    private readonly List<Planned> _planned = [];

    // Plans a batch the view sees, in a call of its own, so the copy of the plan, which the
    // compiler makes through the wide registers, ends in its own code's clearing of their upper
    // halves before the pass records.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Plan(int batch, IPipeline pipeline, ShaderProgram? program, Streams streams, in StreamFeed? feed, bool positions, IPipeline? depth) =>
        _planned.Add(new Planned(batch, pipeline, program, streams, feed, positions, depth));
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

    private int AddBatch(GpuMeshes.Entry mesh, IDescriptorSet? set, int custom, (CullMode Cull, bool Points, bool Blend, bool Depth, bool Solid, bool Masked, bool OffDepth) faces, ShadowKind shadow, in Matrix4x4 viewProjection,
        ScissorRect? scissor, Vector4 subsurface = default, float thickness = 0, ShaderProgram? program = null, bool keeps = false, float? reach = null, CullMode leftOutFirst = CullMode.None)
    {
        _batches.Add(new Batch
        {
            Mesh = mesh, Set = set, Custom = custom, Program = program, KeepsPositions = keeps, LightReach = reach, Group = -1, Cull = faces.Cull, Points = faces.Points, Blend = faces.Blend, Depth = faces.Depth, Solid = faces.Solid, Masked = faces.Masked, OffDepth = faces.OffDepth, LeftOutFirst = leftOutFirst, Shadow = shadow, ViewProjection = viewProjection,
            Scissor = scissor, Subsurface = subsurface, Thickness = thickness,
            Count = custom >= 0 ? 1u : 0u,
        });
        return _batches.Count - 1;
    }

    // A draw's parts' thickness where it scatters, so draws that differ only where nothing scatters share a batch.
    private static float ThicknessOf(in ModelDraw draw) => draw.Subsurface.W > 0 ? draw.SubsurfaceThickness : 0;

    private int Join(GpuMeshes.Entry mesh, (int Mesh, IDescriptorSet? Set, (CullMode Cull, bool Points, bool Blend, bool Depth, bool Solid, bool Masked, bool OffDepth) Faces, ShadowKind Shadow, Matrix4x4 ViewProjection, ScissorRect? Scissor, Vector4 Subsurface, float Thickness) key)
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

    // Draws of the pass's own shader gather by mesh and set, and a draw with a shader of its own
    // is a batch alone. With shadowKinds, a batch holds draws that cast the same kind of shadow.
    private void GatherFor(int target, IGraphicsDevice gfx, ModelDrawList draws, GpuMeshes meshes, GpuTextures textures, ShaderStore? store,
        bool shadowKinds) =>
        Gather(draws.Span, draws.Groups, meshes, (in ModelDraw draw) =>
            draw.Target != target ? (Kind.Skip, null, null, false, null)
            : draw.Shader != 0 && store?.Lookup(draw.Shader) is ({ } program, var keeps, var reach) ? (Kind.Alone, null, program, keeps, reach)
            : (Kind.Batched, MaterialSet(gfx, textures, draw), null, false, null), keepOrderOfTranslucent: true, cullBackFaces: true, shadowKinds);

    // A view's batches and their instances, gathered and written on the first call of a frame.
    private View ViewBatches(int target, IGraphicsDevice gfx, ModelDrawList draws, GpuMeshes meshes, GpuTextures textures, ShaderStore? store,
        RenderOrigin origin)
    {
        _origin = origin;
        _seen.Use(origin, draws);
        if (!_views.TryGetValue(target, out var view))
        {
            // The views of render targets not drawn into over the set ring's frames are let go
            // before another is added.
            foreach (var old in _views.Where(v => v.Key != 0 && _frames - v.Value.Frame > SetRingFrames).Select(v => v.Key).ToArray())
                _views.Remove(old);
            _views[target] = view = new View();
        }
        if (view.Frame != _frames || view.Ring is null)
        {
            GatherFor(target, gfx, draws, meshes, textures, store, shadowKinds: true);
            (view.Ring, view.Offset) = WriteInstances(gfx, draws.Span, static (in ModelDraw draw) => Instance.Of(draw), draws.Groups);
            view.Batches.Clear();
            view.Batches.AddRange(_batches);
            view.Opaque = _opaqueBatches;
            if (view.Blocks.Length < _blockCount) view.Blocks = new Block[Math.Max(_blockCount, view.Blocks.Length * 2)];
            Array.Copy(_blocks, view.Blocks, _blockCount);
            view.Frame = _frames;
        }
        return view;
    }

    // A batch drawn into the shadow maps alone (ModelDraw.ShadowOnly) casts SolidAlone or
    // MaskedAlone, which the passes that draw a view or its depth pass over.
    private enum ShadowKind : byte { None, Solid, Masked, SolidAlone, MaskedAlone }

    private static bool IsMasked(ShadowKind kind) => kind is ShadowKind.Masked or ShadowKind.MaskedAlone;

    private static bool IsAlone(ShadowKind kind) => kind is ShadowKind.SolidAlone or ShadowKind.MaskedAlone;

    // What a draw is to one call. It is left out, a batch of its own, or batched with the draws
    // that share its mesh and set.
    private enum Kind { Skip, Alone, Batched }

    // A draw alone carries its shader's program, whether its vertex stage keeps the mesh's
    // positions and the reach the program said it reads the sun's light at, looked up once as the
    // draw is gathered.
    private delegate (Kind Kind, IDescriptorSet? Set, ShaderProgram? Program, bool Keeps, float? Reach) Classify(in ModelDraw draw);

    // Sorts this call's draws into batches, in the order each batch first appears. With
    // keepOrderOfTranslucent, a draw whose color has alpha below 255 waits until the opaque
    // batches are made and goes after them in its recorded place, joining the batch before it
    // only when that batch is translucent and shares its mesh and set. Where its mesh has both
    // sides and is not flat, each copy's back faces are drawn before its front ones and before the
    // next copy, so that no side hides another copy's, and one with a shader of its own joins none.
    // The depth pass of a shadow reads no color and keeps no order. With cullBackFaces, a
    // single-sided draw is batched apart, for the pipeline that leaves its back faces out. Each
    // group of finished instances is a batch of its own after the opaque draws' batches,
    // classified by its template.
    private void Gather(ReadOnlySpan<ModelDraw> draws, IReadOnlyList<InstanceGroup> groups, GpuMeshes meshes, Classify classify,
        bool keepOrderOfTranslucent, bool cullBackFaces = false, bool shadowKinds = false)
    {
        // By the shader and not its pipeline, which the first pass to draw a shadow or a depth
        // makes, since the frame's batches are gathered before either.
        var masks = !_shadowMaskSpv.IsEmpty;
        // A blended surface that is clear anywhere goes through the masked stage too, which drops
        // its shadow in a pattern as dense as it is opaque.
        ShadowKind ShadowOf(in ModelDraw draw) => !shadowKinds || !draw.CastsShadow ? ShadowKind.None
            : masks && (draw.AlphaMode == MaterialAlphaMode.Mask || draw.IsTranslucent) ? draw.ShadowOnly ? ShadowKind.MaskedAlone : ShadowKind.Masked
            : draw.ShadowOnly ? ShadowKind.SolidAlone : ShadowKind.Solid;

        _batches.Clear();
        _drawBatch.Clear();
        _batchOf.Clear();
        _classified.Clear();
        for (int i = 0; i < draws.Length; i++)
        {
            ref readonly var draw = ref draws[i];
            var (kind, set, program, keeps, reach) = classify(in draw);
            // A draw into the shadow maps alone that casts none is drawn nowhere.
            if (draw.ShadowOnly && ShadowOf(draw) == ShadowKind.None) kind = Kind.Skip;
            _classified.Add((kind, set, program, keeps, reach));
            // A mesh unloaded after its draw was recorded is skipped.
            if (kind == Kind.Skip || meshes.Get(draw.Mesh) is not { } mesh)
            {
                _drawBatch.Add(-1);
                continue;
            }
            if (keepOrderOfTranslucent && draw.IsTranslucent)
            {
                _drawBatch.Add(Translucent);
                continue;
            }
            var culled = FacesOf(in draw, cullBackFaces);
            var shadow = ShadowOf(draw);
            if (kind == Kind.Alone && i > 0 && _drawBatch[i - 1] >= 0 && SameAlone(draws, _batches[_drawBatch[i - 1]].Custom, i))
            {
                Grow(_drawBatch[i - 1]);
                _drawBatch.Add(_drawBatch[i - 1]);
                continue;
            }
            _drawBatch.Add(kind == Kind.Alone
                ? AddBatch(mesh, null, i, culled, shadow, draw.ViewProjection, draw.Scissor, program: program, keeps: keeps, reach: reach)
                : Join(mesh, (draw.Mesh, set, culled, shadow, draw.ViewProjection, draw.Scissor, draw.Subsurface, ThicknessOf(in draw))));
        }

        for (int g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            if (group.Count == 0) continue;
            var (kind, set, _, _, _) = classify(in group.Template);
            if (kind != Kind.Batched || group.Template.ShadowOnly && ShadowOf(group.Template) == ShadowKind.None || meshes.Get(group.Template.Mesh) is not { } mesh) continue;
            var index = AddBatch(mesh, set, -1, FacesOf(in group.Template, cullBackFaces), ShadowOf(group.Template), group.Template.ViewProjection, group.Template.Scissor,
                group.Template.Subsurface, ThicknessOf(in group.Template));
            _batches[index] = _batches[index] with { Group = g, Count = (uint)group.Count };
        }

        _opaqueBatches = _batches.Count;
        var last = (Mesh: -1, Set: (IDescriptorSet?)null, Faces: (CullMode.None, false, true, true, false, false, false), Shadow: ShadowKind.None, ViewProjection: default(Matrix4x4), Scissor: (ScissorRect?)null);
        var lastBatch = -1;
        for (int i = 0; i < draws.Length; i++)
        {
            if (_drawBatch[i] != Translucent) continue;
            ref readonly var draw = ref draws[i];
            var (kind, set, program, keeps, reach) = _classified[i];
            var mesh = meshes.Get(draw.Mesh)!;
            var culled = FacesOf(in draw, cullBackFaces);
            var shadow = ShadowOf(draw);
            var sided = culled.Cull == CullMode.None && !culled.Points && !mesh.Flat;
            // The front faces wait for the back ones, or the back ones where the draw's matrix
            // mirrors the mesh, which turns its winding round.
            var leftOutFirst = !sided ? CullMode.None : draw.World.GetDeterminant() < 0 ? CullMode.Back : CullMode.Front;
            if (kind == Kind.Alone)
            {
                if (leftOutFirst == CullMode.None && i > 0 && _drawBatch[i - 1] >= 0 && SameAlone(draws, _batches[_drawBatch[i - 1]].Custom, i))
                {
                    Grow(_drawBatch[i - 1]);
                    _drawBatch[i] = _drawBatch[i - 1];
                }
                else _drawBatch[i] = AddBatch(mesh, null, i, culled, shadow, draw.ViewProjection, draw.Scissor, program: program, keeps: keeps, reach: reach, leftOutFirst: leftOutFirst);
                lastBatch = -1;
                continue;
            }
            if (lastBatch < 0 || last != (draw.Mesh, set, culled, shadow, draw.ViewProjection, draw.Scissor))
            {
                lastBatch = AddBatch(mesh, set, -1, culled, shadow, draw.ViewProjection, draw.Scissor, leftOutFirst: leftOutFirst);
                last = (draw.Mesh, set, culled, shadow, draw.ViewProjection, draw.Scissor);
            }
            else if (sided)
            {
                // A second copy joins, and one draw then draws each copy's sides in their order.
                ref var joined = ref CollectionsMarshal.AsSpan(_batches)[lastBatch];
                (joined.LeftOutFirst, joined.Sided) = (CullMode.None, true);
            }
            Grow(lastBatch);
            _drawBatch[i] = lastBatch;
        }
    }

    // Whether a draw with a shader of its own is drawn with the same values as the batch's first
    // draw, as the copies DrawMeshInstanced records are, sharing one snapshot of the shader's
    // uniforms and textures, so it joins that batch as one more instance.
    private static bool SameAlone(ReadOnlySpan<ModelDraw> draws, int first, int i)
    {
        if (first < 0) return false;
        ref readonly var a = ref draws[first];
        ref readonly var b = ref draws[i];
        return a.Shader == b.Shader && a.Mesh == b.Mesh && a.Target == b.Target && a.ViewProjection == b.ViewProjection && a.Scissor == b.Scissor && a.DoubleSided == b.DoubleSided
            && a.CastsShadow == b.CastsShadow && a.ShadowOnly == b.ShadowOnly && a.AlphaMode == b.AlphaMode && a.IsTranslucent == b.IsTranslucent
            && a.Texture == b.Texture && a.NormalMap == b.NormalMap && a.MetallicRoughnessMap == b.MetallicRoughnessMap
            && a.EmissiveMap == b.EmissiveMap && a.OcclusionMap == b.OcclusionMap
            && a.CullFront == b.CullFront && a.Points == b.Points && a.ColorBlend == b.ColorBlend && a.DepthWrite == b.DepthWrite
            && ReferenceEquals(a.Uniforms, b.Uniforms) && ReferenceEquals(a.ShaderTextures, b.ShaderTextures);
    }
}

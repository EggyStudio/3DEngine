using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine;

internal sealed partial class ModelRenderer
{
    /// <summary>
    /// Whether the fill leaves out the casters inside the part of the last counted cascade's tile
    /// no surface reads the fill from (FillHole), on unless a test draws the fill whole to set
    /// beside it.
    /// </summary>
    internal bool CutsFill { get; set; } = true;

    /// <summary>Whether the last fill drawn left out the casters of that part.</summary>
    internal bool FillCut { get; private set; }

    // A box a view of the frame may draw a surface the sun lights in, against the frame's origin,
    // and how far past it in every way the surface reads the light, the field's widest cell and the
    // reach its shader said. A box of one draw in parts keeps the draw's world matrix and the
    // mesh's parts, so a box that fails the test is tested again in its groups and runs.
    private readonly record struct Receiver(Vector3 Min, Vector3 Max, float Reach, Matrix4x4 World, GpuMeshes.MeshParts? Parts);

    // The frame's receivers, gathered by the first fill the frame draws, and whether a surface may
    // read the light where no box bounds it, which draws every fill of the frame whole.
    private readonly List<Receiver> _receivers = [];
    private long _receiversFrame = -1;
    private bool _receiversUnbounded;

    // The planes FillHole gives, four floats each, kept for the fill's pass to test by.
    private readonly float[] _fillHole = new float[16];

    // The texels of the fill a reader's taps reach from the point it reads at, either side, the
    // four by four filter's two, or the penumbra's widest search and the texel its gather takes
    // beside it (penumbra.slang, MostTexels).
    private const float FillTaps = 2, SoftFillTaps = 25;

    // How far toward the edge of the last counted cascade's tile, as a share of its half width, a
    // point reads that cascade alone, without the next blended in (lightReachingPlaced), its edge
    // within 0.8 of the 0.995 the tile holds.
    private const float AloneInTile = 0.8f * 0.995f;

    // Gathers the boxes of every instance and part any view of the frame may draw, the window's and
    // each render target's, before any view's own cull, so the probes' faces and the mirrored view,
    // which draw a view's batches through cameras of their own, are among them. A draw made for the
    // shadows alone is drawn by no view and lights nothing. A batch with no box, one drawn by a
    // program's shader that said no reach, and a lit particle, which the frame holds no box of,
    // leave the frame's receivers unbounded.
    private void GatherReceivers(RenderWorld renderWorld, GraphicsDevice device, ModelDrawList draws, GpuMeshes meshes, GpuTextures textures)
    {
        if (_receiversFrame == _frames) return;
        _receiversFrame = _frames;
        _receivers.Clear();
        _receiversUnbounded = renderWorld.TryGet<RenderParticles>() is { } particles && particles.Emitters.Exists(e => e.Emitter.Lit);
        var (store, cell) = (renderWorld.TryGet<ShaderStore>(), WidestCell(renderWorld));
        var targets = draws.Targets();
        for (int t = -1; t < targets.Count && !_receiversUnbounded; t++)
        {
            var view = ViewBatches(t < 0 ? 0 : targets[t], device, draws, meshes, textures, store, renderWorld.TryGet<RenderOrigin>());
            foreach (ref readonly var batch in CollectionsMarshal.AsSpan(view.Batches))
                if (!IsAlone(batch.Shadow) && batch.Count > 0 && !AddReceivers(batch, view.Blocks, cell))
                {
                    _receiversUnbounded = true;
                    break;
                }
        }
    }

    // Adds a batch's boxes to the frame's receivers, each of its blocks', a block of one draw in
    // parts with the mesh's parts, each with the reach its surface reads the light at, none for a
    // shader that reads none of the light, and answers whether boxes bound the batch.
    private bool AddReceivers(in Batch batch, Block[] blocks, float cell)
    {
        var said = batch.Custom < 0 ? 0 : batch.LightReach;
        if (said == ShaderStore.ReadsNoLight) return true;
        if (said is not { } reach || batch.BlockCount == 0) return false;
        for (int i = batch.BlockStart; i < batch.BlockStart + batch.BlockCount; i++)
        {
            ref readonly var block = ref blocks[i];
            if (!IsFinite(block.Min) || !IsFinite(block.Max)) return false;
            _receivers.Add(new Receiver(block.Min, block.Max, cell + reach, batch.World, batch.InParts ? batch.Mesh.Parts : null));
        }
        return true;
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    // The widest cell of the scene's field, its far cascade's or its last counted one's, each twice
    // as wide as the one before, the most groundReachedPlaced moves a point by, or 0 without a
    // field.
    private static float WidestCell(RenderWorld renderWorld) =>
        renderWorld.TryGet<SceneFieldRenderer>()?.Plan is { } plan ? MathF.Max(plan.FarCell, plan.CellSize * (1 << (plan.Counted - 1))) : 0;

    // The four planes of the part of the fill no reader takes from, in the frame's space as the
    // fill's casters are tested, or null where the fill is drawn whole.
    //
    // A point reads the fill only where the last counted cascade does not hold it alone, past the
    // inner square of its tile or before or beyond its depth range, each read moving the point a
    // texel and a half of that cascade off its surface (cascadeReachedPlaced). A reader past the
    // square, moved by the fill's texel and a half, lies no nearer the square's middle than the
    // difference of the two, and its taps reach FillTaps texels of the fill from there, so a caster
    // whose box lies inside the square shrunk by both is read by none of them. That holds only
    // where no point inside the square lies before or beyond the cascade's depth range, so each of
    // the frame's receivers, grown by the reach of its readers and the texel and a half, is placed
    // in the cascade's space, and one inside the square's prism that passes either depth plane
    // draws the fill whole. A sixteenth of a texel of each is added to every margin, for the
    // rounding of the GPU's sums against these.
    private float[]? FillHole(FrameShadow shadow, bool soft)
    {
        if (!CutsFill || _receiversUnbounded || shadow.Fill is not { } fill || shadow.Cascades.Count == 0) return null;
        var (last, texel) = shadow.Cascades[^1];
        var slack = (texel + fill.Texel) / 16;
        var margin = (soft ? SoftFillTaps : FillTaps) * fill.Texel + 1.5f * MathF.Abs(fill.Texel - texel) + slack;
        // The cascade's tile spans 2 of its clip space over TileSize of its texels.
        var half = AloneInTile - margin * 2 / (texel * shadow.TileSize);
        if (half <= 0) return null;
        foreach (var receiver in _receivers)
            if (!Holds(last, receiver, 1.5f * texel + slack)) return null;

        // The planes x and y at either side of the shrunk square, as (normal, distance) with the
        // inside where the sum is not negative, from the cascade's view-projection, which takes
        // row vectors to clip space.
        var x = new Vector4(last.M11, last.M21, last.M31, last.M41);
        var y = new Vector4(last.M12, last.M22, last.M32, last.M42);
        var w = new Vector4(last.M14, last.M24, last.M34, last.M44);
        Span<Vector4> sides = [half * w - x, half * w + x, half * w - y, half * w + y];
        for (int p = 0; p < 4; p++)
            (_fillHole[4 * p], _fillHole[4 * p + 1], _fillHole[4 * p + 2], _fillHole[4 * p + 3]) = (sides[p].X, sides[p].Y, sides[p].Z, sides[p].W);
        return _fillHole;
    }

    // Whether a receiver's box, grown by its reach and `grown` more in every way, keeps every point
    // inside the cascade's square within its depth range, tested again in its groups and then its
    // runs where it is in parts and its box does not.
    private static bool Holds(in Matrix4x4 cascade, in Receiver receiver, float grown)
    {
        var by = new Vector3(receiver.Reach + grown);
        if (Holds(cascade, receiver.Min - by, receiver.Max + by)) return true;
        if (receiver.Parts is not { } parts) return false;
        var (runs, groups) = parts;
        for (int g = 0; g < groups.Length; g++)
        {
            var (min, max) = Boxed(receiver.World, groups[g].Min, groups[g].Max);
            if (Holds(cascade, min - by, max + by)) continue;
            var end = Math.Min(runs.Length, (g + 1) * GpuMeshes.RunsInGroup);
            for (int i = g * GpuMeshes.RunsInGroup; i < end; i++)
            {
                (min, max) = Boxed(receiver.World, runs[i].Min, runs[i].Max);
                if (!Holds(cascade, min - by, max + by)) return false;
            }
        }
        return true;
    }

    // A box placed by a matrix that keeps w, its middle placed and each half width the sum of the
    // box's half widths along the matrix's rows (Arvo), as Enclose places a mesh's.
    private static (Vector3 Min, Vector3 Max) Boxed(in Matrix4x4 m, Vector3 min, Vector3 max)
    {
        var middle = Vector3.Transform((min + max) / 2, m);
        var half = (max - min) / 2;
        var reach = new Vector3(
            MathF.Abs(m.M11) * half.X + MathF.Abs(m.M21) * half.Y + MathF.Abs(m.M31) * half.Z,
            MathF.Abs(m.M12) * half.X + MathF.Abs(m.M22) * half.Y + MathF.Abs(m.M32) * half.Z,
            MathF.Abs(m.M13) * half.X + MathF.Abs(m.M23) * half.Y + MathF.Abs(m.M33) * half.Z);
        return (middle - reach, middle + reach);
    }

    // Whether a box in the frame's space, placed in the cascade's clip space, lies wholly past its
    // inner square or within its depth range.
    private static bool Holds(in Matrix4x4 cascade, Vector3 min, Vector3 max)
    {
        var (lo, hi) = Boxed(cascade, min, max);
        return lo.X > AloneInTile || hi.X < -AloneInTile || lo.Y > AloneInTile || hi.Y < -AloneInTile || lo.Z >= 0 && hi.Z <= 1;
    }
}

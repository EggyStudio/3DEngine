using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace Engine;

internal sealed partial class ModelRenderer
{
    // The boxes of a segment's blocks, each around the spheres its instances' meshes fill, the
    // mesh's sphere moved by the world matrix and its radius grown by the matrix's largest scale,
    // against the frame's origin, as the passes' planes are found.
    private static void Bound(Instance[] items, int count, int at, (Vector3 Center, float Radius) sphere, Block[] blocks, int firstBlock,
        RenderOrigin origin)
    {
        for (int start = 0, b = firstBlock; start < count; start += BlockSize, b++)
        {
            var end = Math.Min(count, start + BlockSize);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            if (float.IsPositiveInfinity(sphere.Radius))
                (min, max) = (new Vector3(float.NegativeInfinity), new Vector3(float.PositiveInfinity));
            else
                for (int i = start; i < end; i++)
                {
                    var instance = Against(items[i], origin);
                    var c = new Vector4(sphere.Center, 1);
                    var center = new Vector3(Vector4.Dot(instance.WorldX, c), Vector4.Dot(instance.WorldY, c), Vector4.Dot(instance.WorldZ, c));
                    // The length of each of the mesh's axes once placed, the largest of which grows the sphere.
                    var x = new Vector3(instance.WorldX.X, instance.WorldY.X, instance.WorldZ.X).LengthSquared();
                    var y = new Vector3(instance.WorldX.Y, instance.WorldY.Y, instance.WorldZ.Y).LengthSquared();
                    var z = new Vector3(instance.WorldX.Z, instance.WorldY.Z, instance.WorldZ.Z).LengthSquared();
                    var radius = new Vector3(sphere.Radius * MathF.Sqrt(MathF.Max(x, MathF.Max(y, z))));
                    min = Vector3.Min(min, center - radius);
                    max = Vector3.Max(max, center + radius);
                }
            blocks[b] = new Block { First = (uint)(at + start), Count = (uint)(end - start), Min = min, Max = max };
        }
    }

    // Grows a block to hold a mesh's box placed by a world matrix, the box's middle placed and
    // each half width the sum of the box's half widths along the matrix's rows (Arvo), so a mesh
    // moved without turning keeps a box as tight as its own.
    private static void Enclose(ref Block block, in Matrix4x4 world, Vector3 min, Vector3 max)
    {
        var middle = Vector3.Transform((min + max) / 2, world);
        var half = (max - min) / 2;
        var reach = new Vector3(
            MathF.Abs(world.M11) * half.X + MathF.Abs(world.M21) * half.Y + MathF.Abs(world.M31) * half.Z,
            MathF.Abs(world.M12) * half.X + MathF.Abs(world.M22) * half.Y + MathF.Abs(world.M32) * half.Z,
            MathF.Abs(world.M13) * half.X + MathF.Abs(world.M23) * half.Y + MathF.Abs(world.M33) * half.Z);
        block.Min = Vector3.Min(block.Min, middle - reach);
        block.Max = Vector3.Max(block.Max, middle + reach);
    }

    // The four side planes of a view, as (normal, distance) with the inside where the sum is not
    // negative, from a view-projection that takes row vectors to clip space (Gribb and Hartmann).
    internal static (Vector4 Left, Vector4 Right, Vector4 Bottom, Vector4 Top) Planes(in Matrix4x4 m)
    {
        var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
        return (w + x, w - x, w + y, w - y);
    }

    internal static bool Outside(Vector4 plane, Vector3 min, Vector3 max)
    {
        // The corner of the box farthest along the plane's normal.
        var far = new Vector3(plane.X >= 0 ? max.X : min.X, plane.Y >= 0 ? max.Y : min.Y, plane.Z >= 0 ? max.Z : min.Z);
        return plane.X * far.X + plane.Y * far.Y + plane.Z * far.Z + plane.W < 0;
    }

    /// <summary>
    /// Whether a view through <paramref name="viewProjection"/> may see a box, by its four side
    /// planes, and by its far plane too for a light's pass (<paramref name="light"/>), and its near
    /// one where the pass clips depth there (<paramref name="clipsNear"/>).
    /// </summary>
    internal static bool Seen(in Matrix4x4 viewProjection, Vector3 min, Vector3 max, bool light = false, bool clipsNear = true) =>
        new Frustum(viewProjection, viewProjection, light, clipsNear).Sees(min, max);

    // Where a box lies against the planes a pass leaves a mesh drawn in parts out by.
    internal enum BoxSide { Outside, Across, Inside }

    /// <summary>
    /// Where a box in a mesh's space, the mesh placed by <paramref name="world"/>, lies against the
    /// planes <see cref="Seen"/> tests by, as a pass finds it for a mesh drawn in parts.
    /// </summary>
    internal static BoxSide SideOf(in Matrix4x4 viewProjection, in Matrix4x4 world, Vector3 min, Vector3 max, bool light = false,
        bool clipsNear = true) =>
        new Frustum(viewProjection, viewProjection, light, clipsNear).Place(world, min, max);

    /// <summary>
    /// Where a box in the frame's space lies against the planes <see cref="Seen"/> tests by, as a
    /// pass first finds it for the block of a mesh drawn in parts.
    /// </summary>
    internal static BoxSide SideOf(in Matrix4x4 viewProjection, Vector3 min, Vector3 max, bool light = false, bool clipsNear = true) =>
        new Frustum(viewProjection, viewProjection, light, clipsNear).Side(min, max);

    // The planes a pass leaves blocks out by, made once for each view-projection it draws through.
    // A camera's pass uses the four sides alone, so its depth convention never leaves out what it
    // draws. A light's pass (depth) also leaves out a block past its far plane, Vulkan keeping
    // depths up to w. A shadow map clamps a depth before its near plane onto it, so a caster nearer
    // the light than a cascade's box still shadows what the box holds, which at a low sun is ground
    // far along the light from the cascade's slice of the view, and such a block is left out only
    // where the device clips there instead (clipsNear).
    //
    // A class, made by a pass where its view changes, with the view as the batches carry it, so the
    // passes that record the driver's calls hold it by reference and copy none of its planes through
    // the CPU's wide registers between those calls, which the driver's code would then run after with
    // their upper halves in use. Its constructor is kept a call of its own, whose copies the
    // compiler's code ends by clearing those halves.
    //
    // A pass may also leave out what lies wholly inside a hole, a prism of four planes inside the
    // view (FillHole), as the fill leaves out the casters no reader takes from it. A box inside
    // every plane of the hole is outside the pass, one outside any of them is as the view finds it,
    // and one across the hole's side is tested again in its groups and runs.
    private sealed class Frustum
    {
        private readonly Vector4 _left, _right, _bottom, _top, _near, _far;
        private readonly bool _depth, _clipsNear;
        private readonly Matrix4x4 _from;
        // The planes Sees tests by, four floats each, and those a mesh drawn in parts crosses,
        // taken into its space by Place.
        private readonly float[] _planes;
        private readonly float[] _placed = new float[24];
        private int _placedCount;
        // The hole's four planes, four floats each, or null for a pass without one, and those of
        // them a mesh drawn in parts crosses, taken into its space by Place, where its box lies
        // partly inside the hole.
        private readonly float[]? _hole;
        private readonly float[] _placedHole = new float[16];
        private int _placedHoleCount;
        private bool _holeCrossed;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Frustum(in Matrix4x4 viewProjection, in Matrix4x4 from, bool depth, bool clipsNear = true, float[]? hole = null)
        {
            (_left, _right, _bottom, _top) = Planes(viewProjection);
            _near = new Vector4(viewProjection.M13, viewProjection.M23, viewProjection.M33, viewProjection.M43);
            _far = new Vector4(viewProjection.M14, viewProjection.M24, viewProjection.M34, viewProjection.M44) - _near;
            (_depth, _clipsNear, _from, _hole) = (depth, clipsNear, from, hole);
            Span<Vector4> planes = [_left, _right, _bottom, _top, _far, _near];
            _planes = new float[(!depth ? 4 : clipsNear ? 6 : 5) * 4];
            for (int p = 0; p < _planes.Length / 4; p++)
                (_planes[4 * p], _planes[4 * p + 1], _planes[4 * p + 2], _planes[4 * p + 3]) = (planes[p].X, planes[p].Y, planes[p].Z, planes[p].W);
        }

        // Whether it was made for a view as the batches carry it.
        public bool IsOf(in Matrix4x4 view) => _from == view;

        public bool Sees(Vector3 min, Vector3 max) =>
            !(Outside(_left, min, max) || Outside(_right, min, max) || Outside(_bottom, min, max) || Outside(_top, min, max)
              || _depth && (_clipsNear && Outside(_near, min, max) || Outside(_far, min, max)))
            && (_hole is null || SideBy(_hole, 4, min, max) != BoxSide.Inside);

        // Where a box in the frame's space lies against the planes Sees tests it by.
        public BoxSide Side(Vector3 min, Vector3 max)
        {
            var side = SideBy(_planes, _planes.Length / 4, min, max);
            return side == BoxSide.Outside || _hole is null ? side : Holed(side, SideBy(_hole, 4, min, max));
        }

        // Where a box lies, given where it lies against the view's planes and against the hole's.
        private static BoxSide Holed(BoxSide side, BoxSide hole) =>
            hole == BoxSide.Inside ? BoxSide.Outside : hole == BoxSide.Across ? BoxSide.Across : side;

        // Where a group of a mesh's runs lies against the planes Place last kept, in the mesh's
        // space.
        public BoxSide SidePlaced(in GpuMeshes.MeshPart group)
        {
            var side = SideBy(_placed, _placedCount, group.Min, group.Max);
            return side == BoxSide.Outside || !_holeCrossed ? side : Holed(side, SideBy(_placedHole, _placedHoleCount, group.Min, group.Max));
        }

        // Where a box lies against the first count planes of four floats each, by its corners
        // furthest along and against each plane's normal.
        private static BoxSide SideBy(float[] planes, int count, Vector3 min, Vector3 max)
        {
            var side = BoxSide.Inside;
            for (int at = 0; at < 4 * count; at += 4)
            {
                float x = planes[at], y = planes[at + 1], z = planes[at + 2], w = planes[at + 3];
                if (x * (x >= 0 ? max.X : min.X) + y * (y >= 0 ? max.Y : min.Y) + z * (z >= 0 ? max.Z : min.Z) + w < 0)
                    return BoxSide.Outside;
                if (x * (x >= 0 ? min.X : max.X) + y * (y >= 0 ? min.Y : max.Y) + z * (z >= 0 ? min.Z : max.Z) + w < 0)
                    side = BoxSide.Across;
            }
            return side;
        }

        // Takes the planes Sees tests by into the space of a mesh placed by a world matrix, each
        // plane's floats against the matrix's rows, since the matrix takes row vectors, and answers
        // where the mesh's box lies against them, by its corners furthest along and against each
        // plane's normal. It keeps the planes the box crosses, so a group's box and a run's are
        // tested by those alone (SidePlaced, SeesPlaced). The hole's planes are taken in the same
        // way, a box inside them all outside the pass, and those the box crosses kept where it lies
        // partly inside the hole, since a group or a run lies inside every plane of the hole the
        // box lies inside.
        public BoxSide Place(in Matrix4x4 world, Vector3 min, Vector3 max)
        {
            _placedCount = 0;
            (_placedHoleCount, _holeCrossed) = (0, false);
            var (planes, placed) = (_planes, _placed);
            for (int at = 0; at < planes.Length; at += 4)
            {
                float a = planes[at], b = planes[at + 1], c = planes[at + 2], d = planes[at + 3];
                float x = world.M11 * a + world.M12 * b + world.M13 * c + world.M14 * d;
                float y = world.M21 * a + world.M22 * b + world.M23 * c + world.M24 * d;
                float z = world.M31 * a + world.M32 * b + world.M33 * c + world.M34 * d;
                float w = world.M41 * a + world.M42 * b + world.M43 * c + world.M44 * d;
                if (x * (x >= 0 ? max.X : min.X) + y * (y >= 0 ? max.Y : min.Y) + z * (z >= 0 ? max.Z : min.Z) + w < 0)
                    return BoxSide.Outside;
                if (x * (x >= 0 ? min.X : max.X) + y * (y >= 0 ? min.Y : max.Y) + z * (z >= 0 ? min.Z : max.Z) + w >= 0)
                    continue;
                var to = 4 * _placedCount++;
                (placed[to], placed[to + 1], placed[to + 2], placed[to + 3]) = (x, y, z, w);
            }
            if (_hole is { } hole)
            {
                var (kept, apart) = (_placedHole, false);
                for (int at = 0; at < hole.Length && !apart; at += 4)
                {
                    var (x, y, z, w) = PlacedPlane(world, hole, at);
                    apart = x * (x >= 0 ? max.X : min.X) + y * (y >= 0 ? max.Y : min.Y) + z * (z >= 0 ? max.Z : min.Z) + w < 0;
                    if (apart || x * (x >= 0 ? min.X : max.X) + y * (y >= 0 ? min.Y : max.Y) + z * (z >= 0 ? min.Z : max.Z) + w >= 0)
                        continue;
                    var to = 4 * _placedHoleCount++;
                    (kept[to], kept[to + 1], kept[to + 2], kept[to + 3]) = (x, y, z, w);
                }
                if (!apart && _placedHoleCount == 0) return BoxSide.Outside;
                _holeCrossed = !apart;
            }
            return _placedCount == 0 && !_holeCrossed ? BoxSide.Inside : BoxSide.Across;
        }

        // A plane of four floats at `at` taken into the space of a mesh placed by a world matrix.
        private static (float X, float Y, float Z, float W) PlacedPlane(in Matrix4x4 world, float[] planes, int at)
        {
            float a = planes[at], b = planes[at + 1], c = planes[at + 2], d = planes[at + 3];
            return (world.M11 * a + world.M12 * b + world.M13 * c + world.M14 * d,
                world.M21 * a + world.M22 * b + world.M23 * c + world.M24 * d,
                world.M31 * a + world.M32 * b + world.M33 * c + world.M34 * d,
                world.M41 * a + world.M42 * b + world.M43 * c + world.M44 * d);
        }

        // Whether the view may see a run's box in the mesh's space, by the planes Place last kept,
        // since a run lies inside the mesh's box and so inside every plane the box lies inside, and
        // the run does not lie wholly inside the hole.
        public bool SeesPlaced(in GpuMeshes.MeshPart run)
        {
            var (min, max) = (run.Min, run.Max);
            var planes = _placed;
            for (int at = 0; at < 4 * _placedCount; at += 4)
            {
                float x = planes[at], y = planes[at + 1], z = planes[at + 2];
                if (x * (x >= 0 ? max.X : min.X) + y * (y >= 0 ? max.Y : min.Y) + z * (z >= 0 ? max.Z : min.Z) + planes[at + 3] < 0)
                    return false;
            }
            return !_holeCrossed || SideBy(_placedHole, _placedHoleCount, min, max) != BoxSide.Inside;
        }

        // Whether the pass draws any of a batch, a batch with no blocks always, so a batch it draws
        // none of is passed over before its buffers are bound.
        public bool SeesAny(in Batch batch, Block[] blocks)
        {
            if (batch.BlockCount == 0) return true;
            for (int i = batch.BlockStart; i < batch.BlockStart + batch.BlockCount; i++)
                if (Sees(blocks[i].Min, blocks[i].Max)) return true;
            return false;
        }
    }

    // A call the cull of a batch makes, as the pass draws it. Where the batch's blocks are its
    // instances it draws instances from FirstInstance, each the whole of its indices, and where it
    // is drawn in parts its one instance's indices from FirstIndex. A mesh over shader buffers
    // takes the instances alone (DrawCounted).
    private readonly record struct SeenCall(uint IndexCount, uint Instances, uint FirstIndex, uint FirstInstance);

    // Where the cull of a batch puts the calls it makes, the pass they are drawn into or a list
    // the pass keeps to draw them from in more than one round.
    private interface ISeenCalls
    {
        void Add(in Batch batch, in SeenCall call);
    }

    private readonly struct DrawnCalls(TrackedRenderPass pass) : ISeenCalls
    {
        public void Add(in Batch batch, in SeenCall call) => DrawCall(pass, batch, call);
    }

    private readonly struct KeptCalls(List<SeenCall> kept) : ISeenCalls
    {
        public void Add(in Batch batch, in SeenCall call) => kept.Add(call);
    }

    private static void DrawCall(TrackedRenderPass pass, in Batch batch, in SeenCall call)
    {
        if (batch.Mesh.Counted is { } held) pass.DrawCounted(held.Count, held.Capacity, call.Instances, call.FirstInstance, held.First, held.CountOffset);
        else pass.DrawIndexed(call.IndexCount, call.Instances, call.FirstIndex, 0, call.FirstInstance);
    }

    // Draws the calls a cull of the batch kept, and answers how many there were.
    private static int DrawKept(TrackedRenderPass pass, in Batch batch, ReadOnlySpan<SeenCall> calls)
    {
        foreach (ref readonly var call in calls)
            DrawCall(pass, batch, call);
        return calls.Length;
    }

    // Draws a batch, the blocks a view sees as runs of calls and a batch with none as one, and
    // answers how many calls it made.
    private static int DrawSeen(TrackedRenderPass pass, in Batch batch, Block[] blocks, Frustum frustum)
    {
        var drawn = new DrawnCalls(pass);
        return Seen(ref drawn, batch, blocks, frustum);
    }

    // Draws a batch whose copies stand twice in the instances after its own (Batch.Sided), the
    // blocks a view sees as runs of calls, and answers how many calls it made. Each copy's far side
    // is drawn and then its near one, before the next copy.
    private int DrawSides(TrackedRenderPass pass, in Batch batch, Block[] blocks, Frustum frustum)
    {
        var kept = new KeptCalls(_kept);
        var start = _kept.Count;
        var made = Seen(ref kept, batch, blocks, frustum);
        var calls = CollectionsMarshal.AsSpan(_kept).Slice(start, made);
        var sides = batch.First + batch.Count;
        foreach (ref readonly var call in calls)
            DrawCall(pass, batch, call with { Instances = 2 * call.Instances, FirstInstance = sides + 2 * (call.FirstInstance - batch.First) });
        return made;
    }

    // Culls a batch, handing the calls for the blocks a view sees, as runs, and for a batch with
    // none, as one, to calls, and answers how many it handed. A mesh over shader buffers is drawn
    // by its count, without indices (DrawCounted). A batch of one draw in parts is drawn as the
    // runs of the parts the view sees, in the order of its indices.
    private static int Seen<TCalls>(ref TCalls calls, in Batch batch, Block[] blocks, Frustum frustum) where TCalls : struct, ISeenCalls
    {
        var indexCount = batch.Mesh.IndexCount;
        if (batch.BlockCount == 0)
        {
            calls.Add(batch, new SeenCall(indexCount, batch.Count, 0, batch.First));
            return 1;
        }
        if (batch.InParts) return SeenParts(ref calls, batch, blocks, frustum);

        int made = 0;
        uint runFirst = 0, runCount = 0;
        for (int i = batch.BlockStart; i < batch.BlockStart + batch.BlockCount; i++)
        {
            ref var block = ref blocks[i];
            var seen = frustum.Sees(block.Min, block.Max);
            block.Drawn |= seen;
            if (seen && runCount > 0 && runFirst + runCount == block.First)
            {
                runCount += block.Count;
                continue;
            }
            if (runCount > 0)
            {
                calls.Add(batch, new SeenCall(indexCount, runCount, 0, runFirst));
                made++;
            }
            (runFirst, runCount) = seen ? (block.First, block.Count) : (0u, 0u);
        }
        if (runCount > 0)
        {
            calls.Add(batch, new SeenCall(indexCount, runCount, 0, runFirst));
            made++;
        }
        return made;
    }

    // Culls the runs of a batch of one draw a view sees, handing those next to each other in its
    // indices to calls as one, and answers how many it handed. The block's box is tested first, as
    // a block of any batch is, a block the view holds wholly drawn whole in one call. A block the
    // view's edge crosses has the mesh's own box tested in its space (Frustum.Place), then each
    // group of runs by the planes the mesh's box crosses, a group inside them taken whole and
    // one they cross taken as the runs whose boxes they keep.
    private static int SeenParts<TCalls>(ref TCalls calls, in Batch batch, Block[] blocks, Frustum frustum) where TCalls : struct, ISeenCalls
    {
        ref var block = ref blocks[batch.BlockStart];
        var side = frustum.Side(block.Min, block.Max);
        if (side == BoxSide.Across)
        {
            var (min, max) = batch.Mesh.Box.GetValueOrDefault();
            side = frustum.Place(batch.World, min, max);
        }
        if (side == BoxSide.Outside) return 0;
        block.Drawn = true;
        if (side == BoxSide.Inside)
        {
            calls.Add(batch, new SeenCall(batch.Mesh.IndexCount, 1, 0, batch.First));
            return 1;
        }
        var (runs, groups) = batch.Mesh.Parts!;
        int made = 0;
        uint runFirst = 0, runCount = 0;
        for (int g = 0; g < groups.Length; g++)
        {
            ref readonly var group = ref groups[g];
            var groupSide = frustum.SidePlaced(group);
            if (groupSide == BoxSide.Inside)
                made += Join(ref calls, batch, ref runFirst, ref runCount, group.FirstIndex, group.IndexCount);
            if (groupSide != BoxSide.Across) continue;
            var end = Math.Min(runs.Length, (g + 1) * GpuMeshes.RunsInGroup);
            for (int i = g * GpuMeshes.RunsInGroup; i < end; i++)
            {
                ref readonly var run = ref runs[i];
                if (frustum.SeesPlaced(run)) made += Join(ref calls, batch, ref runFirst, ref runCount, run.FirstIndex, run.IndexCount);
            }
        }
        if (runCount > 0)
        {
            calls.Add(batch, new SeenCall(runCount, 1, runFirst, batch.First));
            made++;
        }
        return made;
    }

    // Adds a run of indices to the one held, which it continues, or hands the held one to calls
    // and holds it in its place, and answers the calls it handed.
    private static int Join<TCalls>(ref TCalls calls, in Batch batch, ref uint runFirst, ref uint runCount, uint first, uint count)
        where TCalls : struct, ISeenCalls
    {
        if (runCount > 0 && runFirst + runCount == first)
        {
            runCount += count;
            return 0;
        }
        var made = 0;
        if (runCount > 0)
        {
            calls.Add(batch, new SeenCall(runCount, 1, runFirst, batch.First));
            made = 1;
        }
        (runFirst, runCount) = (first, count);
        return made;
    }
}

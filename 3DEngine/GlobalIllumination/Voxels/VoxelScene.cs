using System.Numerics;
using RadianceCascades;

namespace Engine;

/// <summary>
/// A place among the regions of a level of the voxel store, counted in regions from the world's
/// origin or from the corner of the level's box.
/// </summary>
internal readonly record struct VoxelPlace(int X, int Y, int Z)
{
    public static VoxelPlace operator +(VoxelPlace a, VoxelPlace b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static VoxelPlace operator -(VoxelPlace a, VoxelPlace b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public int this[int axis] => axis == 0 ? X : axis == 1 ? Y : Z;

    /// <summary>The place <paramref name="by"/> regions along an axis.</summary>
    public static VoxelPlace Along(int axis, int by) => new(axis == 0 ? by : 0, axis == 1 ? by : 0, axis == 2 ? by : 0);

    /// <summary>The place of the region that holds a point, at regions of a width.</summary>
    public static VoxelPlace Of(Vector3 point, float side) =>
        new((int)MathF.Floor(point.X / side), (int)MathF.Floor(point.Y / side), (int)MathF.Floor(point.Z / side));

    public Vector3 AsVector3 => new(X, Y, Z);

    /// <summary>Whether it lies in a box some regions across.</summary>
    public bool Within(int across) => X >= 0 && Y >= 0 && Z >= 0 && X < across && Y < across && Z < across;

    /// <summary>Its number in a box some regions across, x first and then y and z.</summary>
    public int In(int across) => X + across * (Y + across * Z);

    /// <summary>The place of a number in a box some regions across.</summary>
    public static VoxelPlace At(int number, int across) => new(number % across, number / across % across, number / (across * across));
}

/// <summary>
/// A region a level of the voxel store is asked to fill, with the groups of triangles that may
/// reach it (<see cref="VoxelScene.Reach"/>).
/// </summary>
internal sealed class VoxelRegion(VoxelPlace place)
{
    /// <summary>All eight eighths of a region, a bit each.</summary>
    public const int Whole = 255;

    // The pieces past which a region is filled by fewer of its eighths at a time.
    private const double PiecesAtOnce = 1_000_000;

    private int _atOnce = 8;

    /// <summary>Its place, counted from the world's origin.</summary>
    public VoxelPlace Place { get; } = place;

    /// <summary>The groups of triangles that may reach it, each once.</summary>
    public List<int> Groups { get; } = [];

    /// <summary>
    /// About how many pieces the store cuts its triangles into, a cell of a triangle each.
    /// </summary>
    public double Pieces { get; set; }

    /// <summary>Whether rays find it as it is filled again, eighth by eighth.</summary>
    public bool Stands { get; set; }

    /// <summary>
    /// Whether its entry may hold faces, so it is filled where no triangle reaches it too.
    /// </summary>
    public bool Kept { get; set; }

    /// <summary>The eighths still to be filled, a bit each.</summary>
    public int Left { get; private set; } = Whole;

    /// <summary>How often a batch had no room for it.</summary>
    public int Refusals { get; private set; }

    /// <summary>
    /// The eighths the next batch fills, all of them where its pieces fit one batch.
    /// </summary>
    public int Next
    {
        get
        {
            var most = _atOnce;
            for (var pieces = Pieces; pieces > PiecesAtOnce && most > 1; pieces /= 2) most /= 2;
            var eighths = 0;
            for (int k = 0; k < 8 && BitOperations.PopCount((uint)eighths) < most; k++) eighths |= Left & 1 << k;
            return eighths;
        }
    }

    /// <summary>About how many pieces the next batch cuts for it.</summary>
    public double NextPieces => Pieces * BitOperations.PopCount((uint)Next) / 8;

    /// <summary>Counts eighths as filled.</summary>
    public void Fill(int eighths)
    {
        Left &= ~eighths;
        Kept = true;
    }

    /// <summary>
    /// Asks for all of its eighths again, half as many at once where a batch had no room for
    /// them.
    /// </summary>
    public void Again(bool refused)
    {
        Left = Whole;
        if (!refused) return;
        (Stands, Refusals, _atOnce) = (false, Refusals + 1, Math.Max(1, _atOnce / 2));
    }
}

/// <summary>
/// The still meshes the voxel store is filled from, each copy's triangles in groups of 64 with
/// their boxes in the world, by which the groups that reach a region are found.
/// </summary>
internal sealed class VoxelScene
{
    /// <summary>
    /// A mesh where it stands, its color as it sends light back (<see cref="SentColor"/>), the
    /// part of its faces its texture leaves standing, and whether both sides of a face are drawn.
    /// </summary>
    internal readonly record struct Copy(int Mesh, ModelVertex[] Vertices, uint[] Indices, Matrix4x4 World, Vector3 Color, float Stands, bool Both)
    {
        public int Triangles => Indices.Length / 3;

        /// <summary>The box about its vertices in the world.</summary>
        public SceneFieldPlan.Box Box()
        {
            var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var vertex in Vertices)
            {
                var place = Vector3.Transform(vertex.Position, World);
                (low, high) = (Vector3.Min(low, place), Vector3.Max(high, place));
            }
            return new SceneFieldPlan.Box(low, high);
        }
    }

    /// <summary>
    /// The floats of a copy's four rows, as <c>gi_voxel_fill.slang</c> reads them.
    /// </summary>
    public const int CopyFloats = 16;

    /// <summary>The uints of a triangle's corners, four a corner.</summary>
    public const int TriangleUints = 12;

    private const int GroupTriangles = VoxelBatch.ChunkTriangles;

    // The groups a run holds, whose box is met before theirs.
    private const int RunGroups = 16;

    // The pieces a triangle is cut into for each cell's face of its area, and beside them, and
    // those a region costs by itself, as batches over streets and rooms were counted.
    private const double PiecesAFace = 2.4, PiecesATriangle = 2.25, PiecesARegion = 300;

    private readonly record struct Group(Vector3 Low, Vector3 High, float Area, int Copy, int Start, int Triangles);

    private readonly record struct Run(Vector3 Low, Vector3 High, int First, int Groups);

    private readonly Copy[] _copies;
    private readonly int[] _firsts;
    private readonly Group[] _groups;
    private readonly Run[] _runs;

    // A mesh's first triangle by its arrays, since the parts of a figure share their vertices.
    private readonly Dictionary<(ModelVertex[], uint[]), int> _firstOf = [];

    /// <summary>
    /// Takes the still meshes, their corners in the order <paramref name="before"/> has them
    /// where it holds each of their meshes.
    /// </summary>
    public VoxelScene(IReadOnlyList<Copy> copies, VoxelScene? before = null)
    {
        _copies = [.. copies];
        _firsts = new int[_copies.Length];
        if (before is not null && _copies.All(copy => before._firstOf.ContainsKey((copy.Vertices, copy.Indices))))
        {
            KeepsMeshes = true;
            (Meshes, Triangles, _firstOf) = (before.Meshes, before.Triangles, before._firstOf);
        }
        var (groups, runs) = (0, 0);
        var at = new (int Group, int Run)[_copies.Length];
        for (int c = 0; c < _copies.Length; c++)
        {
            ref readonly var copy = ref _copies[c];
            if (!_firstOf.TryGetValue((copy.Vertices, copy.Indices), out var first))
            {
                _firstOf[(copy.Vertices, copy.Indices)] = first = Triangles;
                Triangles += copy.Triangles;
                Meshes.Add(copy);
            }
            (_firsts[c], at[c]) = (first, (groups, runs));
            var many = (copy.Triangles + GroupTriangles - 1) / GroupTriangles;
            groups += many;
            runs += (many + RunGroups - 1) / RunGroups;
        }
        (_groups, _runs) = (new Group[groups], new Run[runs]);
        Parallel.For(0, _copies.Length, c => Box(c, at[c].Group, at[c].Run));
    }

    /// <summary>A copy of each mesh, in the order its corners stand in.</summary>
    public List<Copy> Meshes { get; } = [];

    /// <summary>The triangles of all meshes, each mesh's once.</summary>
    public int Triangles { get; }

    /// <summary>
    /// Whether its meshes' corners stand as those of the scene before it did.
    /// </summary>
    public bool KeepsMeshes { get; }

    /// <summary>The copies it was taken from, in the order it was given them.</summary>
    public IReadOnlyList<Copy> Copies => _copies;

    /// <summary>Adds a group of triangles to a level of a batch by its row.</summary>
    public void AddTo(VoxelBatch batch, int row, int group)
    {
        var (_, _, _, copy, start, triangles) = _groups[group];
        batch.AddTriangles(row, copy, _firsts[copy] + start, triangles);
    }

    /// <summary>Adds all of a copy's triangles to a level of a batch by its row.</summary>
    public void AddWholeTo(VoxelBatch batch, int row, int copy) => batch.AddTriangles(row, copy, _firsts[copy], _copies[copy].Triangles);

    /// <summary>
    /// The boxes about the copies that stand in only one of two scenes, or none where both hold
    /// the same.
    /// </summary>
    public static List<SceneFieldPlan.Box> Between(IReadOnlyList<Copy> before, IReadOnlyList<Copy> now)
    {
        var boxes = new List<SceneFieldPlan.Box>();
        if (before.SequenceEqual(now)) return boxes;
        var many = new Dictionary<Copy, int>();
        foreach (var copy in before) many[copy] = many.GetValueOrDefault(copy) - 1;
        foreach (var copy in now) many[copy] = many.GetValueOrDefault(copy) + 1;
        foreach (var (copy, more) in many)
            if (more != 0) boxes.Add(copy.Box());
        return boxes;
    }

    /// <summary>How many groups of triangles there are.</summary>
    public int Groups => _groups.Length;

    /// <summary>
    /// Writes the copies as <c>gi_voxel_fill.slang</c> reads them, three rows that place a corner
    /// in the world and one of the color with the part that stands, 2 more where both sides of a
    /// face are drawn.
    /// </summary>
    public float[] WriteCopies()
    {
        var floats = new float[Math.Max(1, _copies.Length) * CopyFloats];
        for (int c = 0; c < _copies.Length; c++)
        {
            ref readonly var copy = ref _copies[c];
            var w = copy.World;
            ReadOnlySpan<float> rows =
            [
                w.M11, w.M21, w.M31, w.M41, w.M12, w.M22, w.M32, w.M42, w.M13, w.M23, w.M33, w.M43,
                copy.Color.X, copy.Color.Y, copy.Color.Z, copy.Stands + (copy.Both ? 2 : 0),
            ];
            rows.CopyTo(floats.AsSpan(c * CopyFloats));
        }
        return floats;
    }

    /// <summary>
    /// The part of light from all around a surface sends back, by its color, its roughness and
    /// its metal, as a hit of the split cascades' rays does, the mean over the ways light leaves
    /// it.
    /// </summary>
    public static Vector3 SentColor(Vector3 color, float roughness, float metallic)
    {
        const int angles = 32;
        var f0 = Vector3.Lerp(new Vector3(0.04f), color, metallic);
        var r = roughness * new Vector4(-1, -0.0275f, -0.572f, 0.022f) + new Vector4(1, 0.0425f, 1.04f, -0.04f);
        var sum = Vector3.Zero;
        for (int i = 0; i < angles; i++)
        {
            var facing = MathF.Sqrt((i + 0.5f) / angles);
            var a = MathF.Min(r.X * r.X, MathF.Pow(2, -9.28f * facing)) * r.X + r.Y;
            var mirrored = Vector3.Clamp(f0 * (-1.04f * a + r.Z) + new Vector3(1.04f * a + r.W), Vector3.Zero, Vector3.One);
            sum += color * (1 - metallic) * (Vector3.One - mirrored) + mirrored;
        }
        return sum / angles;
    }

    // Finds the boxes of a copy's groups and runs in the world.
    private void Box(int c, int group, int run)
    {
        var copy = _copies[c];
        for (int start = 0; start < copy.Triangles; run++)
        {
            var (from, runLow, runHigh) = (group, new Vector3(float.MaxValue), new Vector3(float.MinValue));
            for (; group < from + RunGroups && start < copy.Triangles; group++, start += GroupTriangles)
            {
                var (low, high, area) = (new Vector3(float.MaxValue), new Vector3(float.MinValue), 0f);
                var many = Math.Min(GroupTriangles, copy.Triangles - start);
                for (int t = start; t < start + many; t++)
                {
                    var (a, b, d) = CornersOf(copy, t);
                    low = Vector3.Min(low, Vector3.Min(a, Vector3.Min(b, d)));
                    high = Vector3.Max(high, Vector3.Max(a, Vector3.Max(b, d)));
                    area += Vector3.Cross(b - a, d - a).Length() / 2;
                }
                _groups[group] = new Group(low, high, area, c, start, many);
                (runLow, runHigh) = (Vector3.Min(runLow, low), Vector3.Max(runHigh, high));
            }
            _runs[run] = new Run(runLow, runHigh, from, group - from);
        }
    }

    private static (Vector3 A, Vector3 B, Vector3 C) CornersOf(in Copy copy, int triangle) =>
        (Vector3.Transform(copy.Vertices[copy.Indices[3 * triangle]].Position, copy.World),
            Vector3.Transform(copy.Vertices[copy.Indices[3 * triangle + 1]].Position, copy.World),
            Vector3.Transform(copy.Vertices[copy.Indices[3 * triangle + 2]].Position, copy.World));

    /// <summary>
    /// Finds the groups that may reach each of <paramref name="regions"/>, of regions
    /// <paramref name="side"/> wide with cells <paramref name="cell"/> wide, and about how many
    /// pieces they are cut into there.
    /// </summary>
    public void Reach(IReadOnlyList<VoxelRegion> regions, float side, float cell)
    {
        if (regions.Count == 0) return;
        var asked = new Dictionary<VoxelPlace, VoxelRegion>();
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var region in regions)
        {
            region.Groups.Clear();
            region.Pieces = 0;
            asked[region.Place] = region;
            var from = region.Place.AsVector3 * side;
            (low, high) = (Vector3.Min(low, from), Vector3.Max(high, from + new Vector3(side)));
        }
        // A triangle in the plane between two regions is taken by both.
        var slack = new Vector3(0.01f * cell);
        (low, high) = (low - slack, high + slack);
        void Take(int group, VoxelPlace place, double pieces)
        {
            if (!asked.TryGetValue(place, out var region)) return;
            if (region.Groups.Count == 0 || region.Groups[^1] != group) region.Groups.Add(group);
            region.Pieces += pieces;
        }
        foreach (var run in _runs)
        {
            if (!Meet(run.Low, run.High, low, high)) continue;
            for (int g = run.First; g < run.First + run.Groups; g++)
            {
                var group = _groups[g];
                if (!Meet(group.Low, group.High, low, high)) continue;
                var (from, to) = (VoxelPlace.Of(Vector3.Max(group.Low, low) - slack, side), VoxelPlace.Of(Vector3.Min(group.High, high) + slack, side));
                if ((long)(to.X - from.X + 1) * (to.Y - from.Y + 1) * (to.Z - from.Z + 1) <= 4)
                {
                    foreach (var place in Between(from, to))
                        Take(g, place, Share(group.Low, group.High, place.AsVector3 * side, side, cell)
                            * (PiecesAFace * group.Area / (cell * cell) + PiecesATriangle * group.Triangles));
                    continue;
                }
                // A group wide against the regions is asked a triangle at a time, each by its box
                // and its plane.
                for (int t = group.Start; t < group.Start + group.Triangles; t++)
                    TakeTriangle(g, CornersOf(_copies[group.Copy], t));
            }
        }
        foreach (var region in regions)
            if (region.Groups.Count > 0) region.Pieces += PiecesARegion;

        void TakeTriangle(int g, (Vector3 A, Vector3 B, Vector3 C) at)
        {
            var (a, b) = (Vector3.Min(at.A, Vector3.Min(at.B, at.C)), Vector3.Max(at.A, Vector3.Max(at.B, at.C)));
            if (!Meet(a, b, low, high)) return;
            var way = Vector3.Cross(at.B - at.A, at.C - at.A);
            var area = way.Length() / 2;
            if (!(area > 0)) return;
            way = Vector3.Normalize(way);
            var reach = 0.5f * side * (MathF.Abs(way.X) + MathF.Abs(way.Y) + MathF.Abs(way.Z)) + slack.X;
            foreach (var place in Between(VoxelPlace.Of(Vector3.Max(a, low) - slack, side), VoxelPlace.Of(Vector3.Min(b, high) + slack, side)))
            {
                var corner = place.AsVector3 * side;
                if (MathF.Abs(Vector3.Dot(way, corner + new Vector3(side / 2) - at.A)) <= reach)
                    Take(g, place, Share(a, b, corner, side, cell) * (PiecesAFace * area / (cell * cell) + PiecesATriangle));
            }
        }
    }

    private static IEnumerable<VoxelPlace> Between(VoxelPlace from, VoxelPlace to)
    {
        for (int z = from.Z; z <= to.Z; z++)
            for (int y = from.Y; y <= to.Y; y++)
                for (int x = from.X; x <= to.X; x++)
                    yield return new VoxelPlace(x, y, z);
    }

    // The share of a box that lies in a region, its overlap along each axis the box is longer
    // than a cell.
    private static double Share(Vector3 low, Vector3 high, Vector3 from, float side, float cell)
    {
        var share = 1.0;
        for (int axis = 0; axis < 3; axis++)
            if (high[axis] - low[axis] is var length && length >= cell)
                share *= Math.Clamp((Math.Min(high[axis], from[axis] + side) - Math.Max(low[axis], from[axis])) / length, 0, 1);
        return share;
    }

    /// <summary>Whether two boxes along the axes meet.</summary>
    internal static bool Meet(Vector3 lowA, Vector3 highA, Vector3 lowB, Vector3 highB) =>
        lowA.X <= highB.X && lowA.Y <= highB.Y && lowA.Z <= highB.Z && highA.X >= lowB.X && highA.Y >= lowB.Y && highA.Z >= lowB.Z;
}

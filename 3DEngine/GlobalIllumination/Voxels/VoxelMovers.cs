using System.Numerics;
using RadianceCascades;

namespace Engine;

/// <summary>
/// What moves in the voxel store. A mesh with its look is a thing, filled once in its own space
/// when it is first drawn moving, and each place it is drawn at is a copy of it, so one that
/// moves on fills nothing (<see cref="VoxelCopies"/>).
/// </summary>
internal sealed class VoxelMovers(VoxelStoreShape store)
{
    /// <summary>The sizes of the buffer the copies are read from.</summary>
    public static readonly VoxelCopyShape Shape = new();

    // How many frames a thing without a copy is kept, so one that comes back is not filled again.
    private const int KeptFrames = 600;

    // How many frames the light reads the copies after the last of them went, until it let the
    // cells it held on them go.
    private const int ReadFrames = 256;

    // How many things a batch fills at most, by the widths it has room for, and the times one is
    // filled again that a pool had no room for.
    private const int MostThings = VoxelStoreShape.BatchWidths / VoxelCopyShape.MostWidths, MostRefusals = 3;

    // The steps of a color between which two looks are one thing, so a mesh whose color goes up
    // and down is filled a few times and no more.
    private const float ColorSteps = 32;

    private sealed class Thing(VoxelScene.Copy of, int? number, double pieces)
    {
        public VoxelScene.Copy Of { get; } = of;
        public int? Number { get; } = number;
        public double Pieces { get; } = pieces;
        public bool Filled { get; set; }
        public int Refusals { get; set; }
        public long Seen { get; set; }
        public List<(int Copy, Matrix4x4 World)> Copies { get; } = [];
        public List<Matrix4x4> Now { get; } = [];
    }

    private readonly Dictionary<VoxelScene.Copy, Thing> _things = [];
    private readonly List<bool> _met = [];
    private long _stood = long.MinValue / 2;
    private long _frame;
    private int _lost;

    /// <summary>The things and their copies as the light reads them.</summary>
    public VoxelCopies Copies { get; } = new(store, Shape);

    /// <summary>
    /// Whether a frame's light reads the copies. One that does not takes less time.
    /// </summary>
    public bool Read => Copies.Standing > 0 || _frame - _stood < ReadFrames;

    /// <summary>Whether a thing came since its rows were last written to the GPU.</summary>
    public bool ThingsAnew { get; set; }

    /// <summary>
    /// How many meshes that move the store has no room for, whole or in part, whose surfaces its
    /// rays pass through there, or 0 where they are no more than were given before.
    /// </summary>
    public int LostAnew()
    {
        var lost = _things.Values.Count(thing => thing.Number is null || thing.Refusals > MostRefusals);
        if (lost <= _lost) return 0;
        return _lost = lost;
    }

    /// <summary>
    /// Takes the meshes drawn moving in a frame, each a copy of its thing where it is drawn. A
    /// copy is taken for the one that stood nearest the frame before. One that no mesh is drawn
    /// for goes, but not while <paramref name="refills"/> says that the store is being filled
    /// where meshes came to rest, since the copy stands for them until then.
    /// </summary>
    public void Take(IEnumerable<VoxelScene.Copy> drawn, bool refills, long frame)
    {
        _frame = frame;
        foreach (var copy in drawn)
        {
            var of = copy with { World = Matrix4x4.Identity, Color = Vector3.Round(copy.Color * ColorSteps) / ColorSteps };
            if (!_things.TryGetValue(of, out var thing)) _things[of] = thing = Add(of);
            thing.Now.Add(copy.World);
            thing.Seen = frame;
        }
        foreach (var thing in _things.Values)
        {
            if (thing.Filled || thing.Copies.Count > 0) Place(thing, refills);
            thing.Now.Clear();
        }
    }

    /// <summary>
    /// The work that fills the things that came and gives back the pages of those that had no
    /// copy for long, with the scene of what it fills, or none where there is nothing to do.
    /// </summary>
    public (VoxelWork Work, VoxelScene Scene)? Next()
    {
        List<Thing> fills = [], goes = [];
        var pieces = 0.0;
        foreach (var thing in _things.Values)
        {
            if (thing.Number is null)
            {
                if (_frame - thing.Seen > KeptFrames) goes.Add(thing);
                continue;
            }
            if (thing.Copies.Count == 0 && _frame - thing.Seen > KeptFrames) goes.Add(thing);
            else if (!thing.Filled && (fills.Count == 0 || pieces + thing.Pieces <= VoxelBoxes.MostPieces))
            {
                fills.Add(thing);
                pieces += thing.Pieces;
            }
            if (fills.Count + goes.Count == MostThings) break;
        }
        if (fills.Count + goes.Count == 0) return null;
        var work = new VoxelWork(store, -1, things: true);
        var scene = new VoxelScene([.. fills.Select(thing => thing.Of)]);
        for (int i = 0; i < fills.Count; i++)
        {
            var (first, count) = Copies.Fill(work.Batch, fills[i].Number!.Value);
            for (int row = first; row < first + count; row++) scene.AddWholeTo(work.Batch, row, i);
            fills[i].Filled = true;
            work.Things.Add(fills[i].Number!.Value);
        }
        // A thing filled with no triangles gives its pages back.
        foreach (var thing in goes)
        {
            _things.Remove(thing.Of);
            if (thing.Number is not { } number) continue;
            Copies.Fill(work.Batch, number);
            Copies.RemoveThing(number);
        }
        return work.Batch.LevelCount == 0 ? null : (work, scene);
    }

    /// <summary>
    /// Has the things of a work filled again that a pool had no room for, a few times at most.
    /// </summary>
    public void Refuse(VoxelWork work)
    {
        foreach (var thing in _things.Values)
            if (thing.Number is { } number && work.Things.Contains(number) && thing.Refusals++ < MostRefusals) thing.Filled = false;
    }

    /// <summary>
    /// Has every thing filled again, called where the store let go of all it held.
    /// </summary>
    public void Forget()
    {
        foreach (var thing in _things.Values) (thing.Filled, thing.Refusals) = (false, 0);
    }

    /// <summary>
    /// Lays the frame's copies into the grids about the eye (<see cref="VoxelCopies.Stand"/>).
    /// </summary>
    public void Stand(Vector3 eye, IReadOnlyList<Vector3> corners)
    {
        Copies.Stand(eye, corners);
        if (Copies.Standing > 0) _stood = _frame;
    }

    private Thing Add(VoxelScene.Copy of)
    {
        var (low, high, area) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity), 0.0);
        for (int i = 0; i + 2 < of.Indices.Length; i += 3)
        {
            var (a, b, c) = (of.Vertices[of.Indices[i]].Position, of.Vertices[of.Indices[i + 1]].Position, of.Vertices[of.Indices[i + 2]].Position);
            (low, high) = (Vector3.Min(low, Vector3.Min(a, Vector3.Min(b, c))), Vector3.Max(high, Vector3.Max(a, Vector3.Max(b, c))));
            area += Vector3.Cross(b - a, c - a).Length() / 2;
        }
        var number = Copies.AddThing(low, high);
        ThingsAnew |= number is not null;
        // The triangles are cut by the finest cells and by each width after them, which cut into
        // a quarter of the pieces, a third more in all.
        var size = high - low;
        var cell = Math.Max(store.Finest, Math.Max(size.X, Math.Max(size.Y, size.Z)) / VoxelStoreShape.ThingSide);
        return new Thing(of, number, 2 * (area / (cell * cell) + of.Triangles));
    }

    // Gives each place a thing is drawn at to a copy of it, a copy that stood there, the next in
    // the order they are drawn in, the nearest or a new one.
    private void Place(Thing thing, bool refills)
    {
        var held = thing.Copies;
        var (stood, next) = (held.Count, 0);
        _met.Clear();
        for (int i = 0; i < stood; i++) _met.Add(false);
        foreach (var world in thing.Now)
        {
            var at = next < stood && !_met[next] && held[next].World == world ? next : Nearest(held, stood, world);
            if (at < 0)
            {
                if (Copies.AddCopy(thing.Number!.Value, world) is { } added) held.Add((added, world));
                continue;
            }
            (_met[at], next) = (true, at + 1);
            if (held[at].World == world) continue;
            Copies.MoveCopy(held[at].Copy, world);
            held[at] = (held[at].Copy, world);
        }
        if (refills) return;
        for (int i = stood - 1; i >= 0; i--)
        {
            if (_met[i]) continue;
            Copies.RemoveCopy(held[i].Copy);
            held.RemoveAt(i);
        }
    }

    // The copy not yet taken that stood nearest a place, or -1 where all are taken.
    private int Nearest(List<(int Copy, Matrix4x4 World)> held, int stood, in Matrix4x4 world)
    {
        var (nearest, least) = (-1, float.PositiveInfinity);
        for (int i = 0; i < stood; i++)
            if (!_met[i] && Vector3.DistanceSquared(held[i].World.Translation, world.Translation) is var far && far < least) (nearest, least) = (i, far);
        return nearest;
    }
}

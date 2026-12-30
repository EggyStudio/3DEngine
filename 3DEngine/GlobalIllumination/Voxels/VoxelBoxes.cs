using System.Numerics;
using RadianceCascades;

namespace Engine;

/// <summary>
/// A step of a level's box by one region along an axis, up where <paramref name="Up"/> says and
/// down otherwise.
/// </summary>
internal readonly record struct VoxelStride(int Level, int Axis, bool Up);

/// <summary>
/// What a frame does to the voxel store, in the order it is recorded.
/// </summary>
internal sealed class VoxelWork(VoxelStoreShape shape, int began, bool things = false)
{
    /// <summary>Whether every region is let go first.</summary>
    public bool Clears { get; set; }

    /// <summary>The regions filled, those of each level under a row of its own.</summary>
    public VoxelBatch Batch { get; } = new(shape, things);

    /// <summary>The things its batch fills, by their numbers (<see cref="VoxelMovers"/>).</summary>
    public List<int> Things { get; } = [];

    /// <summary>The steps of the levels' boxes after it.</summary>
    public List<VoxelStride> Strides { get; } = [];

    /// <summary>
    /// The levels whose empty regions are counted again after the steps, none of their regions
    /// asked for.
    /// </summary>
    public VoxelBatch After { get; } = new(shape);

    /// <summary>The regions of the batch by their rows, with the level of each.</summary>
    public List<(int Level, VoxelRegion Region)> Regions { get; } = [];

    /// <summary>About how many pieces the batch cuts its triangles into.</summary>
    public double Pieces { get; set; }

    /// <summary>
    /// How often the store had been emptied as it was given, by which what it asks is told from
    /// what a store emptied since holds.
    /// </summary>
    public int Began { get; } = began;

    /// <summary>Whether there is nothing to record.</summary>
    public bool Rests => !Clears && Batch.RegionCount == 0 && Strides.Count == 0 && After.LevelCount == 0;
}

/// <summary>
/// The boxes of the voxel store's levels about the eye and what each frame fills of them. Every
/// box follows the eye by whole regions, the side that comes in filled ahead of the step beside
/// the box, so rays read the old box until the new side is whole.
/// </summary>
/// <remarks>
/// A level leaves out the regions a finer level's box holds but for a rim of one of the finer
/// level's regions, and fills them as the finer box comes near their edge. A frame's work is
/// counted in pieces, the cells its triangles touch, and what a side needs is spread over the
/// frames the eye takes to its next step.
/// </remarks>
internal sealed class VoxelBoxes(VoxelStoreShape shape)
{
    /// <summary>
    /// The pieces a frame cuts at most once every level is filled, and those while none is shown.
    /// </summary>
    public const double MostPieces = 250_000, MostPiecesAtFirst = 1_050_000;

    // What a region of a box is known to hold, not asked for since a finer level holds its place,
    // waiting to be filled, filled, or without a face.
    private const byte LeftOut = 0, Waiting = 1, Filled = 2, Empty = 3;

    // How far past the middle of a region the eye goes before a box steps back, in regions.
    private const float Slack = 0.1f;

    /// <summary>
    /// How far from the eye along each axis the coarsest level is sure to hold a point, a region
    /// short of half its box, since the box steps once the eye stands little over half a region
    /// off its middle.
    /// </summary>
    public static float Reach(VoxelStoreShape shape) => (shape.Side / 2 - VoxelStoreShape.RegionCells) * shape.CellOf(shape.Levels - 1);

    // The way the eye goes in a frame at a walk, by which a side has its frames where the eye
    // stands.
    private const float Pace = 4f / 60;

    // The pieces a job waits for before a batch takes them.
    private const double PiecesAtLeast = 60_000;

    // How often a region a batch had no room for is asked for again.
    private const int MostRefusals = 3;

    private readonly int _levels = shape.Levels;
    private readonly int _across = shape.Side / VoxelStoreShape.RegionCells;
    private readonly VoxelPlace[] _corners = new VoxelPlace[shape.Levels];
    private readonly Vector3[] _places = new Vector3[shape.Levels];
    private readonly byte[][] _states = [.. Enumerable.Range(0, shape.Levels).Select(_ => new byte[shape.LevelRegions])];
    private readonly Job?[] _slabs = new Job?[shape.Levels], _rims = new Job?[shape.Levels], _changed = new Job?[shape.Levels];
    private readonly bool[] _begun = new bool[shape.Levels];
    private readonly Queue<Job> _whole = [];
    private readonly HashSet<int> _taken = [];
    private Vector3 _speed;
    private Vector3? _eye;
    private double _credit;
    private int _frames, _began;

    // Regions of a level to be filled, those of a side with the axis its box steps along.
    private sealed class Job(int level, List<VoxelRegion> regions)
    {
        public int Level { get; } = level;
        public List<VoxelRegion> Regions { get; } = regions;
        public int Next { get; set; }
        public double Total { get; set; } = regions.Sum(region => region.Pieces);
        public double Issued { get; set; }
        public double Due { get; set; }
        public bool Done => Next >= Regions.Count;

        // The step of a side, the box's corner after it, the frame it began in and the frames
        // after it by which the box steps along each other axis.
        public VoxelStride? Stride { get; init; }
        public VoxelPlace Corner { get; init; }
        public int Began { get; init; }
        public int Asked { get; set; } = -1;
        public double[] Until { get; } = new double[3];
        public HashSet<VoxelPlace> Filled { get; } = [];
    }

    /// <summary>
    /// The entries past those of the levels a store needs for the sides of its boxes, one side
    /// for each level.
    /// </summary>
    public static int SpareEntries(int levels, int side) =>
        levels * (side / VoxelStoreShape.RegionCells) * (side / VoxelStoreShape.RegionCells);

    /// <summary>
    /// The first of the entries beside a level's box, in which the side that comes in is filled.
    /// </summary>
    public int Beside(int level) => _levels * shape.LevelRegions + level * _across * _across;

    /// <summary>Whether every level is filled, so rays may read the store.</summary>
    public bool Shown { get; private set; }

    /// <summary>The corner of each level's box in the world.</summary>
    public IReadOnlyList<Vector3> Corners => _places;

    /// <summary>How often a box has stepped.</summary>
    public int Strides { get; private set; }

    /// <summary>
    /// How many regions a ray may read whose faces the store does not hold yet.
    /// </summary>
    public int Uncovered
    {
        get
        {
            var many = 0;
            for (int l = 0; l < _levels; l++)
                for (int p = 0; p < shape.LevelRegions; p++)
                    if (_states[l][p] < Filled && (l == 0 || !Under(VoxelPlace.At(p, _across) + _corners[l], _corners[l - 1], 0))) many++;
            return many;
        }
    }

    /// <summary>
    /// Whether a region the scene changed in is still to be filled again (<see cref="Change"/>).
    /// </summary>
    public bool Changes => _changed.Any(job => job is { Done: false });

    /// <summary>
    /// Lets go of what every level holds, the next frame's work beginning anew about the eye.
    /// </summary>
    public void Forget()
    {
        Array.Clear(_slabs);
        Array.Clear(_rims);
        Array.Clear(_changed);
        _whole.Clear();
        foreach (var states in _states) Array.Clear(states);
        (Shown, _credit) = (false, 0);
        _began++;
    }

    /// <summary>
    /// What a frame does to the store with the eye at <paramref name="eye"/>, or none where it
    /// stands as it is.
    /// </summary>
    public VoxelWork? Next(VoxelScene scene, Vector3 eye)
    {
        _speed = _eye is { } was ? Vector3.Lerp(_speed, eye - was, 0.3f) : Vector3.Zero;
        _eye = eye;
        _frames++;
        var begins = Shown && Jumped(eye) || !Shown && _whole.Count == 0;
        if (begins) Begin(scene, eye);
        var work = new VoxelWork(shape, _began) { Clears = begins };
        if (Shown)
        {
            BeginSides(scene, eye);
            BeginRims(scene);
            Spend(work, scene, eye);
            Step(work);
        }
        else FillFirst(work, scene);
        for (int l = 0; l < _levels; l++) _places[l] = _corners[l].AsVector3 * RegionOf(l);
        return work.Rests ? null : work;
    }

    /// <summary>
    /// Asks again for the regions a batch had no room for, which hold nothing since.
    /// </summary>
    /// <returns>
    /// How many are given up, since the store itself has no room for them.
    /// </returns>
    public int Refuse(VoxelWork work, IReadOnlyList<(int Region, VoxelRefusal By)> refused, VoxelScene scene)
    {
        if (work.Began != _began) return 0;
        var lost = 0;
        foreach (var level in refused.GroupBy(one => work.Regions[one.Region].Level))
        {
            var l = level.Key;
            var again = new List<VoxelRegion>();
            foreach (var (row, by) in level)
            {
                var region = work.Regions[row].Region;
                var waits = region.Left != 0;
                region.Again(refused: true);
                var gone = (by & (VoxelRefusal.Blocks | VoxelRefusal.Bricks | VoxelRefusal.Records)) != 0 || region.Refusals > MostRefusals;
                if (gone)
                {
                    lost++;
                    region.Fill(VoxelRegion.Whole);
                }
                // One whose last eighths its job still has to fill starts over there.
                if (waits) continue;
                // One of a side not yet taken in is filled again beside the box.
                if (_slabs[l] is { } slab && slab.Filled.Contains(region.Place))
                {
                    if (gone) continue;
                    scene.Reach([region], RegionOf(l), shape.CellOf(l));
                    slab.Regions.Add(region);
                    slab.Total += region.Pieces;
                    continue;
                }
                if (!Inside(l, region.Place)) continue;
                StateOf(l, region.Place) = gone ? Empty : Waiting;
                if (!gone) again.Add(region);
            }
            if (again.Count == 0) continue;
            scene.Reach(again, RegionOf(l), shape.CellOf(l));
            _rims[l] = Joined(new Job(l, again), _rims[l]);
        }
        return lost;
    }

    /// <summary>
    /// Asks again for every region that meets a box in which the scene changed, and finds the
    /// triangles of those that wait in the new scene.
    /// </summary>
    public void Change(VoxelScene scene, IReadOnlyList<SceneFieldPlan.Box> boxes)
    {
        if (!Shown)
        {
            Forget();
            return;
        }
        for (int l = 0; l < _levels; l++)
        {
            var (side, cell) = (RegionOf(l), shape.CellOf(l));
            bool Met(VoxelPlace place)
            {
                var (low, high) = (place.AsVector3 * side - new Vector3(cell), (place + new VoxelPlace(1, 1, 1)).AsVector3 * side + new Vector3(cell));
                foreach (var box in boxes)
                    if (VoxelScene.Meet(box.Min, box.Max, low, high)) return true;
                return false;
            }
            var again = new Dictionary<VoxelPlace, VoxelRegion>();
            foreach (var region in Waits(_changed[l])) again[region.Place] = region;
            for (int p = 0; p < shape.LevelRegions; p++)
            {
                var place = VoxelPlace.At(p, _across) + _corners[l];
                var state = _states[l][p];
                if (state >= Filled && !again.ContainsKey(place) && Met(place))
                    again[place] = new VoxelRegion(place) { Stands = state == Filled, Kept = state == Filled };
            }
            _changed[l] = Asked(l, again.Values, scene);
            _rims[l] = Asked(l, Waits(_rims[l]), scene);
            if (_slabs[l] is not { } slab) continue;
            foreach (var place in slab.Filled.Where(Met).ToList())
                if (!Waits(slab).Any(region => region.Place == place)) slab.Regions.Add(new VoxelRegion(place) { Kept = true });
            // A place of the side nothing reached before may hold something of the new scene.
            var known = slab.Regions.Select(region => region.Place).ToHashSet();
            foreach (var place in SideOf(slab.Stride!.Value, slab.Corner))
                if (!known.Contains(place)) slab.Regions.Add(new VoxelRegion(place));
            var waiting = Waits(slab);
            Reached(l, waiting, scene);
            waiting.RemoveAll(region => region.Groups.Count == 0 && !region.Kept);
            var made = new Job(l, waiting) { Stride = slab.Stride, Corner = slab.Corner, Began = slab.Began };
            made.Filled.UnionWith(slab.Filled);
            _slabs[l] = made;
        }
    }

    // The regions of a job not yet filled whole.
    private static List<VoxelRegion> Waits(Job? job) => job is null ? [] : job.Regions[job.Next..];

    // A job of regions as the scene stands, those nothing reaches left out where their entries
    // hold nothing.
    private Job? Asked(int level, IReadOnlyCollection<VoxelRegion> regions, VoxelScene scene)
    {
        if (regions.Count == 0) return null;
        List<VoxelRegion> asked = [.. regions];
        Reached(level, asked, scene);
        for (int i = asked.Count - 1; i >= 0; i--)
        {
            var region = asked[i];
            if (region.Groups.Count > 0) continue;
            region.Stands = false;
            if (region.Kept) continue;
            if (Inside(level, region.Place)) StateOf(level, region.Place) = Empty;
            asked.RemoveAt(i);
        }
        return asked.Count == 0 ? null : new Job(level, asked);
    }

    private void Reached(int level, List<VoxelRegion> regions, VoxelScene scene)
    {
        foreach (var region in regions) region.Again(refused: false);
        scene.Reach(regions, RegionOf(level), shape.CellOf(level));
    }

    private float RegionOf(int level) => VoxelStoreShape.RegionCells * shape.CellOf(level);

    private bool Inside(int level, VoxelPlace place) => (place - _corners[level]).Within(_across);

    private ref byte StateOf(int level, VoxelPlace place) => ref _states[level][(place - _corners[level]).In(_across)];

    // The corner of a box about the eye, the one held kept while the eye stays about its middle.
    private VoxelPlace Around(int level, Vector3 eye, VoxelPlace? held)
    {
        var (side, half) = (RegionOf(level), _across / 2);
        int One(float at, int? kept)
        {
            var place = at / side;
            return kept is { } k && place >= k + half - 0.5f - Slack && place <= k + half + 0.5f + Slack ? k : (int)MathF.Floor(place + 0.5f) - half;
        }
        return new VoxelPlace(One(eye.X, held?.X), One(eye.Y, held?.Y), One(eye.Z, held?.Z));
    }

    // Whether the eye is further from a box's middle than its sides can be filled one by one.
    private bool Jumped(Vector3 eye)
    {
        for (int l = 0; l < _levels; l++)
        {
            var by = Around(l, eye, _corners[l]) - _corners[l];
            if (Math.Max(Math.Abs(by.X), Math.Max(Math.Abs(by.Y), Math.Abs(by.Z))) > 2) return true;
        }
        return false;
    }

    // Whether a region lies whole in the finer level's box, drawn in by some of the finer level's
    // regions.
    private bool Under(VoxelPlace region, VoxelPlace finer, int rim)
    {
        for (int axis = 0; axis < 3; axis++)
            if (2 * region[axis] < finer[axis] + rim || 2 * region[axis] + 2 > finer[axis] + _across - rim) return false;
        return true;
    }

    // Asks for every level about the eye anew.
    private void Begin(VoxelScene scene, Vector3 eye)
    {
        Forget();
        var jobs = new Job?[_levels];
        for (int l = 0; l < _levels; l++) _corners[l] = Around(l, eye, null);
        Parallel.For(0, _levels, l =>
        {
            var regions = new List<VoxelRegion>();
            for (int p = 0; p < shape.LevelRegions; p++)
            {
                var place = VoxelPlace.At(p, _across) + _corners[l];
                if (l > 0 && Under(place, _corners[l - 1], 1)) continue;
                _states[l][p] = Waiting;
                regions.Add(new VoxelRegion(place));
            }
            jobs[l] = Asked(l, regions, scene);
        });
        foreach (var job in jobs)
            if (job is not null) _whole.Enqueue(job);
    }

    // Fills the levels one after another, as many regions in a frame as there is room for, and
    // shows them once all are filled.
    private void FillFirst(VoxelWork work, VoxelScene scene)
    {
        var room = MostPiecesAtFirst;
        while (_whole.TryPeek(out var job))
        {
            room -= Issue(work, scene, job, room);
            if (!job.Done) return;
            _whole.Dequeue();
        }
        Shown = true;
        for (int l = 0; l < _levels; l++) Count(work, l);
    }

    // Has a level's empty regions counted again once the frame's boxes stand.
    private void Count(VoxelWork work, int level) =>
        work.After.AddLevel(shape.CellOf(level), _corners[level].AsVector3 * RegionOf(level), level * shape.LevelRegions);

    // Begins the next step of each box the eye has left the middle of.
    private void BeginSides(VoxelScene scene, Vector3 eye)
    {
        for (int l = 0; l < _levels; l++)
        {
            _begun[l] = false;
            if (_slabs[l] is not null) continue;
            var by = Around(l, eye, _corners[l]) - _corners[l];
            if (by == default) continue;
            // One axis at a time, the one the eye has gone furthest along.
            var (axis, far) = (0, -1f);
            for (int a = 0; a < 3; a++)
            {
                var off = MathF.Abs(eye[a] / RegionOf(l) - (_corners[l][a] + _across / 2));
                if (by[a] != 0 && off > far) (axis, far) = (a, off);
            }
            var stride = new VoxelStride(l, axis, by[axis] > 0);
            var corner = _corners[l] + VoxelPlace.Along(axis, Math.Sign(by[axis]));
            List<VoxelRegion> regions = [.. SideOf(stride, corner).Select(place => new VoxelRegion(place))];
            scene.Reach(regions, RegionOf(l), shape.CellOf(l));
            regions.RemoveAll(region => region.Groups.Count == 0);
            _slabs[l] = new Job(l, regions) { Stride = stride, Corner = corner, Began = _frames };
            _begun[l] = true;
        }
    }

    // The regions of the side a step takes in, the box at its corner after the step.
    private IEnumerable<VoxelPlace> SideOf(VoxelStride stride, VoxelPlace corner)
    {
        var edge = stride.Up ? _across - 1 : 0;
        for (int v = 0; v < _across; v++)
            for (int u = 0; u < _across; u++)
                yield return corner + (stride.Axis switch
                {
                    0 => new VoxelPlace(edge, u, v),
                    1 => new VoxelPlace(u, edge, v),
                    _ => new VoxelPlace(u, v, edge),
                });
    }

    // Asks for the regions of a coarser level about the finer box's edge, before and after its
    // step.
    private void BeginRims(VoxelScene scene)
    {
        for (int l = 1; l < _levels; l++)
        {
            if (!_begun[l - 1] && !_begun[l]) continue;
            var regions = new List<VoxelRegion>();
            for (int p = 0; p < shape.LevelRegions; p++)
            {
                if (_states[l][p] != LeftOut) continue;
                var place = VoxelPlace.At(p, _across) + _corners[l];
                if (Under(place, _corners[l - 1], 1) && (_slabs[l - 1] is not { } side || Under(place, side.Corner, 1))) continue;
                _states[l][p] = Waiting;
                regions.Add(new VoxelRegion(place));
            }
            if (Asked(l, regions, scene) is { } job) _rims[l] = Joined(job, _rims[l]);
        }
    }

    // A job with what one before it has left added after its own.
    private static Job Joined(Job job, Job? before)
    {
        if (before is null or { Done: true }) return job;
        var left = Waits(before);
        job.Regions.AddRange(left);
        job.Total += before.Total - before.Issued;
        job.Due = Math.Max(0, before.Due - before.Issued);
        return job;
    }

    // The frames a side has, until its box steps along the same axis again at the eye's speed, or
    // until a time kept from its start where another axis is due first, which leaves that axis's
    // side half of what the two have together.
    private double FramesTo(Job slab, Vector3 eye)
    {
        var (side, half) = (RegionOf(slab.Level), _across / 2);
        double Next(int axis, out double each)
        {
            var speed = _speed[axis];
            each = MathF.Abs(speed) < 0.01f * Pace ? double.MaxValue : side / MathF.Abs(speed);
            if (each == double.MaxValue) return each;
            var past = half + (speed > 0 ? 0.5f + Slack : -0.5f - Slack);
            return ((slab.Corner[axis] + past) * side - eye[axis]) / speed;
        }
        var age = _frames - slab.Began;
        var along = slab.Stride!.Value.Axis;
        var frames = Math.Min(side / Pace, Next(along, out _));
        for (int axis = 0; axis < 3; axis++)
        {
            if (axis == along) continue;
            var next = Next(axis, out var each);
            if (each == double.MaxValue)
            {
                slab.Until[axis] = double.MaxValue;
                continue;
            }
            if (next > 0 || slab.Asked < 0) slab.Until[axis] = Math.Max(age + next, 0.5 * (age + next + each));
            frames = Math.Min(frames, slab.Until[axis] - age);
        }
        slab.Asked = age;
        return Math.Max(1, frames - 2);
    }

    // Issues what is due in the frame, each job's pieces spread evenly over the frames it has,
    // the finest levels' first.
    private void Spend(VoxelWork work, VoxelScene scene, Vector3 eye)
    {
        var jobs = new List<(Job Job, double Frames, int Rank)>();
        for (int l = 0; l < _levels; l++)
        {
            if (_changed[l] is { Done: false } changed) jobs.Add((changed, 1, l));
            if (_slabs[l] is { Done: false } slab) jobs.Add((slab, FramesTo(slab, eye), l));
            if (_rims[l] is { Done: false } rim)
                jobs.Add((rim, l > 0 && _slabs[l - 1] is { } finer ? FramesTo(finer, eye) : RegionOf(Math.Max(0, l - 1)) / Pace, Math.Max(0, l - 1)));
        }
        if (jobs.Count == 0)
        {
            _credit = 0;
            return;
        }
        foreach (var (job, frames, _) in jobs)
        {
            var part = Math.Max(0, job.Total - job.Due) / frames;
            job.Due += part;
            _credit += part;
        }
        jobs.Sort((a, b) => (a.Rank, a.Frames).CompareTo((b.Rank, b.Frames)));
        var room = MostPieces;
        foreach (var (job, frames, _) in jobs)
        {
            var late = frames <= 1.5;
            var next = job.Regions[job.Next].NextPieces;
            if (!late && _credit < 0.5 * Math.Min(Math.Max(next, PiecesAtLeast), job.Total - job.Issued)) continue;
            // What does not fit beside what the frame fills waits for the next one.
            if (work.Batch.RegionCount > 0 && next > room) continue;
            var issued = job.Issued;
            room -= Issue(work, scene, job, Math.Min(room, late ? room : Math.Max(_credit, 1)));
            _credit -= job.Issued - issued;
            // What a job done early had still to be given is given with it, or the jobs after it
            // would wait for it.
            if (job.Done) _credit += Math.Max(0, job.Total - job.Due);
        }
    }

    // Steps the boxes whose sides are filled, where the coarser level holds what the step lays
    // bare.
    private void Step(VoxelWork work)
    {
        for (int l = _levels - 1; l >= 0; l--)
        {
            if (_slabs[l] is not { Done: true, Stride: { } stride } slab) continue;
            if (l + 1 < _levels)
            {
                var ready = true;
                for (int p = 0; p < shape.LevelRegions && ready; p++)
                    ready = _states[l + 1][p] >= Filled || Under(VoxelPlace.At(p, _across) + _corners[l + 1], slab.Corner, 0);
                if (!ready) continue;
            }
            var by = VoxelPlace.Along(stride.Axis, stride.Up ? 1 : -1);
            var states = new byte[shape.LevelRegions];
            for (int p = 0; p < states.Length; p++)
            {
                var from = VoxelPlace.At(p, _across) + by;
                states[p] = from.Within(_across) ? _states[l][from.In(_across)]
                    : slab.Filled.Contains(VoxelPlace.At(p, _across) + slab.Corner) ? Filled : Empty;
            }
            (_states[l], _corners[l], _slabs[l]) = (states, slab.Corner, null);
            work.Strides.Add(stride);
            Count(work, l);
            Strides++;
        }
    }

    // Fills regions of a job from its next on until their pieces pass what is given, one at least
    // in a batch that has none, and says how many pieces they are.
    private double Issue(VoxelWork work, VoxelScene scene, Job job, double most)
    {
        var (batch, l) = (work.Batch, job.Level);
        var corner = job.Stride is null ? _corners[l] : job.Corner;
        var (row, given) = (-1, 0.0);
        _taken.Clear();
        while (!job.Done)
        {
            var region = job.Regions[job.Next];
            if (region.Left == 0)
            {
                job.Next++;
                continue;
            }
            var place = region.Place - corner;
            // One the box has left behind is passed over.
            if (!place.Within(_across))
            {
                job.Issued += region.Pieces * BitOperations.PopCount((uint)region.Left) / 8;
                job.Next++;
                continue;
            }
            var (eighths, pieces) = (region.Next, region.NextPieces);
            var first = batch.RegionCount == 0;
            if (!first && (given + pieces > most || batch.RegionCount == shape.Regions || row < 0 && batch.LevelCount == _levels)) break;
            var groups = region.Groups.Count(group => !_taken.Contains(group));
            if (!first && batch.ChunkCount + groups > VoxelStoreShape.MostGroups) break;
            if (row < 0) row = batch.AddLevel(shape.CellOf(l), corner.AsVector3 * RegionOf(l), l * shape.LevelRegions, solid: l == _levels - 1);
            batch.AddRegion(row, place.In(_across), eighths, anew: !region.Stands && region.Left == VoxelRegion.Whole,
                entry: job.Stride is { } stride ? Beside(l) + SideNumber(stride.Axis, place) : null);
            foreach (var group in region.Groups)
                if (batch.ChunkCount < VoxelStoreShape.MostGroups && _taken.Add(group)) scene.AddTo(batch, row, group);
            work.Regions.Add((l, region));
            region.Fill(eighths);
            given += pieces;
            job.Issued += pieces;
            if (region.Left != 0) break;
            job.Next++;
            if (job.Stride is not null) job.Filled.Add(region.Place);
            else StateOf(l, region.Place) = Filled;
        }
        work.Pieces += given;
        return given;
    }

    // A region's number among those of its side, by its two places across it.
    private int SideNumber(int axis, VoxelPlace place) => axis switch
    {
        0 => place.Y + _across * place.Z,
        1 => place.X + _across * place.Z,
        _ => place.X + _across * place.Y,
    };
}

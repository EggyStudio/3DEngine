using System.Numerics;

namespace Engine;

// The cascades' builds under the budgets, a build of more triangles than a frame's budget splatted
// over as many frames as it takes, nearest the eye first, and the still meshes that come and go
// while it runs taken in. A build is of a whole cascade, or of the cells around what came or went
// within a built one (SceneFieldPlan.Regions.cs).
internal sealed partial class SceneFieldPlan
{
    // A cascade's build that runs over frames, its corner and reach, the still meshes left to splat
    // into it, nearest the eye first by the distance each was put in at, the boxes of what came or
    // went within it, and whether it splatted anything yet or has to start again, a mesh it splatted
    // having left. A build of a region or a shift's holds the cells it builds alone, and the frame
    // its meshes were gathered in, which every mesh that settled by then is among. A shift's holds
    // the axis and the cells its last part moves its cascade by, and any other's an axis of none.
    private sealed class Job
    {
        public int Cascade;
        public Vector3 Origin;
        public Box Reach;
        public CellBox? Cells;
        public int ShiftAxis = -1, ShiftCells;
        public readonly List<(float Distance, Instance Instance)> Left = [];
        // The triangles of every mesh in Left, which the pool is sized for.
        public int Triangles;
        // Where the meshes not yet splatted begin in Left.
        public int Next;
        public List<Box>? Changed;
        public bool Started, Restart;
        public long Gathered;
        // The meshes that settled after the gather and were taken into Left, built into the cascade
        // when the build ends though they came after the frame it gathered in.
        public readonly List<Instance> Took = [];
    }

    private Job? _job;

    /// <summary>
    /// The one cascade of the finest <c>Of</c> that may move this frame and the place it moves to,
    /// null for it to stay too, or null of all where each cascade moves as the eye does. The light
    /// swept through the field says it, a cascade moving in the frame of its own turn alone. The
    /// cascades past those have no turn and move as the eye does.
    /// </summary>
    public (int Cascade, Vector3? Place, int Of)? Turn { get; set; }

    /// <summary>
    /// Where a cascade can move to next frame, the place its build waits at its end to move it to,
    /// or null for none.
    /// </summary>
    public Vector3? NextPlaceOf(int cascade) => _job is { Restart: false } job && job.Cascade == cascade && (job.Cells is null || job.ShiftAxis >= 0)
        && job.Next == job.Left.Count && job.Origin != _built[cascade] ? job.Origin : null;

    // Where a cascade is to lie, around the eye or where its turn has it go. Where it moves by
    // turns it stays until the next coarser one holds its place around the eye, since it takes the
    // light at its sides from there.
    private Vector3 PlaceOf(int cascade, Vector3 eye)
    {
        if (Turn is not { } turn || cascade >= turn.Of) return OriginAround(cascade, eye);
        if (turn.Cascade == cascade && turn.Place is { } told) return told;
        var around = OriginAround(cascade, eye);
        if (cascade + 1 == turn.Of || _built[cascade] is not { } built) return around;
        if (_built[cascade + 1] is not { } coarser) return built;
        var (within, about) = (CascadeBox(cascade, around), CascadeBox(cascade + 1, coarser));
        var spare = Vector3.Min(within.Min - about.Min, about.Max - within.Max);
        return MathF.Min(spare.X, MathF.Min(spare.Y, spare.Z)) >= -0.5f * CellOf(cascade) ? around : built;
    }

    // Whether a build whose meshes are all splatted may end this frame, one that moves its cascade
    // in that cascade's turn alone and any other at once.
    private bool Ends(Job job) => job.Cells is not null && job.ShiftAxis < 0 || Turn is not { } turn || job.Cascade >= turn.Of
        || job.Origin == _built[job.Cascade] || turn.Cascade == job.Cascade && turn.Place == job.Origin;

    /// <summary>The triangles of the meshes the build in progress splats over its frames, or none.</summary>
    public int BuildingTriangles => _job?.Triangles ?? 0;

    /// <summary>How many triangles this frame's builds splat.</summary>
    public int Splatted { get; private set; }

    /// <summary>
    /// The most triangles a frame's builds splatted since <see cref="TakeMostSplatted"/> was last
    /// asked, which a frame's count alone loses by the time a command reads it.
    /// </summary>
    private int _mostSplatted;

    /// <summary>The most triangles a frame's builds splatted since this was last asked, started afresh.</summary>
    public int TakeMostSplatted()
    {
        var most = _mostSplatted;
        _mostSplatted = 0;
        return most;
    }

    /// <summary>How many triangles of a build left for later frames wait to be splatted.</summary>
    public int Waiting => _job is null ? 0 : _job.Left.Skip(_job.Next).Sum(entry => _triangles(entry.Instance.Vertices));

    /// <summary>
    /// How many meshes drawn this frame came and have not moved and are not yet still, which the
    /// field holds nothing of until they settle and are built in, as a scene's on its first load.
    /// </summary>
    public int Arriving { get; private set; }

    /// <summary>
    /// Whether the field holds every mesh in reach, every cascade built and every mesh that came
    /// built in, so a ray that leaves it meeting nothing met no mesh there.
    /// </summary>
    /// <remarks>
    /// A build in progress, as the eye's move starts one, leaves the passes reading its cascade as
    /// it was last built, which holds the meshes it held, so it leaves the field whole. A ray
    /// carried to the edge of a field not whole brings no sky, and the view would lose the sky's
    /// light for as long as the cascades take to build again after the eye moves.
    /// </remarks>
    public bool Whole => Arriving == 0 && _pending.Count == 0 && Array.TrueForAll(_built, origin => origin is not null);

    /// <summary>
    /// Whether the field holds the scene as it stands, <see cref="Whole"/> with no build in
    /// progress and none waiting, every cascade built where the eye has it, so only what moves is
    /// stamped as boxes, which a picture of the scene waits for (<c>field.wait</c>).
    /// </summary>
    public bool Built => Whole && _job is null && Array.IndexOf(_dirty, true) < 0 && Array.TrueForAll(_regions, region => region is null);

    /// <summary>How many frames running the field has been <see cref="Built"/>, 0 while it is not.</summary>
    public int FramesBuilt { get; private set; }

    // Starts or goes on with the builds of the dirty cascades and the changed regions of the built
    // ones, the finest cascade first, as many whole cascades a frame as the budget says and as many
    // triangles as the triangle budget, a mesh at least, the still meshes within a build's band
    // splatted nearest the eye first, and says which cascades were built whole this frame. A build
    // the triangles leave unfinished goes on the frame after, its cascade keeping the place and the
    // meshes it was last built with until the build ends, and the still meshes it has not splatted
    // are stamped as boxes meanwhile, as any mesh that settled into a cascade not built since is.
    // While a cascade the eye went past by its whole box waits for its build, and from a frame in
    // which the eye goes so far that a cascade is built whole for it, as at a cut, the frame builds
    // every cascade and CutRaise times the base budget's triangles, since until then the view lies
    // in coarser cascades that hold none of the walls around it, the sky reaches it through them,
    // and the probes ease the right light in over a cycle once it comes. The lift holds on after
    // them while what the cut brought in still arrives, since a program may mesh its world's
    // sections as the new view comes in, after those cascades are built, and the ground they shade
    // reads unshaded until they are built in, which under the base budget takes many frames.
    private bool[] Splat(Vector3 eye)
    {
        (Splatted, Spent) = (0, 0);
        var rebuilt = new bool[Cascades];
        var lifted = Array.IndexOf(_jumped, true) >= 0 || _afterCut >= 0;
        var (cascades, triangles) = lifted ? (Cascades, Math.Max(TriangleBudget, BaseTriangleBudget * CutRaise)) : (Budget, TriangleBudget);
        while (cascades > 0 && triangles > 0)
        {
            // A finer cascade gone dirty or changed comes first, and the coarser build in progress
            // starts again after it, what changed within it kept for that build. A region's build
            // whose cascade the eye has moved is put off too, for the cascade's whole build. A
            // shift's goes on to its end, a slab's meshes being few.
            if (_job is { ShiftAxis: < 0 } running && (NextCascade(eye) is >= 0 and var finer && finer < running.Cascade || running.Cells is not null && _dirty[running.Cascade]))
            {
                Shelve(running);
                _job = null;
            }
            if (_job is null)
            {
                var next = NextCascade(eye);
                if (next < 0) break;
                _job = Start(next, eye);
            }
            var job = _job;
            var c = job.Cascade;
            // A build whose cascade the eye has carried on, or one of whose splatted meshes left,
            // starts again where the cascade lies this frame. A shift's goes on to its own place, the
            // next shift following it, and starts again where a mesh it splatted left.
            if (job.Cells is not null)
            {
                if (job.Restart) Gather(job, eye);
            }
            else if (job.Restart || job.Origin != PlaceOf(c, eye))
            {
                job.Origin = PlaceOf(c, eye);
                job.Reach = CascadeBox(c, job.Origin).Grown(Band * CellOf(c));
                Gather(job, eye);
            }
            if (job.Cells is null) _dirty[c] = false;

            var batch = new List<Instance>();
            while (job.Next < job.Left.Count)
            {
                var instance = job.Left[job.Next].Instance;
                var cost = Cost(instance, job);
                if (cost > triangles && (batch.Count > 0 || Splatted > 0)) break;
                batch.Add(instance);
                job.Next++;
                triangles -= cost;
                Spent += cost;
                Splatted += _triangles(instance.Vertices);
            }
            var last = job.Next == job.Left.Count && Ends(job);
            if (batch.Count == 0 && !last) break;
            Builds.Add(new Build(c, job.Origin, CellOf(c), [.. batch], last ? job.Changed?.ToArray() : null, !job.Started, last, job.Cells,
                last ? job.ShiftAxis : -1, last ? job.ShiftCells : 0));
            job.Started = true;
            if (job.Cells is null) cascades--;
            if (!last) break;
            // A shift moves its cascade with its last part, the passes reading it at its new corner
            // from this frame on and the field they read made the still field again.
            if (job.ShiftAxis >= 0) (_built[c], rebuilt[c]) = (job.Origin, true);
            else if (job.Cells is null) (_built[c], _builtFrame[c], rebuilt[c], _jumped[c]) = (job.Origin, _frame, true, false);
            else _builtFrame[c] = Math.Max(_builtFrame[c], job.Gathered);
            foreach (var took in job.Took)
                if (_pending.Contains(took)) _builtIn[took] = _builtIn.GetValueOrDefault(took) | 1 << c;
            _job = null;
        }
        return rebuilt;
    }

    // The still meshes within a build's reach, nearest the eye first, none of them splatted yet.
    private void Gather(Job job, Vector3 eye)
    {
        job.Left.Clear();
        foreach (var (instance, (bounds, _)) in _still)
            if (bounds.Overlaps(job.Reach)) job.Left.Add((Distance(bounds, eye), instance));
        job.Left.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        job.Triangles = 0;
        foreach (var (_, instance) in job.Left) job.Triangles += _triangles(instance.Vertices);
        (job.Next, job.Started, job.Restart, job.Gathered) = (0, false, false, _frame);
        job.Took.Clear();
    }

    // How far a mesh's bounds' middle is from the eye, squared, which orders the meshes a build splats.
    private static float Distance(Box bounds, Vector3 eye) => Vector3.DistanceSquared((bounds.Min + bounds.Max) / 2, eye);

    // A still mesh that came or went within the reach of the build in progress, which takes it in.
    // One that came is splatted with the rest, in its place among those left by its distance, one
    // that went before it was splatted is dropped, and one that went after starts the build again,
    // as one does whose cells, a region's, do not hold the cells the mesh's band comes within, its
    // cells grown to hold them. Says the cascade of the build that took it in, or -1 where none did.
    private int Follow(Instance instance, Box bounds, bool came)
    {
        if (_job is not { } job || !bounds.Overlaps(job.Reach)) return -1;
        ChangedBoxes.Join(job.Changed ??= [], bounds, ChangedBoxes.Most);
        if (job.Cells is { } cells && CellsAround(job.Cascade, job.Origin, bounds) is var around && !cells.Holds(around))
        {
            job.Cells = cells.With(around);
            job.Reach = ReachOf(job.Cascade, job.Origin, job.Cells.Value);
            job.Restart = true;
            return job.Cascade;
        }
        var at = job.Left.FindIndex(entry => _keys.Equals(entry.Instance, instance));
        if (came)
        {
            if (at >= 0) return job.Cascade;
            var distance = Distance(bounds, Eye);
            var place = job.Next;
            while (place < job.Left.Count && job.Left[place].Distance <= distance) place++;
            job.Left.Insert(place, (distance, instance));
            job.Took.Add(instance);
        }
        else if (at >= job.Next) job.Left.RemoveAt(at);
        else if (at >= 0) job.Restart = true;
        return job.Cascade;
    }
}

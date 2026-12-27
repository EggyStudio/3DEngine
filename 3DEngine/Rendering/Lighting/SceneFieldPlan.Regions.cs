using System.Numerics;

namespace Engine;

// The regions of the built cascades that still meshes came or went within, each built again alone,
// its cells within the band of what changed splatted from the still meshes near them, rather than
// the whole cascade built again from every still mesh within its band, and how many frames and
// triangles the field took to hold a change.
internal sealed partial class SceneFieldPlan
{
    // The boxes of the still meshes that came or went within each built cascade since its last
    // build or the last build of its region, which is the cells around all of them, or null for
    // none.
    private readonly List<Box>?[] _regions;

    // Marks the region a box comes within the band of in every built cascade, but for one whose
    // build in progress has taken the change in.
    private void MarkAround(Box bounds, int followed = -1)
    {
        for (int c = 0; c < Cascades; c++)
            if (c != followed && _built[c] is { } origin && bounds.Overlaps(CascadeBox(c, origin).Grown(Band * CellOf(c))))
                ChangedBoxes.Join(_regions[c] ??= [], bounds, ChangedBoxes.Most);
    }

    // The finest cascade to be built whole or to have a region built, or -1 for none.
    private int NextCascade(Vector3 eye)
    {
        for (int c = 0; c < Cascades; c++)
        {
            // A coarser cascade that moved this frame may hold the place a finer one was marked for
            // no more, and that one stays then.
            if (_strayed[c] && _built[c] == PlaceOf(c, eye)) (_dirty[c], _strayed[c]) = (false, false);
            if (_dirty[c] || _regions[c] is not null)
                return c;
        }
        return -1;
    }

    // The build of a cascade, a shift where the eye moved it by fewer cells than it is wide
    // (ShiftOf), the whole of it where the eye moved it farther, it was never built or a rebuild
    // was asked, the region that changed within it taken in, and its region alone otherwise.
    private Job Start(int cascade, Vector3 eye)
    {
        // A cascade the eye moved by whole cells shifts, what changed within it built after as its
        // region, which the shift leaves where it lies in the world.
        if (_dirty[cascade] && ShiftOf(cascade, PlaceOf(cascade, eye)) is { } shift)
        {
            _dirty[cascade] = false;
            Gather(shift, eye);
            return shift;
        }
        Job job;
        if (_dirty[cascade] || _built[cascade] is not { } origin || _regions[cascade] is not { } region)
        {
            var at = PlaceOf(cascade, eye);
            var reach = CascadeBox(cascade, at).Grown(Band * CellOf(cascade));
            job = new Job { Cascade = cascade, Origin = at, Reach = reach, Changed = _built[cascade] is null ? [reach] : With(_changed[cascade], _regions[cascade]) };
        }
        else
        {
            var cells = CellsAround(cascade, origin, ChangedBoxes.Around(region));
            job = new Job { Cascade = cascade, Origin = origin, Cells = cells, Reach = ReachOf(cascade, origin, cells), Changed = region };
        }
        (_changed[cascade], _regions[cascade]) = (null, null);
        Gather(job, eye);
        return job;
    }

    // A build put off for a finer cascade's, or for its cascade's whole build, what changed within
    // it kept for the build that takes its place.
    private void Shelve(Job job)
    {
        var c = job.Cascade;
        if (job.Cells is not null)
            _regions[c] = With(_regions[c], job.Changed);
        else
        {
            (_dirty[c], _strayed[c]) = (true, false);
            _changed[c] = With(_changed[c], job.Changed);
        }
    }

    // The boxes of both lists, those of the second joined into the first where there are two.
    private static List<Box>? With(List<Box>? a, List<Box>? b)
    {
        if (a is null || b is null) return a ?? b;
        foreach (var box in b) ChangedBoxes.Join(a, box, ChangedBoxes.Most);
        return a;
    }

    // The cells of a cascade within the band of a box, every cell a triangle within the box splats.
    private CellBox CellsAround(int cascade, Vector3 origin, Box box)
    {
        var cell = CellOf(cascade);
        var (low, high) = ((box.Min - origin) / cell - new Vector3(Band), (box.Max - origin) / cell + new Vector3(Band));
        static int Within(float at) => (int)Math.Clamp(at, 0, Resolution - 1);
        return new CellBox(Within(MathF.Floor(low.X)), Within(MathF.Floor(low.Y)), Within(MathF.Floor(low.Z)),
            Within(MathF.Ceiling(high.X)), Within(MathF.Ceiling(high.Y)), Within(MathF.Ceiling(high.Z)));
    }

    /// <summary>
    /// How much of the triangle budget this frame's builds spent, each mesh its triangles by the
    /// share of its bounds within the cells built, an eighth of them at least.
    /// </summary>
    public int Spent { get; private set; }

    /// <summary>The frames the plan has been updated for.</summary>
    public long Frame => _frame;

    /// <summary>
    /// The frame the field last began to change, the frame after which it held the change whole, or
    /// -1 while it has not, and the triangles its builds splatted between.
    /// </summary>
    /// <remarks>
    /// The field changes from the frame a still mesh is kept for one replacing it, a mesh settles
    /// or leaves, or a cascade is to be built, and holds the change once no build waits or runs,
    /// no region is to be built and no still mesh waits for its cascades or is kept.
    /// </remarks>
    public (long From, long To, int Triangles) LastChange { get; private set; } = (0, -1, 0);

    /// <summary>
    /// What keeps the field from holding a change whole, the cascades to be built whole or to have a
    /// region built, the still meshes that wait for their cascades and those kept for meshes
    /// replacing them.
    /// </summary>
    public (int[] Cascades, int Waiting, int Kept) Unsettled =>
        ([.. Enumerable.Range(0, Cascades).Where(c => _dirty[c] || _regions[c] is not null || _job?.Cascade == c)], _pending.Count, _kept.Count);

    private bool _quiet;
    private long _changedAt;
    private int _splattedSinceChange;

    // Counts the frames and the triangles the change in progress has taken.
    private void Track()
    {
        var quiet = _job is null && Array.IndexOf(_dirty, true) < 0 && Array.TrueForAll(_regions, region => region is null)
            && _pending.Count == 0 && _kept.Count == 0;
        if (!quiet && _quiet) (_changedAt, _splattedSinceChange) = (_frame, 0);
        if (!quiet || !_quiet) _splattedSinceChange += Splatted;
        if (!quiet || !_quiet) LastChange = (_changedAt, quiet ? _frame : -1, _splattedSinceChange);
        _quiet = quiet;
    }

    // A still mesh that left, its cascades made dirty to be built again without it.
    private void Leave(Instance instance)
    {
        MarkAround(_still[instance].Bounds, Follow(instance, _still[instance].Bounds, came: false));
        _still.Remove(instance);
        _pending.Remove(instance);
        _replacing.Remove(instance);
        _movedIn.Remove(instance);
        _builtIn.Remove(instance);
    }

    // A mesh drawn the same for SettleFrames frames running, which the cascades around it are built
    // again with and which, where it moved before it settled, is stamped until they have been.
    private void Settle(Instance instance, bool moved)
    {
        var bounds = _bounds(instance.Vertices).Transformed(instance.World);
        _still[instance] = (bounds, _frame);
        _pending.Add(instance);
        _builtIn.Remove(instance);
        if (moved) _movedIn.Add(instance);
        MarkAround(bounds, Follow(instance, bounds, came: true));
    }
}

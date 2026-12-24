using System.Numerics;
using System.Runtime.InteropServices;
using RadianceCascades;

namespace Engine;

/// <summary>
/// The turns of the light swept through the field's cells (<c>gi_sweep.slang</c>) as the CPU keeps
/// them, one cascade a frame from the coarsest to the finest. It says where each cascade of the
/// volume lies, which turn makes a cascade's walls again, and when the scene last changed.
/// </summary>
/// <remarks>
/// The field moves a cascade in the frame of its turn alone (<see cref="SceneFieldPlan.Turn"/>),
/// and the turn makes its walls and its light there, so in every frame drawn the field, the walls
/// and the light of a cascade lie at one corner, which is all a read of the volume knows of. In the
/// turn before, the next coarser cascade is told the corner, since it leaves the light at the finer
/// one's sides there. A cascade the field could not move after all rests through its turn.
/// </remarks>
internal sealed class SweepTurns
{
    /// <summary>
    /// The turns in which every cascade has one, and the most cascades the volume has. Over a field
    /// of fewer a turn whose cascade there is none of rests.
    /// </summary>
    public const int Round = 4;

    /// <summary>
    /// How many of its cells a cascade of the field moves by at least under the sweep. Two of its
    /// cells are as wide as one of the next coarser cascade, and at twice a block's cells its sides
    /// lie on that one's blocks, which the light at its sides is worked in.
    /// </summary>
    public const int SnapCells = 2 * SweepShape.Block;

    /// <summary>The ways light is carried along.</summary>
    private const int Ways = 96;

    /// <summary>
    /// The bytes of the frame's numbers, <c>SweepFrame</c> of <c>gi_sweep.slang</c>, where the
    /// cells lie, the places after them and the frame's origin.
    /// </summary>
    public const int FrameBytes = SweptLightRead.CellsBytes + (SweepLamps.Most + 1) * 16;

    /// <summary>The volume's shape, as many cascades as the field's.</summary>
    public SweepShape Shape { get; }

    /// <summary>
    /// The turns of a volume of <paramref name="cascades"/> cascades, not yet begun.
    /// </summary>
    public SweepTurns(int cascades = Round)
    {
        Shape = new SweepShape(SceneFieldPlan.Resolution, cascades, Ways);
        (_corner, _before, _walls) = (new Corner[cascades], new Corner[cascades], new bool[cascades]);
    }

    /// <summary>A corner counted in its cascade's cells.</summary>
    internal readonly record struct Corner(int X, int Y, int Z);

    private readonly Corner[] _corner, _before;
    private readonly bool[] _walls;
    // How far the program had moved its world when the volume was begun, and the finest cell then.
    private WorldStep _from;
    private float _cell;
    private bool _begun;

    /// <summary>The count of the frame's turn.</summary>
    public uint Turn { get; private set; }

    /// <summary>The last turn at which what the volume is worked from changed.</summary>
    public uint Changed { get; private set; }

    /// <summary>The cascade that has the turn.</summary>
    public int Cascade => Round - 1 - (int)(Turn % Round);

    /// <summary>The set of the ways the turn's cascade is swept along.</summary>
    public int Set => (int)((Turn + (uint)Cascade) / Round) % Shape.Sets;

    /// <summary>Whether the volume begins with this turn, holding nothing.</summary>
    public bool Begins { get; private set; }

    /// <summary>Whether the turn's cascade lies where the field has it, and so is worked.</summary>
    public bool Works { get; private set; }

    /// <summary>Whether the turn makes its cascade's walls again.</summary>
    public bool MakesWalls { get; private set; }

    /// <summary>
    /// Whether the turn's cascade is lit anew, in the turns after a change in which each set of its
    /// ways has one.
    /// </summary>
    public bool Lights => Works && Turn - Changed < (uint)(Round * (Shape.Sets + 1));

    /// <summary>Where a cascade lies.</summary>
    public Corner CornerOf(int cascade) => _corner[cascade];

    /// <summary>Where a cascade lay in the turn it had before.</summary>
    public Corner CornerBefore(int cascade) => _before[cascade];

    /// <summary>
    /// Says that a light, the sky or a surface's color changed before the frame's turn.
    /// </summary>
    public void Change() => Changed = Turn;

    /// <summary>
    /// Whether the volume holds light or begins to with this frame, which it does not until the
    /// field was whole once, <paramref name="moved"/> how far the program has moved its world in
    /// all.
    /// </summary>
    public bool Ready(SceneFieldPlan plan, WorldStep moved)
    {
        if (_begun && (_cell != plan.CellSize || !Follows(moved))) _begun = false;
        if (_begun) return true;
        plan.Turn = null;
        return Begin(plan, moved);
    }

    /// <summary>
    /// Takes the frame's turn of a volume that is ready, after the field's plan of the frame.
    /// </summary>
    public void Take(SceneFieldPlan plan, WorldStep moved)
    {
        foreach (var build in plan.Builds)
            if (build.Last) Mark(build.Cascade);
        foreach (var brick in plan.Bricks) Mark(brick.Cascade);

        var cascade = Cascade;
        Works = false;
        if (cascade < Shape.Cascades && Lies(plan, cascade, moved, out var at)) (Works, _corner[cascade]) = (at == _corner[cascade], at);
        MakesWalls = Works && _walls[cascade];
        if (MakesWalls) (_walls[cascade], Changed) = (false, Turn);
        // The next turn's cascade moves, a finer one only where the one that has the turn holds it
        // there and is worked, since that keeps the light at its sides.
        var next = cascade == 0 ? Round - 1 : cascade - 1;
        var place = next < Shape.Cascades ? plan.NextPlaceOf(next) : null;
        if (place is { } to && Counted(plan, next, to, moved) is var told && (next == Shape.Cascades - 1 || Works && Holds(next + 1, told)))
            (_corner[next], _walls[next], Changed) = (told, true, Turn);
        else place = null;
        plan.Turn = (next, place, Shape.Cascades);
    }

    /// <summary>Ends the frame's turn, once it was recorded.</summary>
    public void End()
    {
        if (Works) _before[Cascade] = _corner[Cascade];
        Begins = false;
        Turn++;
    }

    /// <summary>Lets the volume go, and the field's plan move as it will.</summary>
    public void Forget(SceneFieldPlan? plan)
    {
        _begun = false;
        if (plan is not null) plan.Turn = null;
    }

    /// <summary>
    /// Writes the frame's numbers, each cascade's corners and where it lies against the frame's
    /// origin, given in the numbers of the world as the program has moved it, the places the
    /// lamps' light is worked again within, and that origin in the numbers the cells are counted
    /// by.
    /// </summary>
    public void Write(Span<byte> bytes, RenderOrigin origin, WorldStep moved, ReadOnlySpan<Vector4> places)
    {
        var ints = MemoryMarshal.Cast<byte, int>(bytes);
        var floats = MemoryMarshal.Cast<byte, float>(bytes);
        const int before = 4 * Round, lies = 2 * before, first = 3 * before;
        for (int c = 0; c < Shape.Cascades; c++)
        {
            var at = 4 * c;
            (ints[at], ints[at + 1], ints[at + 2]) = (_corner[c].X, _corner[c].Y, _corner[c].Z);
            (ints[before + at], ints[before + at + 1], ints[before + at + 2]) = (_before[c].X, _before[c].Y, _before[c].Z);
            // A cascade that moves in the next turn holds its light where it lay till then.
            var waits = c != Cascade && _corner[c] != _before[c];
            var lit = waits ? _before[c] : _corner[c];
            ints[at + 3] = waits ? 1 : 0;
            var cell = (double)_cell * (1 << c);
            floats[lies + at] = (float)(lit.X * cell + moved.X - _from.X - origin.X);
            floats[lies + at + 1] = (float)(lit.Y * cell + moved.Y - _from.Y - origin.Y);
            floats[lies + at + 2] = (float)(lit.Z * cell + moved.Z - _from.Z - origin.Z);
            floats[lies + at + 3] = (float)cell;
        }
        var kept = MemoryMarshal.Cast<float, Vector4>(floats[first..]);
        for (int i = 0; i < places.Length; i++) kept[i] = origin.Against(places[i]);
        // Less whole widths of the coarsest cascade, so the numbers stay as small as the volume and
        // each cell is kept where it was.
        var wide = (double)_cell * (1 << (Shape.Cascades - 1)) * Shape.Size;
        float Counted(double at) => (float)(at - Math.Floor(at / wide) * wide);
        kept[SweepLamps.Most] = new Vector4(Counted(origin.X - moved.X + _from.X), Counted(origin.Y - moved.Y + _from.Y), Counted(origin.Z - moved.Z + _from.Z), 0);
    }

    /// <summary>Whether the volume was begun, and so holds light from its first turn on.</summary>
    public bool Holding => _begun;

    // Begins the volume where the field lies, once every cascade of it is built.
    private bool Begin(SceneFieldPlan plan, WorldStep moved)
    {
        if (!plan.Whole) return false;
        (_from, _cell) = (moved, plan.CellSize);
        for (int c = 0; c < Shape.Cascades; c++)
        {
            if (!Lies(plan, c, moved, out var at)) return false;
            (_corner[c], _before[c], _walls[c]) = (at, at, true);
        }
        (Turn, Changed, _begun, Begins) = (0, 0, true, true);
        return true;
    }

    // Whether the program moved its world by a whole number of blocks of every cascade since the
    // volume was begun, so each cell still stands for the place it did.
    private bool Follows(WorldStep moved)
    {
        var block = (double)_cell * (1 << (Shape.Cascades - 1)) * SweepShape.Block;
        static bool Whole(double by, double block) => Math.Abs(by / block - Math.Round(by / block)) < 1e-6;
        return Whole(moved.X - _from.X, block) && Whole(moved.Y - _from.Y, block) && Whole(moved.Z - _from.Z, block);
    }

    // The corner the field has a cascade at, or false where it is not built.
    private bool Lies(SceneFieldPlan plan, int cascade, WorldStep moved, out Corner corner)
    {
        corner = default;
        if (plan.BuiltOrigin(cascade) is not { } at) return false;
        corner = Counted(plan, cascade, at, moved);
        return true;
    }

    // A place of a cascade's corner in its cells, in the numbers of the world as the volume was
    // begun.
    private Corner Counted(SceneFieldPlan plan, int cascade, Vector3 at, WorldStep moved)
    {
        var cell = (double)plan.CellOf(cascade);
        return new Corner((int)Math.Round((at.X - moved.X + _from.X) / cell), (int)Math.Round((at.Y - moved.Y + _from.Y) / cell),
            (int)Math.Round((at.Z - moved.Z + _from.Z) / cell));
    }

    // Whether a cascade holds the next finer one laid at a corner.
    private bool Holds(int cascade, Corner finer)
    {
        bool Within(int finer, int corner) => finer / 2 >= corner && finer / 2 + Shape.Size / 2 <= corner + Shape.Size;
        return Within(finer.X, _corner[cascade].X) && Within(finer.Y, _corner[cascade].Y) && Within(finer.Z, _corner[cascade].Z);
    }

    // A cascade the field changed in, and the next finer one, whose sides read it.
    private void Mark(int cascade)
    {
        if (cascade >= Shape.Cascades) return;
        _walls[cascade] = true;
        if (cascade > 0) _walls[cascade - 1] = true;
    }
}

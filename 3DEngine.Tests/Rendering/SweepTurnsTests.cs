using System.Numerics;
using FluentAssertions;

namespace Engine.Tests.Rendering;

/// <summary>
/// The turns of the light swept through the field's cells, followed as the passes write them while
/// an eye walks through the steps of the field's cascades, with the places a turn works the lamps'
/// light again within.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SweepTurnsTests
{
    private const int Size = SceneFieldPlan.Resolution, Cascades = SweepTurns.Round;

    // The farthest cell from the eye along an axis that a pixel takes light of, the corner beside
    // the last cell the module's read asks.
    private const int Read = 22;

    // What a walk counted. Moves are the moves of a cascade of the volume and MoveTurns the turns
    // worked straight after one, Off the turns worked with the field at another corner than the
    // volume's, and Apart the cells whose stops and light belonged to two places after a turn. By
    // cascade, Elsewhere are the cells of the field's window whose stops or light belonged to
    // another place, Stale those of them about the eye that a pixel takes light of, and Beyond the
    // cells about the eye that the window did not reach.
    private readonly record struct Counts(int Moves, int MoveTurns, int Off, long Apart, long[] Elsewhere, long[] Stale, long[] Beyond)
    {
        public override string ToString() => $"{Moves} moves, {MoveTurns} worked, {Off} off, {Apart} apart, elsewhere {string.Join('/', Elsewhere)}, "
            + $"stale {string.Join('/', Stale)}, beyond {string.Join('/', Beyond)}";
    }

    [Theory]
    [InlineData(SceneFieldConfig.DefaultTriangleBudget)]
    [InlineData(20_000)]
    [InlineData(2_100)]
    public void A_Cells_Stops_And_Its_Light_Belong_To_One_Place_Through_Every_Shift(int triangleBudget)
    {
        // Walked as the turns move the field, then with the field moving as the eye does, and with
        // the walls of a moved cascade left as they were, each of which leaves cells of two places.
        var held = Walk(triangleBudget, holds: true, walls: true);
        var free = Walk(triangleBudget, holds: false, walls: true);
        var unmade = Walk(triangleBudget, holds: true, walls: false);
        held.Moves.Should().BeGreaterThan(10, "the walk passes steps of the cascades");
        held.MoveTurns.Should().Be(held.Moves, "a cascade that moved is worked in that frame's turn, {0}", held);
        held.Off.Should().Be(0, "a turn is worked where the field lies, {0}", held);
        held.Apart.Should().Be(0, "a cell's stops and its light are made for one place, {0}", held);
        held.Elsewhere.Should().OnlyContain(cells => cells == 0, "the volume follows the field, {0}", held);
        held.Stale.Should().OnlyContain(cells => cells == 0, "a pixel takes light of its own place, {0}", held);
        held.Beyond[..^1].Should().OnlyContain(cells => cells == 0, "every cascade but the coarsest reaches past what is read of it, {0}", held);
        free.Elsewhere.Should().Contain(cells => cells > 0, "a field that moves out of turn leaves the volume behind, {0}", free);
        unmade.Apart.Should().BeGreaterThan(0, "walls not made again are another place's, {0}", unmade);
    }

    private static Counts Walk(int triangleBudget, bool holds, bool walls)
    {
        var plan = new SceneFieldPlan(Cascades, 0.25f, 2, triangleBudget: triangleBudget, triangles: _ => 1024, snapCells: SweepTurns.SnapCells);
        var drawn = SceneFieldTests.AllSections();
        var eye = new Vector3(-20, 2, -10);
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(eye, drawn);
        var turns = new SweepTurns();
        turns.Ready(plan, default).Should().BeTrue();
        SweepTurns.Corner FieldAt(int c)
        {
            var origin = plan.BuiltOrigin(c)!.Value / plan.CellOf(c);
            return new((int)MathF.Round(origin.X), (int)MathF.Round(origin.Y), (int)MathF.Round(origin.Z));
        }

        // The place each cell's stops and light were last worked out for, by the cell's index along
        // each axis, since an index is one of its axis alone.
        var (stops, light) = (new int[Cascades, 3, Size], new int[Cascades, 3, Size]);
        var (moves, moveTurns, off, apart) = (0, 0, 0, 0L);
        var (elsewhere, stale, beyond) = (new long[Cascades], new long[Cascades], new long[Cascades]);
        var (lay, moved) = (Enumerable.Range(0, Cascades).Select(turns.CornerOf).ToArray(), new bool[Cascades]);
        for (int turn = 0; turn < 800; turn++)
        {
            eye += new Vector3(0.05f, 0, 0.03f);
            if (turn > 0) plan.Update(eye, drawn);
            turns.Take(plan, default);
            if (!holds) plan.Turn = null;
            if (turns.Works)
            {
                var cascade = turns.Cascade;
                var (at, field) = (turns.CornerOf(cascade), FieldAt(cascade));
                if (moved[cascade]) moveTurns++;
                moved[cascade] = false;
                if (field != at) off++;
                if (turns.MakesWalls && (walls || turn < SweepTurns.Round)) Lay(stops, cascade, field, at);
                Lay(light, cascade, at, at);
                apart += Differing((axis, i) => stops[cascade, axis, i] == light[cascade, axis, i], 0, Size);
            }
            for (int c = 0; c < Cascades; c++)
            {
                if (turns.CornerOf(c) != lay[c]) (lay[c], moved[c], moves) = (turns.CornerOf(c), true, moves + 1);
                if (turn < SweepTurns.Round) continue;
                var (of, corner, middle) = (c, FieldAt(c), eye / plan.CellOf(c));
                int[] lies = [corner.X, corner.Y, corner.Z], eyes = [(int)MathF.Floor(middle.X), (int)MathF.Floor(middle.Y), (int)MathF.Floor(middle.Z)];
                elsewhere[c] += Differing((axis, i) => light[of, axis, lies[axis] + i & Size - 1] == lies[axis] + i, 0, Size)
                    + Differing((axis, i) => stops[of, axis, lies[axis] + i & Size - 1] == lies[axis] + i, 0, Size);
                // The cells a pixel takes, short of the window's last cell but for the coarsest.
                bool Taken(int axis, int i) => of == Cascades - 1 || Math.Abs(eyes[axis] + i - lies[axis] - Size / 2) < Size / 2;
                bool In(int axis, int i) => Taken(axis, i) && eyes[axis] + i >= lies[axis] && eyes[axis] + i < lies[axis] + Size;
                bool Right(int axis, int i) => In(axis, i) && light[of, axis, eyes[axis] + i & Size - 1] == eyes[axis] + i;
                beyond[c] += Differing(In, -Read, Read + 1) - Differing(Taken, -Read, Read + 1);
                stale[c] += Differing(Right, -Read, Read + 1) - Differing(In, -Read, Read + 1);
            }
            turns.End();
        }
        return new(moves, moveTurns, off, apart, elsewhere, stale, beyond);
    }

    // Writes the place of each cell of a window laid at one corner under the index it has in the
    // volume laid at another, as a pass over the cells does.
    private static void Lay(int[,,] places, int cascade, SweepTurns.Corner window, SweepTurns.Corner volume)
    {
        int[] from = [window.X, window.Y, window.Z], kept = [volume.X, volume.Y, volume.Z];
        for (int axis = 0; axis < 3; axis++)
            for (int i = 0; i < Size; i++) places[cascade, axis, kept[axis] + i & Size - 1] = from[axis] + i;
    }

    // How many cells of a box of the indices from one to before another differ along any axis.
    private static long Differing(Func<int, int, bool> same, int from, int to)
    {
        long alike = 1, all = 1;
        for (int axis = 0; axis < 3; axis++)
            (alike, all) = (alike * Enumerable.Range(from, to - from).Count(i => same(axis, i)), all * (to - from));
        return all - alike;
    }

    [Fact]
    public void A_Finer_Cascades_Sides_Lie_On_The_Blocks_Of_The_Next_Coarser_One_At_The_Sweeps_Step_Alone()
    {
        // A coarser cascade leaves its light at a finer one's sides block by block, so a side that
        // cut a block would take light of cells the block had not reached. Two of the finer cells
        // are as wide as one of the coarser, a block is eight cells, and so a side lies on a block
        // where the finer cascades move by sixteen cells, and at places of the eye off any grid it
        // does not where they move by eight.
        Cut(SweepTurns.SnapCells).Should().Be(0, "at the sweep's step every side lies on a block");
        Cut(SceneFieldPlan.LeastSnap).Should().BeGreaterThan(0, "at half of it a side cuts blocks");

        static int Cut(int snapCells)
        {
            var plan = new SceneFieldPlan(Cascades, 0.25f, 4, snapCells: snapCells);
            var cut = 0;
            for (int place = 0; place < 200; place++)
            {
                var eye = new Vector3(-31.37f + place * 0.713f, 2.19f - place * 0.291f, 17.03f + place * 0.457f);
                for (int c = 0; c < Cascades - 1; c++)
                {
                    var (finer, coarser) = (plan.OriginAround(c, eye) / plan.CellOf(c + 1), plan.OriginAround(c + 1, eye) / plan.CellOf(c + 1));
                    for (int axis = 0; axis < 3; axis++)
                        for (int side = 0; side <= Size / 2; side += Size / 2)
                            if ((int)MathF.Round(finer[axis] + side - coarser[axis]) % RadianceCascades.SweepShape.Block != 0) cut++;
                }
            }
            return cut;
        }
    }

    // The numbers of a lamp at a place with a reach and a color.
    private static float[] LampAt(float x, float reach, float color)
    {
        var lamp = new float[SweepLamps.Lamp];
        (lamp[0], lamp[1], lamp[2], lamp[3], lamp[8]) = (x, 1, 0, reach, color);
        return lamp;
    }

    [Fact]
    public void A_Turn_Names_The_Places_Of_The_Lamps_That_Changed_Since_The_Cascades_Last_One()
    {
        var lamps = new SweepLamps();
        var places = new Vector4[SweepLamps.Most];
        float[] first = LampAt(0, 3, 1), second = LampAt(10, 4, 1);
        int Turn(int cascade, params float[][] lit) => lamps.Turn(cascade, lit.SelectMany(lamp => lamp).ToArray(), places);

        Turn(0, first, second).Should().Be(-1, "a cascade lit by nothing yet works every cell");
        Turn(0, first, second).Should().Be(0, "nothing changed");
        Turn(0, second, first).Should().Be(0, "nor does the lamps' order count");
        Turn(0, LampAt(1, 3, 1), second).Should().Be(2, "a lamp that moved is named where it is and where it was");
        places[..2].Should().Equal(new Vector4(1, 1, 0, 3), new Vector4(0, 1, 0, 3));
        Turn(0, LampAt(1, 3, 1)).Should().Be(1, "a lamp switched off is named where it was");
        places[0].Should().Be(new Vector4(10, 1, 0, 4));
        Turn(0, LampAt(1, 3, 2)).Should().Be(2, "a lamp of another color is named with the one it was");
        Turn(1, LampAt(1, 3, 2)).Should().Be(-1, "each cascade keeps what it was lit by itself");

        lamps.Built(new Vector3(3.5f, 0, -1), new Vector3(5, 2, 1));
        Turn(0, LampAt(1, 3, 2)).Should().Be(1, "a box the field was built again in lies in the lamp's reach");
        Turn(1, LampAt(1, 3, 2)).Should().Be(1, "and each cascade reads it in its own turn");
        Turn(0, LampAt(1, 3, 2)).Should().Be(0, "once");
        lamps.Built(new Vector3(4.5f, 0, -1), new Vector3(5, 2, 1));
        Turn(0, LampAt(1, 3, 2)).Should().Be(0, "a box past its reach is none of the lamp's");

        var many = Enumerable.Range(0, 9).Select(i => LampAt(i, 3, 1)).ToArray();
        Turn(0, many);
        Turn(0, [.. many[..1], .. Enumerable.Range(1, 8).Select(i => LampAt(i, 3, 2))]).Should().Be(SweepLamps.Most, "eight lamps that changed fill the places");
        Turn(0, many.Select(lamp => LampAt(lamp[0], 3, 3)).ToArray()).Should().Be(-1, "past them every cell is worked");
        lamps.Forget();
        Turn(0, many).Should().Be(-1, "a cascade that forgot its lamps works every cell");
    }

    [Fact]
    public void A_Turn_In_Which_No_Lamp_Changed_Allocates_Nothing()
    {
        var plan = new SceneFieldPlan(Cascades, 0.25f, 4, snapCells: SweepTurns.SnapCells);
        var drawn = SceneFieldTests.AllSections();
        for (int frame = 0; frame < 4000 && !plan.Whole; frame++) plan.Update(Vector3.Zero, drawn);
        var (turns, lamps) = (new SweepTurns(), new SweepLamps());
        var lit = Enumerable.Range(0, 32).SelectMany(i => LampAt(i, 3, 1)).ToArray();
        turns.Ready(plan, default).Should().BeTrue();
        // The turns begun, and what the runtime makes at a method's first runs made with them.
        Frames(200);
        // The least of a few rounds, since a background collection that another test's threads
        // bring on adds the unused rest of this thread's allocation buffer to its count.
        var allocated = long.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Frames(200);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        allocated.Should().Be(0, "a turn compares the lamps in place");

        void Frames(int count)
        {
            Span<Vector4> places = stackalloc Vector4[SweepLamps.Most];
            Span<byte> bytes = stackalloc byte[SweepTurns.FrameBytes];
            for (int i = 0; i < count; i++)
            {
                turns.Ready(plan, default);
                turns.Take(plan, default);
                var named = lamps.Turn(turns.Cascade, lit, places);
                turns.Write(bytes, default, default, places[..Math.Max(named, 0)]);
                turns.End();
            }
        }
    }
}

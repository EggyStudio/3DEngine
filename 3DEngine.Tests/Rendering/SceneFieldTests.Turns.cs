using System.Numerics;
using FluentAssertions;

namespace Engine.Tests.Rendering;

// Cascades that move one a frame, each in its turn alone (SceneFieldPlan.Turn).
public sealed partial class SceneFieldTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(SceneFieldConfig.DefaultTriangleBudget)]
    [InlineData(20_000)]
    [InlineData(2_100)]
    public void A_Cascade_That_Moves_In_Its_Turn_Alone_Builds_Its_Slab_Alone(int triangleBudget)
    {
        var held = Walk(triangleBudget, holds: true);
        var free = Walk(triangleBudget, holds: false);
        held.Waited.Should().BeGreaterThan(0, "a turn's cascade the budget had nothing left for waits, {0}", held);
        held.Moved.Should().BeGreaterThan(0, "the walk passes steps of the cascades, {0}", held);
        held.Outside.Should().Be(0, "no cascade moves out of its turn, {0}", held);
        held.After.Should().BeGreaterThan(0, "a cascade that waited shifts in a later turn, {0}", held);
        held.Wide.Should().Be(0, "and builds the cells that came in alone, {0}", held);
        free.Outside.Should().BeGreaterThan(0, "with no turns the cascades move as the eye does, {0}", free);
        (held.Whole, free.Whole).Should().Be((0, 0), "no cascade is built whole for a step, {0} and {1}", held, free);
    }

    // Walks an eye through the sections, the cascades moving each in its turn or as the eye does,
    // and counts the frames the turn's cascade waited in, those it moved in, the moves of the other
    // cascades, the whole builds of cascades the eye had moved by less than half their width, the
    // shifts of a cascade that had waited, and those of them that built more than the cells that
    // came in.
    private static (int Waited, int Moved, int Outside, int Whole, int After, int Wide) Walk(int triangleBudget, bool holds)
    {
        const int Cascades = 4;
        var plan = new SceneFieldPlan(Cascades, 0.25f, 2, triangleBudget: triangleBudget, triangles: _ => SectionTriangles, snapCells: SweepTurns.SnapCells);
        var drawn = AllSections();
        var eye = new Vector3(-20, 2, -10);
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(eye, drawn);
        plan.Built.Should().BeTrue();
        var (waited, moved, outside, whole, after, wide) = (0, 0, 0, 0, 0, 0);
        var waiting = new bool[Cascades];
        for (int turn = 0; turn < 800; turn++)
        {
            var cascade = Cascades - 1 - turn % Cascades;
            eye += new Vector3(0.05f, 0, 0.03f);
            var before = Enumerable.Range(0, Cascades).Select(c => plan.BuiltOrigin(c)!.Value).ToArray();
            plan.Turn = holds ? (cascade, plan.NextPlaceOf(cascade), Cascades) : null;
            plan.Update(eye, drawn);
            outside += Enumerable.Range(0, Cascades).Count(c => c != cascade && plan.BuiltOrigin(c) != before[c]);
            if (plan.BuiltOrigin(cascade) != before[cascade]) moved++;
            else if (before[cascade] != plan.OriginAround(cascade, eye)) (waited, waiting[cascade]) = (waited + 1, holds);
            foreach (var build in plan.Builds.Where(build => build.ShiftAxis >= 0 && waiting[build.Cascade]))
            {
                after++;
                if (build.Cells!.Value.Count != (Math.Abs(build.ShiftCells) + 1) * SceneFieldPlan.Resolution * SceneFieldPlan.Resolution) wide++;
                waiting[build.Cascade] = false;
            }
            foreach (var build in plan.Builds.Where(build => build.Cells is null && build.First))
            {
                var by = Vector3.Abs(build.Origin - before[build.Cascade]) / plan.CellOf(build.Cascade);
                if (MathF.Max(by.X, MathF.Max(by.Y, by.Z)) < SceneFieldPlan.Resolution / 2) whole++;
            }
        }
        return (waited, moved, outside, whole, after, wide);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_Far_Cascade_Past_Those_That_Take_Turns_Moves_As_The_Eye_Does()
    {
        // Two cascades that take turns, the coarser first, and the far one, which the light swept
        // through the others knows nothing of and gives no turn.
        var plan = new SceneFieldPlan(2, 0.25f, 4, farCell: SceneFieldPlan.FarCellFor(200, 2, 0.25f), snapCells: SweepTurns.SnapCells);
        var drawn = AllSections();
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(Vector3.Zero, drawn);
        plan.Built.Should().BeTrue();
        const int Far = 2;
        var eye = new Vector3(SweepTurns.SnapCells * plan.CellOf(Far), 0, 0);
        plan.BuiltOrigin(Far).Should().NotBe(plan.OriginAround(Far, eye));
        for (int frame = 0; frame < 200; frame++)
        {
            var cascade = 1 - frame % 2;
            plan.Turn = (cascade, plan.NextPlaceOf(cascade), plan.Counted);
            plan.Update(eye, drawn);
        }
        for (int c = 0; c < plan.Cascades; c++)
            plan.BuiltOrigin(c).Should().Be(plan.OriginAround(c, eye), "cascade {0} of {1} follows the eye", c, plan.Cascades);
    }
}

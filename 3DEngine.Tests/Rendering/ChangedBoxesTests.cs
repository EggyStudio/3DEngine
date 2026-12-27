using System.Numerics;
using FluentAssertions;

namespace Engine.Tests.Rendering;

/// <summary>
/// The boxes of the world that something changed within, kept apart where they lie apart.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ChangedBoxesTests
{
    private static SceneFieldPlan.Box Cube(float x, float y = 0, float z = 0, float half = 0.5f) =>
        new(new Vector3(x, y, z) - new Vector3(half), new Vector3(x, y, z) + new Vector3(half));

    [Fact]
    public void A_Box_Is_One_With_All_It_Overlaps_And_With_What_The_Joined_Box_Overlaps_In_Turn()
    {
        // The last overlaps the first cube alone, and the box around the two the second, which the
        // last was held against before.
        var boxes = new List<SceneFieldPlan.Box>();
        foreach (var box in new[] { Cube(1, 1), Cube(0.2f, 3), Cube(9) }) ChangedBoxes.Join(boxes, box, 8);
        boxes.Should().HaveCount(3, "none of them overlaps another");
        var last = new SceneFieldPlan.Box(new Vector3(1, 1, 0), new Vector3(1.4f, 2.8f, 0.2f));
        last.Overlaps(Cube(0.2f, 3)).Should().BeFalse();
        ChangedBoxes.Join(boxes, last, 8);
        boxes.Should().BeEquivalentTo([Cube(9), Cube(0.2f, 3).With(Cube(1, 1))]);
    }

    [Fact]
    public void Past_The_Most_The_Two_Nearest_Are_Joined_And_The_Rest_Stay_As_They_Are()
    {
        var boxes = new List<SceneFieldPlan.Box>();
        foreach (var x in new[] { 0f, 20, 23, 40 }) ChangedBoxes.Join(boxes, Cube(x), 3);
        boxes.Should().BeEquivalentTo([Cube(0), Cube(40), Cube(20).With(Cube(23))]);
        ChangedBoxes.Join(boxes, Cube(42), 3);
        boxes.Should().BeEquivalentTo([Cube(0), Cube(20).With(Cube(23)), Cube(40).With(Cube(42))]);
    }

    [Fact]
    public void Two_Lights_Reaches_That_Overlap_Stay_Two_And_One_Within_Another_Is_Left_Out()
    {
        var boxes = new List<SceneFieldPlan.Box>();
        foreach (var box in new[] { Cube(0, half: 1), Cube(0, half: 3), Cube(4, half: 3), Cube(4, half: 2) }) ChangedBoxes.Put(boxes, box, 8);
        boxes.Should().Equal(Cube(0, half: 3), Cube(4, half: 3));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(400)]
    public void A_List_Kept_To_The_Most_The_Store_Takes_Holds_Every_Box_It_Was_Given(int count)
    {
        var random = new Random(7);
        var given = Enumerable.Range(0, count)
            .Select(_ => Cube(random.NextSingle() * 60, random.NextSingle() * 8, random.NextSingle() * 60, 0.2f + random.NextSingle() * 2)).ToArray();
        var kept = new List<SceneFieldPlan.Box>(given);
        ChangedBoxes.Keep(kept, GpuSplitStore.MostChanges);
        if (count <= GpuSplitStore.MostChanges) kept.Should().Equal(given, "a list of no more is left as it is");
        kept.Count.Should().BeLessThanOrEqualTo(GpuSplitStore.MostChanges);
        given.Should().OnlyContain(box => kept.Any(k => k.Holds(box)));
        ChangedBoxes.Around(kept).Should().Be(ChangedBoxes.Around(given), "joining takes in nothing past them all");
    }
}

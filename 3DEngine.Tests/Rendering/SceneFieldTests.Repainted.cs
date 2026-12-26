using System.Numerics;
using FluentAssertions;

namespace Engine.Tests.Rendering;

public sealed partial class SceneFieldTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void A_Still_Mesh_Painted_Again_Where_It_Stands_Goes_Into_The_Field_At_Once_And_Is_Stamped_Nowhere()
    {
        // A cube still in both cascades, then drawn of the same vertices through the same matrix
        // in another color, as a mesh is once its texture has loaded or a panel's light is put
        // out. It has not moved, so it is still at once, both cascades are built again with its
        // new paint within the two frames the budget of one mesh a frame takes, and nothing is
        // stamped as a box. Taken as moved, it would wait the frames a moving figure waits to
        // settle, stamped as its box all that while, a building's box filling every room in it.
        var plan = new SceneFieldPlan(2, 0.25f, 1, triangleBudget: 12, triangles: _ => 12);
        var eye = new Vector3(0.1f, 0.1f, 0.1f);
        for (int frame = 0; frame <= SceneFieldPlan.SettleFrames + 2; frame++) plan.Update(eye, [At(Vector3.Zero)]);
        plan.Builds.Should().BeEmpty("both cascades are built with the cube");

        var painted = At(Vector3.Zero).Item1 with { Color = new Vector3(0.8f, 0.4f, 0.2f) };
        var built = new HashSet<int>();
        for (int frame = 1; frame <= 2; frame++)
        {
            plan.Update(eye, [(painted, false)]);
            plan.Shapes.Should().BeEmpty($"the cube painted again stands where it stood, {frame} frames on");
            foreach (var build in plan.Builds.Where(b => b.Instances.Contains(painted))) built.Add(build.Cascade);
        }
        built.Should().BeEquivalentTo([0, 1], "both cascades are built again with the cube's new paint within two frames");
        plan.StillCount.Should().Be(1, "the cube painted again is the one still mesh");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_Mesh_Painted_Again_As_It_Settles_Settles_When_It_Would_Have_And_Is_Stamped_Nowhere()
    {
        // A cube drawn three frames and then drawn again in another color, as a mesh whose texture
        // loads while it settles. It goes on settling from the frames it had, still when the cube
        // would have been, and is stamped nowhere meanwhile.
        var plan = new SceneFieldPlan(2, 0.25f, 1, triangleBudget: 12, triangles: _ => 12);
        var eye = new Vector3(0.1f, 0.1f, 0.1f);
        for (int frame = 0; frame < 3; frame++) plan.Update(eye, [At(Vector3.Zero)]);
        var painted = (At(Vector3.Zero).Item1 with { Color = new Vector3(0.8f, 0.4f, 0.2f) }, false);
        for (int frame = 3; frame < SceneFieldPlan.SettleFrames - 1; frame++)
        {
            plan.Update(eye, [painted]);
            plan.Shapes.Should().BeEmpty($"the cube painted again stands where it stood at frame {frame}");
            plan.StillCount.Should().Be(0, "it has not yet been drawn the same for the frames a mesh settles in");
        }
        plan.Update(eye, [painted]);
        plan.StillCount.Should().Be(1, "it is still when the cube would have been");
        plan.Shapes.Should().BeEmpty();
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Lamp_Carried_As_A_Glow_Light_Is_The_Same_Still_Mesh_However_Bright_It_Is(bool reordered)
    {
        // A cube that emits beside one that does not, whose light changes at every frame. The field
        // marks its cells as a glow light's and nothing reads its light there, so nothing is built
        // again, whether the meshes are read by the places they were drawn in or, drawn the other
        // way about at every frame, each looked up. Its cells lend no light with it out either, so
        // one switched off and on builds nothing.
        var (built, plan, eye) = (0, Lit(carried: true), new Vector3(0.1f, 0.1f, 0.1f));
        for (int frame = 0; frame < 40; frame++) built += Step(plan, eye, 1 + frame % 7, reordered && frame % 2 == 1);
        built.Should().Be(0, "the field keeps the lamp as it was built");
        plan.StillCount.Should().Be(2, "both meshes are still");
        plan.Shapes.Should().BeEmpty("neither is stamped as a box");

        for (int frame = 0; frame < 40; frame++) built += Step(plan, eye, frame % 20 < 10 ? 0 : 1, reordered && frame % 2 == 1);
        built.Should().Be(0, "the field keeps the lamp as it was built, out and lit again");
        plan.StillCount.Should().Be(2, "the lamp is still while it is out");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void An_Emissive_Mesh_The_Field_Itself_Lights_By_Is_Built_Again_As_Its_Light_Changes()
    {
        // The same cube too large to be a glow light, whose light the rays read from the field's
        // cells, so the cells are built again as it changes.
        var plan = Lit(carried: false);
        Enumerable.Range(0, 8).Sum(frame => Step(plan, new Vector3(0.1f, 0.1f, 0.1f), 1 + frame % 7, false))
            .Should().BeGreaterThan(4, "its light in the field follows the mesh's");

        foreach (var (light, why) in new[] { (0f, "out"), (1f, "lit again") })
            Enumerable.Range(0, 4).Sum(frame => Step(plan, new Vector3(0.1f, 0.1f, 0.1f), light, false))
                .Should().Be(2, $"each of the two cascades is built once with it {why}");
    }

    // A plan whose two cascades are built with a cube and, beside it, one that emits.
    private static SceneFieldPlan Lit(bool carried)
    {
        var plan = new SceneFieldPlan(2, 0.25f, 2, carried: instance => carried && instance.Emission != Vector3.Zero);
        for (int frame = 0; frame <= SceneFieldPlan.SettleFrames + 4; frame++) Step(plan, new Vector3(0.1f, 0.1f, 0.1f), 1, false);
        plan.Builds.Should().BeEmpty("both cascades are built with the two cubes");
        return plan;
    }

    // Draws the cube and the lamp at a brightness for a frame, the lamp first where the order is
    // turned, and gives how many builds the frame makes.
    private static int Step(SceneFieldPlan plan, Vector3 eye, float light, bool turned)
    {
        var (cube, lamp) = (At(Vector3.Zero), At(new Vector3(2, 0, 0)));
        lamp.Item1 = lamp.Item1 with { Emission = new Vector3(light) };
        plan.Update(eye, turned ? [lamp, cube] : [cube, lamp]);
        return plan.Builds.Count;
    }
}

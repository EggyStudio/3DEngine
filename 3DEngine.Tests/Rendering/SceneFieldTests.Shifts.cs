using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// A cascade the eye moved by whole cells shifted as a clipmap is, the cells it keeps moved on the
// GPU and the slab it brings in built alone, which holds the field a build of the whole cascade at
// its new corner holds.
public sealed partial class SceneFieldTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(8)]
    [InlineData(16)]
    public void A_Move_Of_The_Eye_By_Whole_Cells_Shifts_Its_Cascade_And_Builds_The_Slab_It_Brings_In_Alone(int snap)
    {
        // The sections built around the eye, then the eye moved along x by a snap of the first
        // cascade's grid, its cells a quarter wide.
        var moved = snap * 0.25f;
        var plan = new SceneFieldPlan(2, 0.25f, 2, triangles: _ => SectionTriangles, snapCells: snap);
        var drawn = AllSections();
        var eye = new Vector3(0, 2, 0);
        for (int frame = 0; frame < 400 && !plan.Built; frame++) plan.Update(eye, drawn);
        plan.Built.Should().BeTrue();
        var before = plan.BuiltOrigin(0)!.Value;

        eye = new Vector3(moved, 2, 0);
        plan.Update(eye, drawn);
        var shift = plan.Builds.Should().ContainSingle(build => build.Cascade == 0).Subject;
        shift.ShiftAxis.Should().Be(0, "the eye moved along x");
        shift.ShiftCells.Should().Be(snap, "the eye moved by as many cells of a quarter");
        shift.Cells.Should().Be(new SceneFieldPlan.CellBox(SceneFieldPlan.Resolution - snap - 1, 0, 0, 63, 63, 63), "the slab the move brings in at the side ahead and the layer that lay outermost there");
        plan.BuiltOrigin(0).Should().Be(before + new Vector3(moved, 0, 0), "the slab is built in the frame, and the passes read the cascade at its new corner from there on");
        shift.Instances.Should().OnlyContain(instance => instance.World.Translation.X + 4 >= before.X + moved + (SceneFieldPlan.Resolution - snap - 2 - SceneFieldPlan.Band) * 0.25f,
            "the slab's build splats the sections within the band of its cells alone");
        shift.Instances.Length.Should().BeLessThan(drawn.Count / 2, "a slab of a quarter of the cascade at most holds few of the sections");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(8)]
    [InlineData(16)]
    public void A_Cascade_Stays_Where_It_Was_And_The_Field_Whole_Until_Its_Shifts_Slab_Is_Built(int snap)
    {
        // A section a frame, so the last cascade's slab is built over frames, at the field's edge.
        var plan = new SceneFieldPlan(2, 0.25f, 2, triangleBudget: 1, triangles: _ => SectionTriangles, snapCells: snap);
        var drawn = AllSections();
        var eye = new Vector3(0, 2, 0);
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(eye, drawn);
        plan.Built.Should().BeTrue();
        var before = plan.BuiltOrigin(1);

        // A snap of the last cascade's grid along x, its cells a half wide.
        eye = new Vector3(snap * 0.5f, 2, 0);
        var (parts, stayed, whole) = (0, true, true);
        for (int frame = 0; frame < 4000 && (frame == 0 || !plan.Built); frame++)
        {
            plan.Update(eye, drawn);
            whole &= plan.Whole;
            if (!plan.Builds.Any(build => build is { Cascade: 1, Cells: not null, Last: false })) continue;
            parts++;
            stayed &= plan.BuiltOrigin(1) == before;
        }
        parts.Should().BeGreaterThan(1, "the last cascade's slab was built over frames");
        stayed.Should().BeTrue("the passes read the cascade where it was until its slab holds its meshes");
        whole.Should().BeTrue("the cascade holds the meshes it held while its slab is built");
        plan.BuiltOrigin(1).Should().Be(plan.OriginAround(1, eye), "the slab's last part moves the cascade");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(8)]
    [InlineData(16)]
    public void A_Walk_At_The_Default_Budget_Moves_Each_Cascade_In_The_Frame_Its_Slab_Is_Built(int snap)
    {
        // Forty units along x, a tenth a frame, the slabs of the coarser cascades holding more
        // triangles than a frame's budget. A cascade moved before its slab is built holds cells
        // with nothing near in place of the sections there, and light passes through them.
        var plan = new SceneFieldPlan(4, 0.25f, 4, triangles: _ => SectionTriangles, snapCells: snap);
        var drawn = AllSections();
        for (int frame = 0; frame < 400 && !plan.Built; frame++) plan.Update(new Vector3(0, 2, 0), drawn);
        plan.Built.Should().BeTrue();

        var (moves, early, parts) = (0, 0, 0);
        for (int frame = 1; frame <= 400; frame++)
        {
            var before = Enumerable.Range(0, 4).Select(plan.BuiltOrigin).ToArray();
            plan.Update(new Vector3(0.1f * frame, 2, 0), drawn);
            parts += plan.Builds.Count(build => !build.Last);
            for (int c = 0; c < 4; c++)
            {
                if (plan.BuiltOrigin(c) == before[c]) continue;
                moves++;
                if (!plan.Builds.Any(build => build.Cascade == c && build.Last)) early++;
            }
        }
        parts.Should().BeGreaterThan(0, "some slabs hold more triangles than a frame's budget");
        moves.Should().BeGreaterThan(4, "the walk moves the cascades");
        early.Should().Be(0, $"of {moves} moves none comes before its slab is built");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(8, 24, true)]
    [InlineData(8, 32, false)]
    [InlineData(16, 16, true)]
    [InlineData(16, 32, false)]
    public void A_Cascade_Shifts_Where_Its_Steps_Along_The_Axes_Together_Are_Short_Of_Its_Width(int snap, int alongZ, bool shifts)
    {
        // The first cascade moved by 32 cells along x and by a step of its grid less, or as many,
        // along z. The slabs of 32 cells along two axes hold as many cells as the cascade does.
        var plan = new SceneFieldPlan(2, 0.25f, 2, triangles: _ => SectionTriangles, snapCells: snap);
        var drawn = AllSections();
        for (int frame = 0; frame < 400 && !plan.Built; frame++) plan.Update(new Vector3(0, 2, 0), drawn);
        plan.Built.Should().BeTrue();

        List<(int Axis, int Cells)> builds = [];
        for (int frame = 0; frame < 400 && (frame == 0 || !plan.Built); frame++)
        {
            plan.Update(new Vector3(32 * 0.25f, 2, alongZ * 0.25f), drawn);
            builds.AddRange(plan.Builds.Where(build => build.Cascade == 0 && build.Last).Select(build => (build.ShiftAxis, build.ShiftCells)));
        }
        (int, int)[] asked = shifts ? [(0, 32), (2, alongZ)] : [(-1, 0)];
        builds.Should().Equal(asked, "a slab an axis is built below the cascade's width, and the whole cascade from there on");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(8, 0.4f)]
    [InlineData(16, 0.28f)]
    public void A_Fast_Walk_Beside_Heavy_Meshes_Builds_No_Cascade_Whole(int snap, float speed)
    {
        // Light sections along the way and heavy ones only the coarsest cascade reaches, whose slab
        // takes so many frames that the finer cascades lie more than half their width behind the
        // eye when their turn comes. Each walk is the fastest at its step, by fiftieths of a unit a
        // frame, that leaves the finest no whole width behind, where it would hold no cell to keep.
        const int light = 256, heavy = 1024;
        var (near, far) = (Section, Section.ToArray());
        List<(SceneFieldPlan.Instance, bool)> drawn = [];
        void Add(ModelVertex[] section, float x, float z) =>
            drawn.Add((new SceneFieldPlan.Instance(section == near ? 1 : 2, section, Matrix4x4.CreateTranslation(x, 0, z), false), false));
        for (int x = -100; x < 140; x += 4)
        {
            for (int z = -8; z <= 8; z += 4) Add(near, x, z);
            for (int z = 40; z <= 60; z += 4)
            {
                Add(far, x, z);
                Add(far, x, -z - 4);
            }
        }
        var plan = new SceneFieldPlan(4, 0.25f, 4, triangleBudget: 4096, triangles: vertices => vertices == near ? light : heavy, snapCells: snap);
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(new Vector3(-20, 2, 0), drawn);
        plan.Built.Should().BeTrue();

        var (behind, whole) = (0f, 0);
        for (int frame = 1; frame <= 200; frame++)
        {
            var eye = new Vector3(-20 + speed * frame, 2, 0);
            plan.Update(eye, drawn);
            behind = MathF.Max(behind, (plan.OriginAround(0, eye) - plan.BuiltOrigin(0)!.Value).X / plan.CellOf(0));
            whole += plan.Builds.Count(build => build.Last && build.Cells is null);
        }
        behind.Should().BeGreaterThan(SceneFieldPlan.Resolution / 2, "the finest cascade falls behind by more than half its width");
        whole.Should().Be(0, "a cascade the eye has not left by its whole width shifts, and its slab costs less than all of it");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_Jump_And_A_Return_Leave_The_Builds_At_Their_Budget()
    {
        // A section a frame, and sixteen while a cascade lies its whole width from its place. The
        // second cascade is left that far behind for a frame and shifts once the eye is back near
        // it.
        var plan = new SceneFieldPlan(2, 0.25f, 2, triangleBudget: SectionTriangles, triangles: _ => SectionTriangles);
        var drawn = AllSections();
        void Settle(Vector3 eye)
        {
            for (int frame = 0; frame < 4000 && (frame == 0 || !plan.Built); frame++) plan.Update(eye, drawn);
            plan.Built.Should().BeTrue();
        }
        Settle(new Vector3(0, 2, 0));
        plan.Update(new Vector3(40, 2, 0), drawn);
        Settle(new Vector3(12, 2, 0));
        for (int frame = 0; frame <= SceneFieldPlan.CutLiftFrames; frame++) plan.Update(new Vector3(12, 2, 0), drawn);

        var (most, parts) = (0L, 0);
        for (int frame = 0; frame < 4000 && (frame == 0 || !plan.Built); frame++)
        {
            plan.Update(new Vector3(16, 2, 0), drawn);
            most = Math.Max(most, plan.Spent);
            parts += plan.Builds.Count;
        }
        parts.Should().BeGreaterThan(2, "the move's slabs hold more than a frame's budget");
        most.Should().BeLessThanOrEqualTo(SectionTriangles, "the lift a jump gives the budget ends once each cascade lies about the eye");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Cascade_The_Eye_Comes_Back_To_Before_Its_Build_Is_Built_Only_Where_A_Rebuild_Was_Asked(bool asked)
    {
        // A section a frame, and the eye moved a snap of the last cascade's grid for one frame. The
        // first cascade's slab holds more than a section, so the last still waits for its build
        // when the eye is back where it lies.
        var plan = new SceneFieldPlan(2, 0.25f, 2, triangleBudget: SectionTriangles, triangles: _ => SectionTriangles);
        var drawn = AllSections();
        var eye = new Vector3(0, 2, 0);
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(eye, drawn);
        plan.Built.Should().BeTrue();
        var before = plan.BuiltOrigin(1);

        if (asked) plan.Rebuild(1);
        plan.Update(new Vector3(4, 2, 0), drawn);
        plan.Builds.Should().OnlyContain(build => build.Cascade == 0, "the first cascade is built first");
        plan.OriginAround(1, new Vector3(4, 2, 0)).Should().NotBe(before!.Value, "the eye left the last cascade's place");

        var sections = 0;
        for (int frame = 0; frame < 4000 && (frame == 0 || !plan.Built); frame++)
        {
            plan.Update(eye, drawn);
            sections += plan.Builds.Where(build => build.Cascade == 1).Sum(build => build.Instances.Length);
        }
        plan.Built.Should().BeTrue();
        plan.BuiltOrigin(1).Should().Be(before, "the last cascade lies around the eye again");
        if (asked) sections.Should().BeGreaterThan(0, "the rebuild that was asked is built");
        else sections.Should().Be(0, "the last cascade holds all that a build there would give it");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(8)]
    [InlineData(16)]
    public void A_Shift_Begun_With_No_Budget_Left_Builds_Its_Slab_Alone_In_A_Later_Frame(int snap)
    {
        // Little more than one section a frame, so where the first cascade's slab ends, what is
        // left of the budget holds no section of the second's.
        var plan = new SceneFieldPlan(2, 0.25f, 2, triangleBudget: 1100, triangles: _ => SectionTriangles, snapCells: snap);
        var drawn = AllSections();
        var eye = new Vector3(0, 2, 0);
        for (int frame = 0; frame < 4000 && !plan.Built; frame++) plan.Update(eye, drawn);
        plan.Built.Should().BeTrue();

        // Past one step of both cascades' grids along x.
        eye = new Vector3(snap * 0.25f * 1.25f, 2, 0);
        var target = plan.OriginAround(1, eye);
        plan.BuiltOrigin(1).Should().NotBe(target);
        var (waited, slabs, whole) = (0, 0, 0);
        for (int frame = 0; frame < 4000 && (frame == 0 || !plan.Built); frame++)
        {
            plan.Update(eye, drawn);
            if (plan.BuiltOrigin(1) != target && plan.Waiting > 0 && !plan.Builds.Any(build => build.Cascade == 1)) waited++;
            slabs += plan.Builds.Count(build => build.ShiftAxis >= 0);
            whole += plan.Builds.Count(build => build.Cells is null && build.First);
        }
        plan.BuiltOrigin(1).Should().Be(target);
        waited.Should().BeGreaterThan(0, "the second cascade's shift was begun in a frame with no budget left for it");
        slabs.Should().Be(2, "each cascade shifts once");
        whole.Should().Be(0, "a cascade that shifted holds the field at its new corner and is not built again");
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(SceneFieldConfig.DefaultTriangleBudget)]
    [InlineData(4)]
    public void A_Shifted_Cascade_Holds_The_Field_A_Build_Of_The_Whole_Cascade_At_Its_New_Corner_Holds(int triangleBudget)
    {
        // At the default budget each slab is built in the frame its shift is, and at 4 triangles, a
        // block a frame, over frames, the cascade read where it was until its slab is built. The
        // frames unpaced, so none waits and the budget is never raised past the one set.
        var config = Config.Default.WithWindow("scene field shift", 96, 64) with { Headless = true, Offscreen = true, Samples = 1, HeadlessFps = 0 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(2, 0.25f, 2, triangleBudget);
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var fields = renderer.RenderWorld.TryGet<SceneFieldRenderer>;
        void Draw(Vector3 eye)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(new Camera3D(eye, eye + new Vector3(0, -0.2f, -1), Vector3.UnitY, 60));
            DrawModelEx(block, new Vector3(0, -0.25f, 0), Vector3.UnitY, 0, new Vector3(40, 0.5f, 40), Color.Gray);
            for (int i = 0; i < 12; i++)
                DrawModelEx(block, new Vector3(i * 2.3f - 12, 1, (i % 3) * 3 - 3), Vector3.UnitY, i * 17, new Vector3(1, 2 + i % 3, 0.6f), Color.Gray);
            EndMode3D();
            EndDrawing();
        }
        float[] Settled(Vector3 eye)
        {
            for (int frame = 0; frame < 120; frame++)
            {
                Draw(eye);
                if (fields()?.Plan is { Built: true, FramesBuilt: > 4 }) break;
            }
            fields()!.Plan!.Built.Should().BeTrue("the field is built around the eye");
            return SceneFieldStages.Of((GraphicsDevice)renderer.Context.Graphics!).ReadSceneField(fields()!.Field!);
        }

        var held = Settled(new Vector3(0, 1.6f, 4));
        var plan = fields()!.Plan!;
        Vector3?[] corners = [plan.BuiltOrigin(0), plan.BuiltOrigin(1)];
        // A snap and a quarter of the first cascade's grid along x, over half of the second's, so
        // both cascades shift by a snap, the field and which cascades had moved kept for each frame
        // until both have.
        var there = new Vector3(plan.SnapCells * 0.25f * 1.25f, 1.6f, 4);
        var (shifts, parts, frames) = (0, 0, new List<(bool[] Moved, float[] Field)>());
        for (int frame = 0; frame < 120 && (frame == 0 || !plan.Built); frame++)
        {
            Draw(there);
            shifts += plan.Builds.Count(build => build.ShiftAxis == 0);
            parts += plan.Builds.Count(build => !build.Last);
            frames.Add(([.. corners.Select((corner, c) => plan.BuiltOrigin(c) != corner)], SceneFieldStages.Of((GraphicsDevice)renderer.Context.Graphics!).ReadSceneField(fields()!.Field!)));
        }
        shifts.Should().Be(2, "the move shifts the cascades");
        if (triangleBudget < SceneFieldConfig.DefaultTriangleBudget) parts.Should().BeGreaterThan(1, "the slabs are built over frames");
        var shifted = Settled(there);
        fields()!.Plan!.Rebuild(2);
        var whole = Settled(there);

        var worst = 0f;
        for (int i = 0; i < whole.Length; i++)
            worst = MathF.Max(worst, MathF.Abs(MathF.Min(shifted[i], 1) - MathF.Min(whole[i], 1)));
        worst.Should().BeLessThan(0.01f, "the shifted cascades hold what a build of the whole of them at the new corner holds, within the band");
        var between = 0f;
        foreach (var (moved, field) in frames)
            for (int i = 0; i < whole.Length; i++)
                between = MathF.Max(between, MathF.Abs(MathF.Min(field[i], 1) - MathF.Min((moved[i / (whole.Length / 2)] ? whole : held)[i], 1)));
        between.Should().BeLessThan(0.01f, $"in each of the {frames.Count} frames of the shifts a cascade holds what it held or what it holds at its new corner");
        UnloadModel(block);
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(1)]
    [InlineData(-1)]
    public void A_Sheets_Foot_In_A_Cascades_Outermost_Cells_Keeps_The_Sheet_Once_The_Cascade_Moves_Past_It(int up)
    {
        // The ground keeps the row of cells along the foot of a sheet that stands on it, and each
        // of those cells takes the sheet's plane from the cell past it on the sheet's side. With
        // that row the cascade's outermost, over a floor or under a ceiling, it has no such cell
        // until the eye moves on that way and the cascade with it.
        var config = Config.Default.WithWindow("scene field edge foot", 96, 64) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(1, 0.25f);
        const int size = SceneFieldPlan.Resolution;
        const float cell = 0.25f;
        var foot = up * (size / 2 - 1) * cell;
        var sheet = LoadModelFromMesh(GenMeshPlane(2, 2, 1, 1));
        sheet.Materials[0].DoubleSided = true;
        var ground = LoadModelFromMesh(GenMeshCube(4, 1, 4));
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        // The row the foot lies in, and whether the cells on both sides of the sheet keep its
        // plane, with the eye at a height.
        (int Row, bool Kept) Settled(float height)
        {
            for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 6; frame++)
            {
                BeginDrawing();
                BeginMode3D(new Camera3D(new Vector3(0, height, 6), new Vector3(0, height, 0), Vector3.UnitY, 45));
                DrawModel(ground, new Vector3(0, foot - up * 0.5f, 0), 1, Color.Gray);
                DrawModelEx(sheet, new Vector3(0, foot + up, 0), Vector3.UnitZ, 90, Vector3.One, Color.Gray);
                EndMode3D();
                EndDrawing();
            }
            var fields = renderer.RenderWorld.TryGet<SceneFieldRenderer>()!;
            fields.Plan!.Built.Should().BeTrue("the field is built around the eye");
            var sheets = SceneFieldStages.Of((GraphicsDevice)renderer.Context.Graphics!).ReadSceneFieldSheets(fields.Field!);
            var at = (new Vector3(0, foot + up * 0.5f * cell, 0) - fields.Plan!.BuiltOrigin(0)!.Value) / cell;
            bool Kept(int x)
            {
                var index = (((int)at.Z * size + (int)at.Y) * size + x) * 3;
                return new Vector3(sheets[index], sheets[index + 1], sheets[index + 2]).Length() > 0.5f;
            }
            return ((int)at.Y, Kept((int)at.X - 1) && Kept((int)at.X));
        }

        Settled(0).Row.Should().Be(up > 0 ? size - 1 : 0, "the sheet's foot lies in the cascade's outermost cells");
        var snap = renderer.RenderWorld.TryGet<SceneFieldRenderer>()!.Plan!.SnapCells;
        var (row, kept) = Settled(up * snap * cell);
        row.Should().Be(up > 0 ? size - 1 - snap : snap, "the cascade moved past it");
        kept.Should().BeTrue("the cells along the foot keep the sheet's plane once the cells past them are the cascade's");
        UnloadModel(sheet);
        UnloadModel(ground);
    }
}

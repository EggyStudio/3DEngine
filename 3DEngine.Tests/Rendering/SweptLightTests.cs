using System.Numerics;
using System.Runtime.InteropServices;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The volume of light swept through the field's cells as frames work it, its passes and buffers
/// in place of the split cascades', and the light the lamps bring straight to its cells.
/// </summary>
/// <remarks>
/// The volume has two cascades in these rows and the windows are small, since a device that draws
/// on its CPU works every cell of a turn there.
/// </remarks>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed partial class SweptLightTests(ITestOutputHelper output) : IDisposable
{
    private const int Cascades = 2, Size = SceneFieldPlan.Resolution;
    private const float Cell = 0.25f;

    private readonly int _validationErrorsBefore = GraphicsDevice.ValidationErrors.Count;

    public void Dispose()
    {
        GraphicsDevice.ValidationErrors.Skip(_validationErrorsBefore).Should().BeEmpty("the validation layer, where it runs, reports nothing wrong with the sweep's passes");
        CloseWindow();
        UseApp(null);
    }

    // A window with the light swept through a field of two cascades or gathered by the split.
    private static Model Open(bool swept)
    {
        UseApp(new App(Config.Default.WithWindow("swept light", 96, 64) with { Headless = true, Offscreen = true, Samples = 1 }).AddPlugin(new DefaultPlugins()));
        SetSceneField(Cascades, Cell, 4);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        SetSweptLight(swept);
        return LoadModelFromMesh(GenMeshCube(1, 1, 1));
    }

    private static GlobalIlluminationRenderer Renderer => GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<GlobalIlluminationRenderer>()!;

    private static void Frame(Vector3 eye, Action draw) => Frame(new Camera3D(eye, eye - Vector3.UnitZ, Vector3.UnitY, 60), draw);

    private static void Frame(Camera3D camera, Action draw)
    {
        BeginDrawing();
        ClearBackground(Color.Black);
        BeginMode3D(camera);
        draw();
        EndMode3D();
        EndDrawing();
    }

    private static void Block(Model block, Vector3 low, Vector3 high) =>
        DrawModelEx(block, (low + high) / 2, Vector3.UnitY, 0, high - low, new Color(200, 200, 200));

    // The names of global illumination's passes the frames given were timed by.
    private static HashSet<string> Passes(Model block, int frames)
    {
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var named = new HashSet<string>();
        for (int frame = 0; frame < frames; frame++)
        {
            Frame(new Vector3(1, 1.5f, 3), () => Block(block, new(-4, -1, -4), new(4, 0, 4)));
            foreach (var (node, _) in renderer.Timings.NodeGpu)
                if (node.StartsWith("gi_s", StringComparison.Ordinal)) named.Add(node);
        }
        return named;
    }

    private static readonly string[] SweepPasses = ["gi_sweep_walls", "gi_sweep_lamps", "gi_sweep_send", "gi_sweep_waves", "gi_sweep_sums",
        "gi_sweep_read"];

    // The frames after a change of method whose times are of frames recorded before it.
    private const int InFlight = 6;

    [NeedsVulkanFact]
    public void With_The_Light_Swept_None_Of_The_Splits_Passes_Run_And_None_Of_Its_Buffers_Are_Made()
    {
        var block = Open(swept: true);
        SetSceneFieldAhead(0.75f);
        GetApp().World.Resource<GlobalIlluminationSettings>().PassesTimed = true;
        Passes(block, 40).Should().BeEquivalentTo(SweepPasses, "the sweep's passes run and none of the split's");
        Renderer.Sweep.Should().NotBeNull("the volume is held");
        Renderer.Split.Should().BeNull("the split's store is not made");
        (Renderer.Surface!.Width, Renderer.Surface.Height, Renderer.Surface.Corners is null).Should().Be((48, 32, true),
            "nor what its gather keeps, the window reading the volume at each texel of its depth");
        Renderer.Rays.Should().BeNull("nor the scene its rays are traced through");
        var plan = GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<SceneFieldRenderer>()!.Plan!;
        plan.SnapCells.Should().Be(SweepTurns.SnapCells, "the field moves by the sweep's step");
        plan.BuiltOrigin(0).Should().Be(plan.OriginAround(0, new Vector3(1, 1.5f, 3)), "and lies about the eye whatever share ahead is asked for");
    }

    [NeedsSplitTraceFact]
    public void With_The_Split_None_Of_The_Sweeps_Passes_Run_And_None_Of_Its_Buffers_Are_Made()
    {
        var block = Open(swept: false);
        var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
        settings.PassesTimed = true;
        SceneFieldPlan Plan() => GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<SceneFieldRenderer>()!.Plan!;
        void BySplit(string when)
        {
            Passes(block, 40).Should().Contain("gi_split_trace", "the split gives the light {0}", when).And.NotContain(node => node.StartsWith("gi_sweep", StringComparison.Ordinal));
            Renderer.Split.Should().NotBeNull("the split's store is held {0}", when);
            Renderer.Sweep.Should().BeNull("no volume is held {0}", when);
            Plan().SnapCells.Should().Be(SceneFieldPlan.LeastSnap, "the field moves by its own step {0}", when);
            Plan().Turn.Should().BeNull("and as the eye does {0}", when);
        }
        BySplit("where the light is not swept");

        // One method's buffers go as the other's are made.
        SetSweptLight(true);
        Passes(block, InFlight);
        Passes(block, 40).Should().BeEquivalentTo(SweepPasses);
        (Renderer.Sweep is null, Renderer.Split is null).Should().Be((false, true), "the sweep's volume is held in the store's place");
        SetSweptLight(false);
        Passes(block, InFlight);
        BySplit("once the light is swept no more");
    }

    // The lamps' sums of every cell once the frames that follow have finished with them.
    private static uint[] LampSums(Action frame)
    {
        var device = (GraphicsDevice)GetApp().World.Resource<Engine.Renderer>().Context.Graphics!;
        var volume = Renderer.Sweep!;
        var sums = new uint[volume.Shape.Total + volume.Shape.Cells];
        var asked = device.ReadBack(volume.LampSums, 0, sums.Length * 4);
        for (int wait = 0; wait < 8 && !device.IsReadbackReady(asked); wait++) frame();
        device.ReadReadback(asked, MemoryMarshal.AsBytes(sums.AsSpan()));
        device.ReleaseReadback(asked);
        return sums;
    }

    [NeedsVulkanFact]
    public void The_Lamps_Light_Worked_Again_Where_It_Changed_Equals_The_Light_Worked_At_Every_Cell()
    {
        var block = Open(swept: true);
        var glows = Enumerable.Range(0, 3).Select(i =>
        {
            var glow = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            glow.Materials[0] = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 3 + i };
            return glow;
        }).ToArray();
        Vector3[] at = [new(-2, 1, -1), new(1.5f, 1.5f, -2), new(0.5f, 0.7f, 1.5f)];
        var shown = new[] { true, true, true };
        var (eye, pillar) = (new Vector3(0.3f, 1.2f, 0.4f), 0f);
        void Draw() => Frame(eye, () =>
        {
            Block(block, new(-6, -1, -6), new(6, 0, 6));
            Block(block, new(-6, 0, -4), new(6, 3, -3.5f));
            Block(block, new(-0.75f + pillar, 0, -1), new(-0.25f + pillar, 2, -0.5f));
            for (int i = 0; i < glows.Length; i++)
                if (shown[i]) DrawModelEx(glows[i], at[i], Vector3.UnitY, 0, new Vector3(0.3f), Color.White);
        });
        void Frames(int count)
        {
            for (int i = 0; i < count; i++) Draw();
        }
        for (int frame = 0; frame < 200 && Renderer.Sweep is null; frame++) Draw();
        // At rest first for two rounds of the cascades' turns over each of the four sets of the
        // ways, in which the field settles too, a mesh that lay still being stamped anew, so what a
        // case works is the case's own change.
        Frames(32);

        // Each case drawn until every cascade had two turns past it, by the lamps' lists alone, and
        // again with the lists let go, which works every cell.
        const int Turns = 2 * SweepTurns.Round;
        var before = LampSums(Draw);
        before.Should().Contain(light => light != 0, "the lamps light the cells");
        void Case(string name, int frames, Action<int> change)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                change(frame);
                Draw();
            }
            Frames(Turns);
            var plan = GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<SceneFieldRenderer>()!.Plan!;
            for (int frame = 0; frame < 60 && !plan.Whole; frame++) Draw();
            Frames(Turns);
            var listed = LampSums(Draw);
            Renderer.ForgetLamps();
            Frames(Turns);
            var whole = LampSums(Draw);
            // A driver is free to round a product and the sum it goes into once or twice, and may
            // change which while it runs, so two passes over the same lamps and the same field lie
            // a step of the packed light apart in a few cells. A cell the lists left out lies
            // further.
            var near = Enumerable.Range(0, whole.Length).Where(i => listed[i] != whole[i]).ToList();
            var far = near.Where(i => !WithinAStep(listed[i], whole[i])).ToList();
            far.Count.Should().Be(0, "{0} is worked at each cell whose light it changes, the first that differ {1}", name,
                string.Join(", ", far.Take(8).Select(i => $"{i} with {listed[i]} for {whole[i]}")));
            near.Count.Should().BeLessThan(whole.Length / 10_000, "{0} leaves no more than a few cells a step apart", name);
            Enumerable.Range(0, whole.Length).Any(i => whole[i] != before[i] && !WithinAStep(whole[i], before[i])).Should().BeTrue("{0} changes the lamps' light", name);
            before = whole;
        }
        Case("a lamp moved", 1, _ => at[0] += new Vector3(0.4f, 0.2f, 0));
        Case("a lamp switched off", 1, _ => shown[1] = false);
        Case("a lamp recolored", 1, _ => glows[0].Materials[0].Emissive = new Color(255, 80, 40));
        shown[1] = true;
        Case("every lamp moving", 6, _ =>
        {
            for (int i = 0; i < at.Length; i++) at[i] += new Vector3(0.03f, 0.02f * i, -0.04f);
        });
        Case("a pillar moved in the lamps' reach", 1, _ => pillar = 1.2f);
        Case("an eye past a step of the finest cascade", 12, _ => eye += new Vector3(0.25f, 0, 0));
        foreach (var glow in glows) UnloadModel(glow);
        UnloadModel(block);
    }

    [NeedsVulkanFact]
    public void A_Lamp_Behind_A_Thin_Wall_Squarely_Across_Its_Way_Lights_No_Cell_Past_The_Wall()
    {
        // A lamp two units wide three units before a wall 0.4 thick, read at the cells three to
        // five units behind it, from which the straight way to the lamp meets the wall squarely,
        // with the wall and without. There the cone toward the lamp is wider at the wall than the
        // wall is thick, so a march that left the wall along its way, through the 0.4, would let a
        // part of the light by, where one that leaves it across its way is units from its edges.
        // The wall's middle lies on the middles of a row of cells. Midway between two rows the
        // field would hold one depth across the wall, the march would read no slope there and take
        // its narrowest cone, and either way out would leave the cells dark.
        var block = Open(swept: true);
        var glow = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        glow.Materials[0] = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 8 };
        SetSceneFieldCenter(Vector3.Zero);
        var wall = true;
        void Draw() => Frame(new Vector3(0, 0, 7), () =>
        {
            DrawModelEx(glow, new Vector3(-4.2f, 0, 0), Vector3.UnitY, 0, new Vector3(2), Color.White);
            if (wall) Block(block, new(Cell / 2 - 0.2f, -7, -7), new(Cell / 2 + 0.2f, 7, 7));
            else Block(block, new(-0.2f, -7.5f, -7), new(0.2f, -7, 7));
        });
        // The most light any of those cells has, those within a unit of the straight way.
        double Behind()
        {
            for (int frame = 0; frame < 200 && Renderer.Sweep is null; frame++) Draw();
            for (int frame = 0; frame < 24; frame++) Draw();
            var sums = LampSums(Draw);
            double most = 0;
            for (int z = -4; z < 4; z++)
                for (int y = -4; y < 4; y++)
                    for (int x = 12; x < 20; x++)
                        for (int f = 0; f < 6; f++) most = Math.Max(most, Light(sums[6 * KeptAt(x, y, z) + f]));
            return most;
        }
        var hidden = Behind();
        wall = false;
        var open = Behind();
        open.Should().BeGreaterThan(0, "the lamp lights the cells with no wall before them");
        output.WriteLine($"past the wall the cells have {hidden:0.00000} of {open:0.00000}");
        (hidden / open).Should().BeLessThan(0.01, $"the wall hides the lamp, {hidden:0.00000} of {open:0.00000}");
        UnloadModel(glow);
        UnloadModel(block);
    }

    // Where a cell of the finest cascade counted from the world's origin is kept, wrapped at the
    // cascade's side.
    private static int KeptAt(int x, int y, int z) => ((z & Size - 1) * Size + (y & Size - 1)) * Size + (x & Size - 1);

    // Whether two packed lights lie no more than a step apart in each of their colors, a step of
    // the one with the greater exponent.
    private static bool WithinAStep(uint one, uint other)
    {
        var greater = Math.Max(one >> 27, other >> 27);
        double Steps(uint packed, int color) => Math.ScaleB(packed >> 9 * color & 511, (int)(packed >> 27) - (int)greater);
        return Enumerable.Range(0, 3).All(color => Math.Abs(Steps(one, color) - Steps(other, color)) <= 1);
    }

    // The most of a light's three colors, each nine bits over a shared exponent as the module packs
    // light.
    private static double Light(uint packed) =>
        Math.Max(packed & 511, Math.Max(packed >> 9 & 511, packed >> 18 & 511)) * Math.ScaleB(1, (int)(packed >> 27) + 103 - 127);
}

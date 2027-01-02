using System.Numerics;
using System.Runtime.InteropServices;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The window's bounced light taken from the still world kept as voxels, its passes and buffers
/// in place of the split cascades', and the light its points then take.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed partial class VoxelLightTests(ITestOutputHelper output) : IDisposable
{
    private readonly int _validationErrorsBefore = GraphicsDevice.ValidationErrors.Count;

    public void Dispose()
    {
        GraphicsDevice.ValidationErrors.Skip(_validationErrorsBefore).Should().BeEmpty("the validation layer, where it runs, reports nothing wrong with the voxels' passes");
        CloseWindow();
        UseApp(null);
        if (OperatingSystem.IsLinux() && !RuntimeInformation.RuntimeIdentifier.Contains("musl", StringComparison.Ordinal)) GiveBack(0);
    }

    // Hands back to the system the memory that was freed and that glibc keeps. The tests' process
    // is held to a limit by what it holds, and a device on the processor makes its pipelines in
    // that memory, so each app leaves far more there than the next one takes.
    [LibraryImport("libc.so.6", EntryPoint = "malloc_trim")]
    private static partial int GiveBack(nuint kept);

    // A window under an even sky, its light taken from the voxels or gathered by the split.
    private static Model Open(bool voxels, float sky, int? cells = null)
    {
        UseApp(new App(Config.Default.WithWindow("voxel light", 96, 64) with { Headless = true, Offscreen = true, Samples = 1 }).AddPlugin(new DefaultPlugins()));
        SetSceneField(2, 0.25f, 4);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.White, sky);
        SetVoxelLight(voxels);
        GetApp().World.Resource<GlobalIlluminationSettings>().VoxelLightCells = cells;
        return LoadModelFromMesh(GenMeshCube(1, 1, 1));
    }

    private static GlobalIlluminationRenderer Renderer => GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<GlobalIlluminationRenderer>()!;

    private static GraphicsDevice Graphics => (GraphicsDevice)GetApp().World.Resource<Engine.Renderer>().Context.Graphics!;

    private static GlobalIlluminationStages Stages => GlobalIlluminationStages.Of(Graphics);

    private static void Frame(Vector3 eye, Vector3 at, Action draw)
    {
        BeginDrawing();
        ClearBackground(Color.Black);
        BeginMode3D(new Camera3D(eye, at, Vector3.UnitY, 60));
        draw();
        EndMode3D();
        EndDrawing();
    }

    private static void Block(Model block, Vector3 low, Vector3 high) =>
        DrawModelEx(block, (low + high) / 2, Vector3.UnitY, 0, high - low, new Color(200, 200, 200));

    // Draws until the store's levels are filled, and says in how many frames.
    private static int UntilShown(Action draw)
    {
        for (int frame = 1; frame <= 600; frame++)
        {
            draw();
            if (Renderer.VoxelBoxes is { Shown: true }) return frame;
        }
        throw new InvalidOperationException("The voxel store was not filled in 600 frames.");
    }

    // The red light the window's points take, a row of them from the left after another from the
    // window's foot up, -1 where a point holds no surface and -2 where it finds no cell of light.
    private static float[][] Rows()
    {
        var device = (GraphicsDevice)GetApp().World.Resource<Engine.Renderer>().Context.Graphics!;
        var surface = Renderer.Surface!;
        var light = GlobalIlluminationStages.Of(device).ReadSurfaceGather(surface);
        var (width, height) = ((int)surface.Width, (int)surface.Height);
        return [.. Enumerable.Range(0, height).Select(up => Enumerable.Range(0, width).Select(x => light[((height - 1 - up) * width + x) * 4]).ToArray())];
    }

    private static float[] Row(int up) => Rows()[up];

    // The brightest of the picture's pixels, by its red. A screen is kept from the first time it
    // is asked for, so a frame is drawn between that and the reading.
    private static int Brightest(Action draw)
    {
        UnloadImage(LoadImageFromScreen());
        draw();
        var image = LoadImageFromScreen();
        var most = Enumerable.Range(0, image.Width * image.Height).Max(i => GetImageColor(image, i % image.Width, i / image.Width).R);
        UnloadImage(image);
        return most;
    }

    // The names of global illumination's passes the frames given were timed by.
    private static HashSet<string> Passes(int frames, Action draw)
    {
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var named = new HashSet<string>();
        for (int frame = 0; frame < frames; frame++)
        {
            draw();
            foreach (var (node, _) in renderer.Timings.NodeGpu)
                if (node.StartsWith("gi_s", StringComparison.Ordinal) || node.StartsWith("gi_v", StringComparison.Ordinal)) named.Add(node);
        }
        return named;
    }

    // The frames after a change of method whose times are of frames recorded before it.
    private const int InFlight = 6;

    [NeedsSplitTraceFact]
    public void One_Method_Lights_The_Window_And_The_Others_Passes_And_Buffers_Are_Not_There()
    {
        var block = Open(voxels: false, sky: 1);
        GetApp().World.Resource<GlobalIlluminationSettings>().PassesTimed = true;
        void Draw() => Frame(new(1, 1.5f, 3), new(1, 1, 2), () => Block(block, new(-4, -1, -4), new(4, 0, 4)));
        void BySplit(string when)
        {
            Passes(40, Draw).Should().Contain("gi_split_trace", "the split gives the light {0}", when)
                .And.NotContain(node => node.StartsWith("gi_voxel", StringComparison.Ordinal));
            Renderer.Split.Should().NotBeNull("the split's store is held {0}", when);
            (Renderer.Voxels is null, Renderer.VoxelLight is null, Renderer.VoxelBoxes is null).Should().Be((true, true, true), "no voxel is held {0}", when);
        }
        BySplit("where the light is not taken from the voxels");
        SetVoxelLight(true);
        UntilShown(Draw);
        Passes(InFlight, Draw);
        Passes(40, Draw).Should().Contain("gi_voxel_light_pixels", "the voxels give the light")
            .And.NotContain(node => node.StartsWith("gi_split", StringComparison.Ordinal));
        Renderer.Split.Should().BeNull("the split's store goes as the voxels light the window");
        Renderer.Rays.Should().BeNull("and with no glow light no ray is traced through the meshes");
        SetVoxelLight(false);
        Passes(InFlight, Draw);
        BySplit("once the voxels light it no more");
    }

    [NeedsVulkanFact]
    public void A_Floor_Under_An_Even_Sky_Takes_The_Whole_Sky()
    {
        var block = Open(voxels: true, sky: 1);
        void Draw() => Frame(new(0, 2, 6), new(0, 0, 0), () => Block(block, new(-20, -1, -20), new(20, 0, 20)));
        output.WriteLine($"filled in {UntilShown(Draw)} frames");
        for (int frame = 0; frame < 100; frame++) Draw();
        var floor = Row(4);
        output.WriteLine($"floor {floor.Min():F4} to {floor.Max():F4}");
        floor.Should().AllSatisfy(light => light.Should().BeApproximately(1, 0.03f, "nothing stands between the floor and the sky"));
        Brightest(Draw).Should().BeGreaterThan(100, "the picture shows the floor in that light");
        Renderer.SplitReach(GetApp().World.Resource<Engine.Renderer>().RenderWorld, GetApp().World.Resource<Engine.Renderer>().Context.Graphics!)
            .Should().BeGreaterThan(500, "and the picture takes it as far as the coarsest level is sure to reach");
    }

    [NeedsVulkanTheory]
    [InlineData(null)]
    [InlineData(64)]
    public void A_Room_With_Thin_Walls_Stays_Dark_Under_A_Bright_Sky(int? cells)
    {
        // With 64 cells of light most of the room's points find none.
        var block = Open(voxels: true, sky: 10, cells);
        var points = LightOfAClosedRoom(block);
        var brightest = Brightest(() => ClosedRoom(block));
        output.WriteLine($"light {points.Min():F4} to {points.Max():F4}, {points.Count(light => light < 0)} points without, brightest pixel {brightest}");
        points.Should().AllSatisfy(light => light.Should().BeLessThan(0.05f, "no light of a sky of 10 comes through the walls"));
        if (cells is not null)
            points.Count(light => light < 0).Should().BeGreaterThan(points.Length / 4, "the store has too few cells of light for the points");
        brightest.Should().BeLessThan(8, "a pixel whose point finds no cell takes the light of those near it or none, and never the sky's");
    }

    [NeedsVulkanFact]
    public void Nearly_Every_Point_Of_A_Closed_Room_Finds_A_Cell_Of_The_Light()
    {
        var points = LightOfAClosedRoom(Open(voxels: true, sky: 10));
        points.Count(light => light < 0).Should().BeLessThan(points.Length / 100, "the store has room for a cell at every point");
    }

    // The light of the points an eye in the closed room sees, once it rests.
    private float[] LightOfAClosedRoom(Model block)
    {
        output.WriteLine($"filled in {UntilShown(() => ClosedRoom(block))} frames");
        for (int frame = 0; frame < 100; frame++) ClosedRoom(block);
        return [.. Rows().SelectMany(row => row)];
    }

    // A room seen from within, its walls, floor and roof 0.05 thick, less than a cell of the
    // finest level, and closed all about.
    private static void ClosedRoom(Model block) => Frame(new(1.5f, 1.4f, 1.5f), new(-1, 0.6f, -1), () =>
    {
        const float Thick = 0.05f;
        Block(block, new(-2, -Thick, -2), new(2, 0, 2));
        Block(block, new(-2, 2.5f, -2), new(2, 2.5f + Thick, 2));
        Block(block, new(-2 - Thick, -Thick, -2), new(-2, 2.5f + Thick, 2));
        Block(block, new(2, -Thick, -2), new(2 + Thick, 2.5f + Thick, 2));
        Block(block, new(-2 - Thick, -Thick, -2 - Thick), new(2 + Thick, 2.5f + Thick, -2));
        Block(block, new(-2 - Thick, -Thick, 2), new(2 + Thick, 2.5f + Thick, 2 + Thick));
    });

    [NeedsVulkanFact]
    public void A_Roof_That_Comes_Darkens_The_Floor_Under_It_And_One_That_Goes_Gives_The_Light_Back()
    {
        var (block, roof) = (Open(voxels: true, sky: 1), false);
        void Draw() => Frame(new(0, 1.5f, 2), new(0, 0, 0), () =>
        {
            Block(block, new(-20, -1, -20), new(20, 0, 20));
            if (roof) Block(block, new(-12, 2.5f, -12), new(12, 3, 12));
        });
        float Middle()
        {
            for (int frame = 0; frame < 150; frame++) Draw();
            return Row(6).Average();
        }
        UntilShown(Draw);
        var open = Middle();
        roof = true;
        var under = Middle();
        roof = false;
        var again = Middle();
        output.WriteLine($"open {open:F3} under the roof {under:F3} open again {again:F3}");
        open.Should().BeApproximately(1, 0.03f);
        under.Should().BeLessThan(0.35f, "the roof hides the sky but for its low rim");
        again.Should().BeApproximately(open, 0.03f, "the roof's faces are let go of");
        Renderer.VoxelBoxes!.Shown.Should().BeTrue("and the store is never emptied for it");
    }

    [NeedsVulkanFact]
    public void An_Eye_That_Jumps_Sees_The_Light_It_Would_Have_Seen_From_The_Start()
    {
        var block = Open(voxels: true, sky: 1);
        Vector3 here = new(0, 2, 6), there = new(90, 2, 6);
        void Draw(Vector3 eye) => Frame(eye, eye - new Vector3(0, 2, 6), () =>
        {
            Block(block, new(-150, -1, -20), new(150, 0, 20));
            for (int i = -1; i <= 1; i++) Block(block, new(90 * i - 2, 0, -1), new(90 * i + 2, 2, 0));
        });
        UntilShown(() => Draw(here));
        for (int frame = 0; frame < 100; frame++) Draw(here);
        var before = Row(6);
        Draw(there);
        output.WriteLine($"filled again in {UntilShown(() => Draw(there))} frames");
        Renderer.VoxelBoxes!.Uncovered.Should().Be(0, "every region about the eye is filled again");
        for (int frame = 0; frame < 100; frame++) Draw(there);
        var after = Row(6);
        output.WriteLine($"before {string.Join(' ', before.Select(light => light.ToString("F3")))}");
        output.WriteLine($"after {string.Join(' ', after.Select(light => light.ToString("F3")))}");
        after.Average().Should().BeApproximately(before.Average(), 0.03f, "the same block stands before the eye");
        after.Zip(before).Should().AllSatisfy(pair => pair.First.Should().BeApproximately(pair.Second, 0.1f));
    }

    [NeedsVulkanFact]
    public void A_Cube_That_Moves_Shades_The_Floor_As_One_That_Stood_There_From_The_Start()
    {
        var block = Open(voxels: true, sky: 1);
        void Draw(float x, float turn = 0) => Frame(new(0, 2.5f, 6), new(0, 0, 0), () =>
        {
            Block(block, new(-20, -1, -20), new(20, 0, 20));
            DrawModelEx(block, new(x, 1.1f, 0), Vector3.UnitY, turn, new(2, 2, 2), new Color(200, 200, 200));
        });
        void Rest(float x, int frames, float turn = 0)
        {
            for (int frame = 0; frame < frames; frame++) Draw(x, turn);
        }
        UntilShown(() => Draw(1.5f));
        Rest(1.5f, 150);
        Renderer.VoxelMovers.Should().BeNull("nothing moved yet");
        var stood = Rows();
        // The pipelines that read a copy are made beside the frames in which nothing moves, and on
        // a device that is the processor itself from the first frame the cube moves in.
        bool early = Stages.MakesCopies;
        early.Should().Be(Graphics.AdapterInfo.DeviceType != GraphicsDeviceType.Cpu);
        int frames = 0;
        for (; early && !Stages.ReadsCopies && frames < 20_000; frames++) Draw(1.5f);
        output.WriteLine($"made {frames} frames later");
        float turned = 1;
        Draw(1.5f, turned);
        if (early) Renderer.VoxelMovers.Should().NotBeNull("the first frame it moves in reads its copy");
        for (; Renderer.VoxelMovers is null && frames < 20_000; frames++) Draw(1.5f, turned = frames % 2);
        Renderer.VoxelMovers.Should().NotBeNull("the pipelines stand in the end");
        // The store lets go of the cube and its copy stands for it, whose cells of the light are
        // others. All but a few are made and lit in the frame that reads them first.
        var held = Rows();
        for (int frame = 0, past = 0; past < 4 && frame < 200; frame++, past += Renderer.VoxelMovers.Copies.Standing)
        {
            Draw(1.5f, turned);
            var light = Rows();
            var lit = held.SelectMany(row => row).Zip(light.SelectMany(row => row)).Where(pair => pair.First > 0.05f).ToArray();
            int dark = lit.Count(pair => pair.Second < 0.5f * pair.First);
            output.WriteLine($"{dark} of {lit.Length} points dark in frame {frame}, {Renderer.VoxelMovers.Copies.Standing} standing");
            dark.Should().BeLessThan(lit.Length / 30, "no frame shows the cube without its light");
            held = light;
        }
        Renderer.VoxelMovers.Copies.Standing.Should().Be(1, "the copy stands");
        SetGlobalIllumination(GlobalIllumination.Off);
        Rest(-1.5f, 40);
        Renderer.Voxels.Should().BeNull("the store goes with the light, so it is filled anew where the cube stands");
        SetGlobalIllumination(GlobalIllumination.High);
        UntilShown(() => Draw(-1.5f));
        Rest(-1.5f, 150);
        var left = Rows();
        for (int frame = 1; frame <= 60; frame++) Draw(-1.5f + 0.05f * frame, 6 * frame);
        var passing = Rows();
        Rest(1.5f, 100);
        var moved = Rows();
        (Renderer.VoxelMovers!.Copies.Standing, Renderer.VoxelMovers.Read).Should().Be((1, true), "the cube stands as a copy");
        var (own, same, on) = (Apart(left, stood), Apart(moved, stood), Apart(passing, stood));
        output.WriteLine($"where it came from {own:F4}, as it came {on:F4}, at rest there {same:F4} from the cube that stood there");
        own.Should().BeGreaterThan(0.05f, "the shade goes with the cube");
        same.Should().BeLessThan(0.01f, "the light about it is that of a cube that stood there");
        on.Should().BeLessThan(own / 2, "and follows it as it goes");
        // Its copy goes once the store is filled with it, and the light stays.
        Rest(1.5f, 1100);
        Renderer.VoxelMovers.Copies.Standing.Should().Be(0, "it is one of the still meshes again");
        Apart(Rows(), stood).Should().BeLessThan(0.01f);
    }

    [NeedsVulkanFact]
    public void A_Cube_That_Moves_Before_Its_Copy_Can_Be_Read_Stays_In_The_Store()
    {
        var block = Open(voxels: true, sky: 1);
        void Draw(float turn) => Frame(new(0, 2.5f, 6), new(0, 0, 0), () =>
        {
            Block(block, new(-20, -1, -20), new(20, 0, 20));
            DrawModelEx(block, new(1.5f, 1.1f, 0), Vector3.UnitY, turn, new(2, 2, 2), new Color(200, 200, 200));
        });
        UntilShown(() => Draw(0));
        Renderer.VoxelMovers.Should().BeNull("nothing moved yet");
        int frames = 0, kept = Renderer.VoxelScene!.Copies.Count;
        for (; Renderer.VoxelMovers is null && frames < 20_000; frames++)
        {
            kept = Math.Min(kept, Renderer.VoxelScene.Copies.Count);
            Draw(1 + frames % 2);
        }
        output.WriteLine($"read after {frames} frames");
        kept.Should().Be(2, "the store keeps the cube until a ray can read its copy");
        Renderer.VoxelMovers.Should().NotBeNull("the pipelines stand in the end");
    }

    // The mean of how far two pictures' points are apart where both show a surface.
    private static float Apart(float[][] a, float[][] b) =>
        a.SelectMany(row => row).Zip(b.SelectMany(row => row)).Where(pair => pair.First >= 0 && pair.Second >= 0).Average(pair => MathF.Abs(pair.First - pair.Second));
}

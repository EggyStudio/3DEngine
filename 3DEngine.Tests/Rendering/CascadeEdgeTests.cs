using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// A canyon under a sky with no sun, seen from above along its length, its floor's light read down
/// the picture's middle across the ends of the world's cascades and the last cascade, past which
/// the sky's light reaches the floor unhidden, and a closed room under the same sky, with the eye
/// inside turned through a circle and in the frames before its last cascade is built, a closed room
/// longer than four times the last cascade's spacing, whose rays go on to the field's edge, and a
/// closed corridor walked down as the field's shifts bring its walls in.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed partial class CascadeEdgeTests : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Width = 320, Height = 180;

    [NeedsVulkanTheory(SplitAtWindowSize = true)]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void The_Floors_Light_Fades_Across_Each_Cascades_End_Rather_Than_Stepping(GlobalIllumination quality)
    {
        // Read from one cascade alone, the floor's light would step from one row to the next at the
        // third cascade's end and at the last's, past which the sky's light lights it unhidden.
        // Each one's outer band fades it across the end, and the bound lies under the least of
        // those steps.
        var (step, at) = FloorStep(quality, () => SetAmbientLight(new Color(140, 170, 220), 1));
        step.Should().BeLessThan(0.06, $"the floor's light at {quality} changes from one row to the next by no step, as it did {at:0} blocks out");
    }

    [NeedsVulkanTheory(SplitAtWindowSize = true)]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void The_Floors_Reflection_Of_The_Sky_Fades_Across_The_Fields_End_Rather_Than_Stepping(GlobalIllumination quality)
    {
        // Lit by a sky map, the floor reflects the sky on both sides of the field's end, its light
        // changing from one row to the next by under 0.06.
        var (step, at) = FloorStep(quality, () => SetEnvironmentMap(GenImageColor(64, 32, new Color(140, 170, 220))));
        step.Should().BeLessThan(0.06, $"the floor's light at {quality} changes from one row to the next by no step, as it did {at:0} blocks out");
    }

    // The largest change in the floor's light from one row to the next of a canyon lit as light
    // says, and how far along it lay.
    private static (double Step, float At) FloorStep(GlobalIllumination quality, Action lightUp)
    {
        var (camera, block) = Canyon(Width, Height, quality, lightUp);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        UnloadModel(block);

        // Each row's floor light from below the horizon to the picture's foot, the middle sixteen
        // pixels averaged, out to 125 blocks along the canyon.
        var rows = new List<(float Along, double Light)>();
        for (int y = Height / 3; y < Height; y++)
        {
            var ray = GetScreenToWorldRayEx(new Vector2(Width / 2f, y + 0.5f), camera, Width, Height);
            if (ray.Direction.Y >= -1e-4f) continue;
            var along = -(ray.Position + ray.Direction * (-ray.Position.Y / ray.Direction.Y)).Z;
            if (along > 125) continue;
            double sum = 0;
            for (int x = Width / 2 - 8; x < Width / 2 + 8; x++)
            {
                int p = (y * Width + x) * 4;
                sum += 0.2126 * light[p] + 0.7152 * light[p + 1] + 0.0722 * light[p + 2];
            }
            rows.Add((along, sum / 16));
        }
        rows.Should().HaveCountGreaterThan(40, "the floor is seen out past the last cascade");
        return rows.Zip(rows.Skip(1), (a, b) => (Math.Abs(b.Light / a.Light - 1), a.Along)).MaxBy(s => s.Item1);
    }

    // The canyon in a window of the size given, lit as light says and drawn for 60 frames from 20
    // units over its floor looking 12 degrees down its length. It gives the eye and the block the
    // floor and walls are drawn from.
    private static (Camera3D Camera, Model Block) Canyon(int width, int height, GlobalIllumination quality, Action lightUp)
    {
        var config = Config.Default.WithWindow("cascade edge", width, height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(4, 0.25f, 2);
        SetGlobalIllumination(quality);
        lightUp();
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var eye = new Vector3(0, 20, 10);
        var down = 12 * MathF.PI / 180;
        var camera = new Camera3D(eye, eye + new Vector3(0, -MathF.Sin(down), -MathF.Cos(down)), Vector3.UnitY, 50);
        for (int frame = 0; frame < 60; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawModelEx(block, new Vector3(0, -0.5f, -200), Vector3.UnitY, 0, new Vector3(60, 1, 420), new Color(180, 180, 180));
            DrawModelEx(block, new Vector3(-11, 6, -200), Vector3.UnitY, 0, new Vector3(2, 12, 420), new Color(160, 160, 160));
            DrawModelEx(block, new Vector3(11, 6, -200), Vector3.UnitY, 0, new Vector3(2, 12, 420), new Color(160, 160, 160));
            EndMode3D();
            EndDrawing();
        }
        return (camera, block);
    }

    [NeedsVulkanTheory(SplitAtWindowSize = true)]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void A_Floor_Point_None_Of_Whose_Finest_Probes_Stands_Takes_The_Light_Of_The_Cascades_Above(GlobalIllumination quality)
    {
        // Seen at 960 by 540, the canyon asks the finest cascade for more probes than its pool
        // holds, and many points of the floor find none of the eight about them standing. Each
        // such point within the store's reach takes the light of the probes it sees in the first
        // cascade above that has one, which a refused probe asks for in its place. Without that
        // light it would be kept as untaken, as a point past the store is, and read -1.
        var (_, block) = Canyon(960, 540, quality, () =>
        {
            SetAmbientLight(new Color(140, 170, 220), 1);
            GetApp().World.Resource<GlobalIlluminationSettings>().SplitCauseRead = true;
        });
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var device = (GraphicsDevice)renderer.Context.Graphics!;
        var stages = GlobalIlluminationStages.Of(device);
        var indirect = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
        var (surface, reach) = (indirect.Surface!, indirect.SplitReach(renderer.RenderWorld, device));
        var (causes, gathered) = (stages.ReadSplitCauses(surface), stages.ReadSurfaceGather(surface));
        UnloadModel(block);

        // A seen point holds its distance in the gather's w, and its causes read -1 for the age of
        // its youngest probe where none of its eight stands. A point nearer to the eye than the
        // store reaches along an axis lies within the store.
        reach.Should().BeGreaterThan(0, "the store reaches out from the eye");
        var seen = Enumerable.Range(0, (int)(surface.Width * surface.Height)).Where(i => gathered[i * 4 + 3] >= 0 && gathered[i * 4 + 3] < reach).ToArray();
        var bare = seen.Where(i => causes[i * 4 + 3] < 0).ToArray();
        bare.Length.Should().BeGreaterThan(seen.Length / 30, $"the finest pool at {quality} is too small for the floor seen this wide");
        bare.Should().OnlyContain(i => gathered[i * 4] > 0, $"a point none of whose finest probes stands takes the light of the cascades above at {quality}");
    }

    [NeedsVulkanTheory(Skip = SplitHolds.BounceLag)]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void A_Closed_Rooms_Walls_Stay_Dark_At_Every_Heading_Of_An_Eye_Inside(GlobalIllumination quality)
    {
        // The cascades lie 0.35 of their width ahead of the eye, which stands 1.6 to 9.6 cells from
        // the side behind it. With the last cascade's band across that side, the walls took the
        // sky's light whole wherever the band reached them, at some headings and not others as the
        // cascades turned with the eye. With each band kept clear of the eye, they stay dark at
        // every heading at both qualities.
        var config = Config.Default.WithWindow("closed room", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(4, 0.25f, 2);
        SetGlobalIllumination(quality);
        // A sky of one blue over a gray ground, as an environment map, which the room hides, where an
        // ambient light lights every surface whether the sky reaches it or not.
        var sky = new byte[64 * 32 * 4];
        for (int i = 0; i < 64 * 32; i++)
            (sky[i * 4], sky[i * 4 + 1], sky[i * 4 + 2], sky[i * 4 + 3]) = i < 64 * 16 ? ((byte)120, (byte)165, (byte)230, (byte)255) : ((byte)90, (byte)100, (byte)110, (byte)255);
        SetEnvironmentMap(new Image(sky, 64, 32));
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var stone = new Color(150, 150, 150);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var eye = new Vector3(0.5f, 1.6f, 1);

        // The picture's mean light after a few frames looking along a heading, the room closed or
        // only its floor drawn.
        double Seen(int heading, bool closed, int frames)
        {
            var toward = heading * MathF.PI / 180;
            var camera = new Camera3D(eye, eye + new Vector3(MathF.Sin(toward), -0.25f, -MathF.Cos(toward)), Vector3.UnitY, 70);
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                DrawModelEx(block, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(64, 1, 64), stone);
                if (closed)
                {
                    DrawModelEx(block, new Vector3(-3.5f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(1, 3, 8), stone);
                    DrawModelEx(block, new Vector3(3.5f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(1, 3, 8), stone);
                    DrawModelEx(block, new Vector3(0, 1.5f, -3.5f), Vector3.UnitY, 0, new Vector3(6, 3, 1), stone);
                    DrawModelEx(block, new Vector3(0, 1.5f, 3.5f), Vector3.UnitY, 0, new Vector3(6, 3, 1), stone);
                    DrawModelEx(block, new Vector3(0, 4, 0), Vector3.UnitY, 0, new Vector3(8, 2, 8), stone);
                }
                EndMode3D();
                EndDrawing();
            }
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
            double sum = 0;
            for (int p = 0; p < Width * Height * 4; p += 4)
                sum += 0.2126 * light[p] + 0.7152 * light[p + 1] + 0.0722 * light[p + 2];
            return sum / (Width * Height);
        }

        var open = Seen(0, closed: false, 8);
        Seen(0, closed: true, 16);
        var headings = Enumerable.Range(0, 12).Select(i => (Heading: i * 30, Light: Seen(i * 30, closed: true, 3) / open)).ToList();
        UnloadModel(block);
        var (heading, most) = headings.MaxBy(h => h.Light);
        most.Should().BeLessThan(0.002, $"the room hides the sky at {quality} at every heading, where at {heading} degrees it read {most:0.0000} of the open floor's light");
    }

    [NeedsSplitTraceFact]
    public void A_Face_Before_The_Eye_Stays_Dark_Where_The_Eye_Stands_Nearest_The_Last_Cascades_Side()
    {
        // A pillar's face a block and a half before an eye standing near the last cascade's side
        // behind it holds the probes' light and hides the sky. The cascades lie around the eye,
        // which stands half a cascade less half a snap from a side at the nearest, where the face
        // reads under 0.002 of the sky.
        var config = Config.Default.WithWindow("near the side", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(4, 0.25f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        var sky = new byte[64 * 32 * 4];
        for (int i = 0; i < 64 * 32; i++)
            (sky[i * 4], sky[i * 4 + 1], sky[i * 4 + 2], sky[i * 4 + 3]) = i < 64 * 16 ? ((byte)120, (byte)165, (byte)230, (byte)255) : ((byte)90, (byte)100, (byte)110, (byte)255);
        SetEnvironmentMap(new Image(sky, 64, 32));
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var stone = new Color(150, 150, 150);
        var renderer = GetApp().World.Resource<Engine.Renderer>();

        // The eye looks west from the room's middle, the room moved along x to where the last
        // cascade's side behind the eye, to the east, lies nearest it.
        var west = Vector3.Normalize(new Vector3(-1, -0.25f, 0));
        double Seen(Vector3 eye, bool closed, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(new Camera3D(eye, eye + west, Vector3.UnitY, 70));
                var x = eye.X;
                DrawModelEx(block, new Vector3(x, -0.5f, 0), Vector3.UnitY, 0, new Vector3(64, 1, 64), stone);
                if (closed)
                {
                    DrawModelEx(block, new Vector3(x - 3.5f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(1, 3, 8), stone);
                    DrawModelEx(block, new Vector3(x + 3.5f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(1, 3, 8), stone);
                    DrawModelEx(block, new Vector3(x, 1.5f, -3.5f), Vector3.UnitY, 0, new Vector3(6, 3, 1), stone);
                    DrawModelEx(block, new Vector3(x, 1.5f, 3.5f), Vector3.UnitY, 0, new Vector3(6, 3, 1), stone);
                    DrawModelEx(block, new Vector3(x, 4, 0), Vector3.UnitY, 0, new Vector3(8, 2, 8), stone);
                    DrawModelEx(block, new Vector3(x - 1.5f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.5f, 3, 0.5f), stone);
                }
                EndMode3D();
                EndDrawing();
            }
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
            double sum = 0;
            for (int p = 0; p < Width * Height * 4; p += 4)
                sum += 0.2126 * light[p] + 0.7152 * light[p + 1] + 0.0722 * light[p + 2];
            return sum / (Width * Height);
        }

        var open = Seen(new Vector3(0, 1.6f, 0), closed: false, 8);
        var plan = renderer.RenderWorld.TryGet<SceneFieldRenderer>()!.Plan!;
        var last = plan.Cascades - 1;
        float Behind(Vector3 eye) => (plan.OriginAround(last, eye).X + SceneFieldPlan.Resolution * plan.CellOf(last) - eye.X) / plan.CellOf(last);
        var place = Enumerable.Range(0, 64).Select(i => new Vector3(i * 0.25f, 1.6f, 0)).MinBy(Behind);
        Behind(place).Should().BeGreaterThanOrEqualTo((SceneFieldPlan.Resolution - plan.SnapCells) / 2, "the cascades lie around the eye");
        var seen = Seen(place, closed: true, 24) / open;
        UnloadModel(block);
        seen.Should().BeLessThan(0.002, $"the pillar's face before the eye, {Behind(place):0.0} cells from the last cascade's side behind it, holds the probes' light and hides the sky");
    }
}

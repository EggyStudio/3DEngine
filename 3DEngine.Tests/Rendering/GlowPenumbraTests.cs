using System.Numerics;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// An emissive block on a floor with a wall half its height beside it, and the floor's light read
/// along a line across the wall's shadow. The penumbra holds still as the view turns and frame to
/// frame, follows a lamp placed or a wall taken away within a round of sixteen frames, and keeps
/// the shadow.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class GlowPenumbraTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Width = 320, Height = 180;

    // The frames an app is drawn before its first line is read, and a round of sixteen frames,
    // which a line is read over.
    private const int Warm = 48, Round = 16;

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void A_Turn_Of_A_Few_Pixels_Moves_The_Penumbra_With_The_World()
    {
        // The line read over a round with the view still and again with it turned five pixels. Each
        // pixel's share of the lamp is found at the floor about it, so the penumbra moves with the
        // floor, the turned line straying from the still one by under 0.065, and the still line's
        // frames stray from their mean by under 0.02. A way out of the wall that ends where it left
        // it leaves a march grazing the wall's top barely under it, the share under a wall one cell
        // thick read from the field's distance there, and the bound leaves room for what that moves
        // the line by at a turn of five, which differs from one GPU to another.
        using var scene = new Scene();
        var still = scene.Line(0, Warm, out var moved);
        var turned = scene.Line(5, 2 * Round, out _);
        Strays(turned, still).Should().BeLessThan(0.065, "a turn of five pixels moves the penumbra with the floor");
        moved.Should().BeLessThan(0.02, "the line holds still over a round");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void A_Lamp_Placed_Shows_At_Once_And_A_Wall_Taken_Away_Lets_It_Through_At_Once()
    {
        // The lamp placed after two rounds without it shows in the frame it is placed in, the
        // line's light within 4% of where it settles and its penumbra straying from where it
        // settles by under 0.12, and by under 0.015 a round on. The floor behind the wall takes the
        // lamp's light in the frame the wall goes, its line within 0.01 of a twin's drawn with no
        // wall from its first frame, at the same count of frames. Where the device traces rays it
        // is within 0.0145, the most over eight frames the wall may go in, the line being about 1%
        // brighter than the twin's in that one frame.
        double[] open;
        using (var twin = new Scene { Wall = false })
        {
            Placing(twin);
            open = twin.Read();
        }
        CloseWindow();
        UseApp(null);

        using var scene = new Scene();
        var (placed, round, settled) = Placing(scene);
        (placed.Sum() / settled.Sum()).Should().BeApproximately(1, 0.04, "the lamp's light shows in the frame it is placed in");
        Strays(placed, settled).Should().BeLessThan(0.12, "the penumbra in that frame is one point of a round");
        Strays(round, settled).Should().BeLessThan(0.015, "the penumbra settles within a round");

        scene.Wall = false;
        var opened = scene.Read();
        var strays = Strays(opened, open);
        output.WriteLine($"the opened line strays {strays:0.000000} from the twin's");
        strays.Should().BeLessThan(Probes.RayQuery.Value ? 0.0145 : 0.01,
            $"the floor behind the wall takes the lamp's light in the frame the wall goes, its line straying {strays:0.000000} from the twin's");

        // The lamp placed after two rounds without it, and the line read in the frame it is placed
        // in, a round on, and over the round after that.
        static (double[] Placed, double[] Round, double[] Settled) Placing(Scene scene)
        {
            scene.Lamp = false;
            scene.Frames(2 * Round);
            scene.Lamp = true;
            var placed = scene.Read();
            scene.Frames(Round - 1);
            var round = scene.Read();
            return (placed, round, scene.Line(0, Round, out _));
        }
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void The_Shadow_Settles_Within_Two_Rounds_Of_An_Apps_Start()
    {
        // The line read in the last frame of the app's first two rounds strays from where it
        // settles by under 0.02, the wall's shadow in place by then.
        using var scene = new Scene();
        scene.Frames(2 * Round - 1);
        var early = scene.Read();
        var settled = scene.Line(0, 2 * Round, out _);
        Strays(early, settled).Should().BeLessThan(0.02, "the shadow is in place two rounds after the app began");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void The_Floor_Behind_The_Wall_Stays_In_Its_Shadow()
    {
        // How much of the lamp a pixel sees is found over its faces, and the floor from 1.3 to 1.7
        // blocks out, from which the wall hides the lamp whole, reads under a fiftieth of the
        // line's peak. The mean of the half-size points about a pixel carries light up to two
        // pixels over a shadow's edge, and marched through the field the shadow ends hard between
        // 1.7 and 1.8, so where no ray of the device finds it the floor is read to 1.6.
        using var scene = new Scene();
        scene.Frames(Warm / 2);
        var line = scene.Read();
        var peak = line.Max();
        var (points, end) = Probes.RayQuery.Value ? (5, "1.7") : (4, "1.6");
        var shares = string.Join(' ', line.Select(light => $"{light / peak:0.0000}"));
        line.Take(points).Should().OnlyContain(light => light < 0.02 * peak,
            $"the floor from 1.3 to {end} blocks out lies in the wall's shadow, the lamp hidden from it, the line's peak {peak:0.000000} and its points as shares of it {shares}");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void Each_Frame_Draws_With_The_Build_That_Leaves_Out_What_It_Does_Not_Hold()
    {
        // The model pass's fragment stage is built whole, without the glow lights' marches and
        // without global illumination as well, each build smaller in SPIR-V than the one before,
        // and lavapipe compiles each as it first draws with its pipeline. Each frame takes its
        // build by its own glow lights and global illumination, so the lamp shows in the frame it
        // is placed in, as the test of a lamp placed reads. With gi.march off, where the split's
        // rays meet the window's meshes through the device's rays, they carry the lamp's light and
        // it lights no pixel straight, so the frame takes the build without it, and where they
        // march the field it lights each pixel straight still.
        using var scene = new Scene();
        var models = GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<ModelRenderer>()!;
        scene.Lamp = false;
        scene.Frames(2);
        models.Drew.Should().Be(ModelBuild.Lampless, "the frame holds no glow light");
        scene.Lamp = true;
        scene.Frames(1);
        models.Drew.Should().Be(ModelBuild.Whole, "the lamp placed is a glow light");
        scene.Lamp = false;
        scene.Frames(1);
        models.Drew.Should().Be(ModelBuild.Lampless, "the lamp taken away leaves none");
        scene.Lamp = true;
        GetApp().World.Resource<GlobalIlluminationSettings>().GlowMarched = false;
        scene.Frames(1);
        var carried = GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<GlobalIlluminationRenderer>()!.GlowAtHits;
        models.Drew.Should().Be(carried ? ModelBuild.Lampless : ModelBuild.Whole,
            carried ? "the split's rays carry the lamp's light" : "the lamp lights each pixel straight where the split's rays march the field");
        SetGlobalIllumination(GlobalIllumination.Off);
        scene.Frames(1);
        models.Drew.Should().Be(ModelBuild.Unbounced, "global illumination is off");
    }

    // How far a line strays from another on average, as a share of the light at each point, the
    // light floored at a tenth of the other's peak so the shadow's near nothing does not divide.
    private static double Strays(double[] line, double[] from)
    {
        var floor = 0.1 * from.Max();
        return line.Zip(from, (a, b) => Math.Abs(a - b) / Math.Max(b, floor)).Average();
    }

    // The block, the wall half its height a block and a quarter from it, and a floor, seen from
    // above and to the side.
    private sealed class Scene : IDisposable
    {
        private readonly Model _block, _lamp;
        private Camera3D _camera;

        public bool Lamp { get; set; } = true;
        public bool Wall { get; set; } = true;

        public Scene()
        {
            var config = Config.Default.WithWindow("glow penumbra", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
            UseApp(new App(config).AddPlugin(new DefaultPlugins()));
            SetSceneField(4, 0.25f, 2);
            SetGlobalIllumination(GlobalIllumination.High);
            SetAmbientLight(Color.Black, 0);
            _block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _lamp = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _lamp.Materials[0].Emissive = new Color(255, 200, 120);
            _lamp.Materials[0].EmissiveIntensity = 4;
            _camera = View(0);
        }

        // The view turned so the picture's middle moves `shift` pixels.
        private static Camera3D View(int shift)
        {
            var eye = new Vector3(4.5f, 2.5f, 2.5f);
            var focal = Width / 2f / MathF.Tan(MathF.Atan(MathF.Tan(70 * MathF.PI / 360) * Width / Height));
            var ahead = Vector3.Transform(new Vector3(2.5f, 0, 0) - eye, Matrix4x4.CreateRotationY(MathF.Atan(shift / focal)));
            return new Camera3D(eye, eye + ahead, Vector3.UnitY, 70);
        }

        public void Frames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(_camera);
                DrawModelEx(_block, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(64, 1, 64), new Color(200, 200, 200));
                if (Lamp)
                    DrawModelEx(_lamp, new Vector3(0, 0.5f, 0), Vector3.UnitY, 0, Vector3.One, new Color(230, 190, 110));
                if (Wall)
                    DrawModelEx(_block, new Vector3(1.125f, 0.25f, 0), Vector3.UnitY, 0, new Vector3(0.25f, 0.5f, 2), new Color(120, 120, 120));
                EndMode3D();
                EndDrawing();
            }
        }

        // The view turned by `shift` pixels drawn `warm` frames, then the line over a round, with
        // in moved how far the round's frames strayed from it on average.
        public double[] Line(int shift, int warm, out double moved)
        {
            _camera = View(shift);
            Frames(warm);
            var lines = Enumerable.Range(0, Round).Select(_ => Read()).ToArray();
            var mean = Enumerable.Range(0, lines[0].Length).Select(i => lines.Average(l => l[i])).ToArray();
            moved = lines.Average(l => Strays(l, mean));
            return mean;
        }

        // The next frame's floor light, linear, along x across the wall's shadow from 1.3 to 4.3
        // blocks at z 0, each point bilinear between the pixels around it.
        public double[] Read()
        {
            Frames(1);
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
            return [.. Enumerable.Range(0, 31).Select(i =>
            {
                var at = GetWorldToScreenEx(new Vector3(1.3f + i * 0.1f, 0, 0), _camera, Width, Height);
                int x0 = (int)MathF.Floor(at.X - 0.5f), y0 = (int)MathF.Floor(at.Y - 0.5f);
                float fx = at.X - 0.5f - x0, fy = at.Y - 0.5f - y0;
                double At(int px, int py)
                {
                    int p = (Math.Clamp(py, 0, Height - 1) * Width + Math.Clamp(px, 0, Width - 1)) * 4;
                    return 0.2126 * light[p] + 0.7152 * light[p + 1] + 0.0722 * light[p + 2];
                }
                return (At(x0, y0) * (1 - fx) + At(x0 + 1, y0) * fx) * (1 - fy) + (At(x0, y0 + 1) * (1 - fx) + At(x0 + 1, y0 + 1) * fx) * fy;
            })];
        }

        public void Dispose()
        {
            UnloadModel(_block);
            UnloadModel(_lamp);
        }
    }
}

using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The rooms of <c>shaders_bounce_rooms</c> at each quality of global illumination against
/// references path-traced through the GPU's rays, each view's frame held within its measured
/// difference from its reference.
/// </summary>
/// <remarks>
/// A reference is the view's light traced with 4096 paths a pixel at 160 by 90 with every face's
/// gloss (<see cref="ReferenceGloss.Every"/>), as the probes' rays light what they meet by its
/// gloss, averaged to 80 by 45, in linear light, checked in under <c>References/bounce</c>, and
/// setting <c>E3D_WRITE_REFERENCES=1</c> traces them again. The frame's linear light is averaged
/// the same, and a view's difference is its pixels' differences summed over the reference's light,
/// so one region's excess does not hide another's shortfall. The test runs where the GPU traces
/// rays, as the references are traced through them and the bounds were measured on such a GPU.
/// </remarks>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed partial class BounceRoomsTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Width = 160, Height = 90, Down = 2;

    [NeedsRayQueryFact]
    public void The_Grazing_Floor_At_Low_Keeps_Its_Difference_With_A_Far_Cascade_Set()
    {
        // With a far cascade the last counted one merged the far cascade's probes over its own sky
        // and took their share of the sky in its place, and the grazing floor at Low differed from
        // its reference by more than the bound it keeps without one. The last counted cascade
        // traces to the field's edge as the last does and merges nothing. The reference is traced
        // with every face's gloss, as the probes' rays light what they meet by its gloss, and the
        // bound stands a little over the difference the floor reads against it. The split's hits
        // take their bounce from the store's own probes, whose light on the floor the module is
        // still working on, and the floor reads 0.121 off its reference, which the bound of 0.13
        // holds with a little room.
        var share = Differs(7, GlobalIllumination.Low, far: true);
        share.Should().BeLessThan(0.13, $"the grazing floor with a far cascade differs from its reference by {share:0.000} of its light");
    }

    // How far a view's frame at a quality differs from its reference, its pixels' differences summed
    // over the reference's light, with a far cascade at the camera's far plane where far is set.
    private double Differs(int view, GlobalIllumination quality, bool far = false, Action? layout = null)
    {
        var config = Config.Default.WithWindow("bounce rooms", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2, farCascade: far ? float.PositiveInfinity : 0);
        using var rooms = new Rooms();
        var camera = Rooms.Views[view - 1];
        void Frames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                rooms.Draw(camera);
                EndMode3D();
                EndDrawing();
            }
        }

        var path = Path.Combine(Folder(), $"view-{view}.pfm");
        if (!File.Exists(path) || Environment.GetEnvironmentVariable("E3D_WRITE_REFERENCES") == "1")
        {
            // Traced at High, where the window's meshes are built for the GPU's rays.
            SetGlobalIllumination(GlobalIllumination.High);
            Frames(SceneFieldPlan.SettleFrames + 30);
            using var folder = new TestFolder("engine-bounce-");
            var traced = Path.Combine(folder.Path, $"view-{view}.png");
            BounceReference.Trace(GetApp().World, traced, 4096, gloss: ReferenceGloss.Every);
            var (width, height, light) = BounceReference.ReadPfm(traced + ".pfm");
            WritePfm(path, Averaged(light, width, height, 3));
        }

        // The light read at rest, twelve cycles of sixteen frames past the field's settling, since
        // the light past the first bounce settles a cycle at a time and each whole cycle is eased
        // into the next across the cycle after it.
        SetGlobalIllumination(quality);
        layout?.Invoke();
        Frames(SceneFieldPlan.SettleFrames + 190);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var decoded = renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!;
        var frame = Averaged(((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(decoded.ColorView.Image), Width, Height, 4);
        var (_, _, reference) = BounceReference.ReadPfm(path);
        double differs = 0, lit = 0;
        for (int i = 0; i < reference.Length; i++)
        {
            differs += Math.Abs(frame[i] - reference[i]);
            lit += reference[i];
        }
        return differs / lit;
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void The_Thin_Rooms_Corner_Takes_No_Light_From_The_Lamp_Outside()
    {
        // The thin room seen as shaders_bounce_rooms' capture sees it, where the right wall meets
        // the front wall at the outside lamp's height. A pixel there read the world's probes by
        // their reach, and one beyond the walls thinner than their spacing lent it the lamp's
        // light, the corner's brightest several times the wall beside it, where a path-traced
        // reference reads it a little brighter than the wall. Read from the probes it sees through
        // the field, it reads as the reference does.
        const int Wide = 800, High = 450;
        var config = Config.Default.WithWindow("bounce rooms", Wide, High) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[1]);
            rooms.Draw(Rooms.Views[1]);
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
        double At(int x, int y) => 0.2126 * light[(y * Wide + x) * 4] + 0.7152 * light[(y * Wide + x) * 4 + 1] + 0.0722 * light[(y * Wide + x) * 4 + 2];
        double brightest = 0, beside = 0;
        for (int y = 150; y < 260; y++)
        {
            for (int x = 676; x < 692; x++) brightest = Math.Max(brightest, At(x, y));
            for (int x = 630; x < 660; x++) beside += At(x, y) / 30;
        }
        beside /= 110;
        (brightest / beside).Should().BeLessThan(1.4, "the corner reads the wall's light, not the lamp's beyond the walls");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void The_Thin_Walls_Foot_Takes_No_Light_From_The_Lamp_Outside()
    {
        // The thin room's right wall along its foot, seen as the corner's test sees it, with the
        // lamp outside the wall and with that lamp off, which a path-traced reference reads alike.
        // The points beside the wall read the world's probes by their reach, and those beyond it
        // read as seeing the points through the slack the reach is given (probeSees), which over
        // half the probes' spacing lent them the lamp's light through the wall 0.1 thick, and over
        // an eighth keeps the foot within the bound.
        const int Wide = 800, High = 450;
        var config = Config.Default.WithWindow("bounce rooms", Wide, High) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        double Foot()
        {
            for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(Rooms.Views[1]);
                rooms.Draw(Rooms.Views[1]);
                EndMode3D();
                EndDrawing();
            }
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
            double sum = 0;
            for (int y = 300; y < 322; y++)
                for (int x = 430; x < 520; x++)
                    sum += 0.2126 * light[(y * Wide + x) * 4] + 0.7152 * light[(y * Wide + x) * 4 + 1] + 0.0722 * light[(y * Wide + x) * 4 + 2];
            return sum / (22 * 90);
        }

        var lit = Foot();
        SetLightColor(rooms.Outside, Color.White, 0);
        var dark = Foot();

        (lit / dark).Should().BeLessThan(1.1, $"the wall's foot reads {lit:0.0000} with the lamp outside and {dark:0.0000} without it");
    }

    // The first cascade's probe in the Cornell box's pocket between the floor and the small block, as
    // gi.probe reads it. Its texels' rays, one through each texel's middle, took the lamp's bright
    // spot on the panel's underside for a whole texel, a sixty-fourth of the sphere, its upward face
    // far over the path-traced reference's. Four rays a texel, one from the middle of each quarter
    // of it, hold each face within the bound.
    [NeedsRayQueryFact]
    public void The_First_Cascades_Probe_In_The_Cornell_Boxs_Pocket_Reads_Each_Face_Near_The_Reference()
    {
        var config = Config.Default.WithWindow("bounce rooms", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[0]);
            rooms.Draw(Rooms.Views[0]);
            EndMode3D();
            EndDrawing();
        }
        var probe = BounceReference.MeasureProbe(GetApp().World, new Vector3(0.6f, 0.6f, 1.8f), 256, -1, 0, out var why);
        probe.Should().NotBeNull(why);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        string[] names = ["+x", "-x", "+y", "-y", "+z", "-z"];
        var shares = Enumerable.Range(0, 6).Select(f => Luminance(probe!.Faces[f]) / Luminance(probe.FacesReference[f]) - 1).ToArray();
        var read = string.Join(", ", Enumerable.Range(0, 6).Select(f => $"{names[f]} {shares[f]:+0.00;-0.00}"));
        shares.Should().OnlyContain(share => Math.Abs(share) < 0.3f, $"each face reads the light its texels hold, not a spot under the lamp for a whole texel, {read}");
    }

    // The first cascade's probe in the Cornell box's pocket, as the test above reads it, its upward
    // face's part from the cascade above, the ways that met nothing within its interval. Read along
    // the same way from where they stand, the probes above lent the ceiling nearer the lamp that
    // they meet, far over the path-traced reference. Read toward the point of the pocket's ray
    // nearest where their own met a surface, they lend it within the bound.
    [NeedsRayQueryFact]
    public void The_Pocket_Probes_Light_From_The_Cascade_Above_Is_Read_Toward_What_Its_Own_Rays_Would_Meet()
    {
        var config = Config.Default.WithWindow("bounce rooms", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[0]);
            rooms.Draw(Rooms.Views[0]);
            EndMode3D();
            EndDrawing();
        }
        var probe = BounceReference.MeasureProbe(GetApp().World, new Vector3(0.6f, 0.6f, 1.8f), 256, -1, 0, out var why);
        probe.Should().NotBeNull(why);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        var above = probe!.Each.Where(way => way.Met == 2).Select(way => (Weight: Math.Max(way.Way.Y, 0) * way.Share, way.Merged, way.Reference)).ToArray();
        var lent = above.Sum(way => Luminance(way.Merged) * way.Weight) / above.Sum(way => Luminance(way.Reference) * way.Weight);
        lent.Should().BeLessThan(2, $"the probes above are read toward what the pocket's own rays would meet, {lent:0.00} of the reference");
    }

    // The ninth room's right corner, where its floor meets the wall, at 800 by 450 at High, each
    // point of the corner the brightest of the pixels around it against the floor and the wall a
    // quarter of a block off it. The glow lights' pass took a texel of the frame before by its
    // distance from the eye alone, and at a corner the other surface's texels lie as far, so the
    // floor took the wall's share of its rough light times its own, a line of light along the
    // corner a texel apart. Taken only from texels facing as the point does, the corner's points
    // read as the floor and the wall beside them.
    [NeedsVulkanFact]
    public void A_Corner_Lit_By_Glow_Lights_Carries_No_Line_Of_Light_Along_It()
    {
        var config = Config.Default.WithWindow("bounce rooms", 800, 450) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        GridLayout.ForTheGridsOwnReading();
        using var rooms = new Rooms();
        var camera = Rooms.Views[8];
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            rooms.Draw(camera);
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
        float Luminance(int x, int y)
        {
            var i = (Math.Clamp(y, 0, 449) * 800 + Math.Clamp(x, 0, 799)) * 4;
            return 0.2126f * light[i] + 0.7152f * light[i + 1] + 0.0722f * light[i + 2];
        }
        float Around(Vector3 at, bool brightest)
        {
            var p = GetWorldToScreenEx(at, camera, 800, 450);
            float most = 0, sum = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var l = Luminance((int)p.X + dx, (int)p.Y + dy);
                    (most, sum) = (Math.Max(most, l), sum + l);
                }
            return brightest ? most : sum / 9;
        }
        var over = new List<float>();
        for (float z = -3.5f; z <= 1.5f; z += 0.05f)
            over.Add(Around(new Vector3(323.99f, 0.01f, z), true) / Math.Max(Around(new Vector3(323.75f, 0, z), false), Around(new Vector3(324, 0.25f, z), false)) - 1);
        var said = $"the corner's points {over.Average():+0%;-0%} over the floor and the wall beside them, {over.Count(o => o > 0.2)} of {over.Count} more than 20%";
        over.Average().Should().BeLessThan(0.1f, said);
        over.Count(o => o > 0.2f).Should().BeLessThan(15, said);
    }

    // The references' folder beside this file.
    private static string Folder([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "References", "bounce");

    // Light of width by height, channels a pixel, rows from the top, averaged over Down by Down
    // pixels, three channels a pixel, a pixel past the picture's light taken as nothing.
    private static float[] Averaged(float[] light, int width, int height, int channels)
    {
        var (w, h) = (width / Down, height / Down);
        var averaged = new float[w * h * 3];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    float sum = 0;
                    for (int dy = 0; dy < Down; dy++)
                        for (int dx = 0; dx < Down; dx++)
                        {
                            var value = light[((y * Down + dy) * width + x * Down + dx) * channels + c];
                            sum += float.IsFinite(value) ? value : 0;
                        }
                    averaged[(y * w + x) * 3 + c] = sum / (Down * Down);
                }
        return averaged;
    }

    // A PFM file of the averaged light, its rows from the bottom as the format has them and as
    // BounceReference.ReadPfm reads them.
    private static void WritePfm(string path, float[] light)
    {
        var (w, h) = (Width / Down, Height / Down);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.Write(Encoding.ASCII.GetBytes($"PF\n{w} {h}\n-1.0\n"));
        for (int y = h - 1; y >= 0; y--)
            file.Write(MemoryMarshal.AsBytes(light.AsSpan(y * w * 3, w * 3)));
    }

    // The rooms, their lights and their views as shaders_bounce_rooms has them, the carried lamp
    // where it starts or at another of its places, and the green wall beside it where it starts or
    // moved.
    private sealed class Rooms : IDisposable
    {
        private readonly Model _slab, _glow, _strip, _lamp;
        private readonly Vector3 _carried;
        private readonly bool _moved;

        // The bright lamp close outside the thin room's right wall.
        public LightHandle Outside { get; }

        // The lamp under the first room's ceiling, which a test switches by its color.
        public LightHandle Lamp { get; }
        public static readonly Color LampColor = new(255, 236, 210);
        public const float LampIntensity = 9;

        // The sun over the rooms, which a test steps as a game steps day and night, by its color.
        public LightHandle Sun { get; }
        public static readonly Color SunColor = new(255, 245, 230);

        public static readonly Camera3D[] Views =
        [
            new(new Vector3(0, 2.5f, 8), new Vector3(0, 2.4f, 0), Vector3.UnitY, 45),
            new(new Vector3(38.3f, 1.4f, 1.6f), new Vector3(41.8f, 1.1f, -0.4f), Vector3.UnitY, 60),
            new(new Vector3(87.5f, 1.4f, 0), new Vector3(72, 1, 0), Vector3.UnitY, 60),
            new(new Vector3(122.6f, 1.6f, 2.6f), new Vector3(118, 0.8f, -1), Vector3.UnitY, 65),
            new(new Vector3(172, 4, 9), new Vector3(162, 0.6f, -5), Vector3.UnitY, 50),
            new(new Vector3(200, 1.4f, 2.3f), new Vector3(200, 1.3f, -2.5f), Vector3.UnitY, 65),
            new(new Vector3(234.5f, 0.35f, 5.5f), new Vector3(245, 0.15f, -5), Vector3.UnitY, 60),
            new(new Vector3(282.6f, 1.7f, 2.6f), new Vector3(278.5f, 1, -1.5f), Vector3.UnitY, 65),
            new(new Vector3(320, 2.6f, 3.2f), new Vector3(320, 0, -0.3f), Vector3.UnitY, 60),
        ];

        public Rooms(Vector3? carried = null, bool moved = false, float roughness = 0.5f)
        {
            _carried = carried ?? new Vector3(278, 2, -1.5f);
            _moved = moved;
            Sun = CreateDirectionalLight(Vector3.Normalize(new Vector3(0.8f, -1, 0.25f)), SunColor, 1.5f, castsShadows: true);
            Lamp = CreatePointLight(new Vector3(0, 4.2f, 0), LampColor, LampIntensity, range: 12);
            CreatePointLight(new Vector3(40, 2.2f, 0), Color.White, 0.6f, range: 8);
            Outside = CreatePointLight(new Vector3(43, 1.5f, 0), Color.White, 25, range: 10, castsShadows: true);
            CreatePointLight(new Vector3(240, 2.6f, 0), new Color(255, 236, 210), 14, range: 16);
            CreatePointLight(_carried, new Color(255, 230, 200), 8, range: 10, castsShadows: true);
            _slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _slab.Materials[0].Roughness = roughness;
            _glow = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _glow.Materials[0].Emissive = new Color(255, 240, 220);
            _glow.Materials[0].EmissiveIntensity = 6;
            _strip = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _strip.Materials[0].Emissive = new Color(255, 230, 190);
            _strip.Materials[0].EmissiveIntensity = 30;
            _lamp = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _lamp.Materials[0].Emissive = new Color(255, 200, 120);
            _lamp.Materials[0].EmissiveIntensity = 4;
        }

        // The middle of the room a view looks into, the rooms standing 40 units apart along x, which
        // the field lies around, as the example has it.
        public static Vector3 Middle(Camera3D view) => new(MathF.Round(view.Target.X / 40) * 40, 1.5f, 0);

        // The rooms, the field around the middle of the one the view looks into.
        public void Draw(Camera3D view)
        {
            SetSceneFieldCenter(Middle(view));
            var white = new Color(220, 220, 215);
            var red = new Color(200, 30, 30);
            var green = new Color(30, 170, 40);
            Box(_slab, new Vector3(0, -0.15f, 0), new Vector3(5.6f, 0.3f, 5.6f), white);
            Box(_slab, new Vector3(0, 5.15f, 0), new Vector3(5.6f, 0.3f, 5.6f), white);
            Box(_slab, new Vector3(0, 2.5f, -2.65f), new Vector3(5.6f, 5.6f, 0.3f), white);
            Box(_slab, new Vector3(-2.65f, 2.5f, 0), new Vector3(0.3f, 5.6f, 5.6f), red);
            Box(_slab, new Vector3(2.65f, 2.5f, 0), new Vector3(0.3f, 5.6f, 5.6f), green);
            Box(_slab, new Vector3(-0.9f, 1.5f, -0.8f), new Vector3(1.4f, 3, 1.4f), white, 20);
            Box(_slab, new Vector3(1, 0.7f, 0.7f), new Vector3(1.4f, 1.4f, 1.4f), white, -18);
            Box(_glow, new Vector3(0, 4.97f, 0), new Vector3(1.6f, 0.06f, 1.6f), Color.White);

            Room(new Vector3(40, 0, 0), new Vector3(4, 3, 4), 0.1f, white);
            Box(_slab, new Vector3(40.8f, 0.5f, -0.6f), new Vector3(1, 1, 1), white);

            Room(new Vector3(80, 0, 0), new Vector3(16, 2.5f, 2), 0.3f, white, openToward: true);

            Box(_slab, new Vector3(120, -0.15f, 0), new Vector3(6.6f, 0.3f, 6.6f), white);
            Box(_slab, new Vector3(120, 3.15f, 0), new Vector3(6.6f, 0.3f, 6.6f), white);
            Box(_slab, new Vector3(120, 1.5f, -3.15f), new Vector3(6.6f, 3, 0.3f), white);
            Box(_slab, new Vector3(120, 1.5f, 3.15f), new Vector3(6.6f, 3, 0.3f), white);
            Box(_slab, new Vector3(123.15f, 1.5f, 0), new Vector3(0.3f, 3, 6), green);
            Box(_slab, new Vector3(116.85f, 0.25f, 0), new Vector3(0.3f, 0.5f, 6), white);
            Box(_slab, new Vector3(116.85f, 2.8f, 0), new Vector3(0.3f, 0.4f, 6), white);
            Box(_slab, new Vector3(116.85f, 1.55f, -2.5f), new Vector3(0.3f, 2.1f, 1), white);
            Box(_slab, new Vector3(116.85f, 1.55f, 2.5f), new Vector3(0.3f, 2.1f, 1), white);

            Box(_slab, new Vector3(165, -0.15f, -6), new Vector3(30, 0.3f, 30), white);
            float[] apart = [1, 3, 6];
            for (int i = 0; i < 3; i++)
            {
                var z = -i * 5f;
                Box(_slab, new Vector3(160, 0.75f, z), new Vector3(1, 1.5f, 1), white);
                Box(_slab, new Vector3(160.5f + apart[i] + 0.15f, 1.5f, z), new Vector3(0.3f, 3, 2.5f), red);
            }

            Room(new Vector3(200, 0, 0), new Vector3(5, 3, 5), 0.3f, white);
            Box(_strip, new Vector3(200, 1.5f, -2.45f), new Vector3(2, 0.06f, 0.06f), Color.White);

            Room(new Vector3(240, 0, 0), new Vector3(12, 3, 12), 0.3f, white);

            Room(new Vector3(280, 0, 0), new Vector3(6, 3, 6), 0.3f, white);
            Box(_slab, new Vector3(277.15f, 1.5f, 0), new Vector3(0.3f, 3, 6), red);
            Box(_slab, new Vector3(_moved ? 281.5f : 280, 1.25f, -1), new Vector3(0.2f, 2.5f, 2.5f), green);
            DrawSphere(_carried, 0.08f, new Color(255, 230, 200));

            var dim = new Color(60, 60, 58);
            Box(_slab, new Vector3(320, -0.15f, 0), new Vector3(8.6f, 0.3f, 8.6f), white);
            Box(_slab, new Vector3(320, 3.15f, 0), new Vector3(8.6f, 0.3f, 8.6f), dim);
            Box(_slab, new Vector3(320, 1.5f, -4.15f), new Vector3(8.6f, 3, 0.3f), dim);
            Box(_slab, new Vector3(320, 1.5f, 4.15f), new Vector3(8.6f, 3, 0.3f), dim);
            Box(_slab, new Vector3(315.85f, 1.5f, 0), new Vector3(0.3f, 3, 8), dim);
            Box(_slab, new Vector3(324.15f, 1.5f, 0), new Vector3(0.3f, 3, 8), dim);
            Box(_lamp, new Vector3(320, 0.3f, 0), new Vector3(0.6f, 0.6f, 0.6f), new Color(230, 190, 110));
            Box(_slab, new Vector3(321.2f, 0.45f, 0), new Vector3(0.15f, 0.9f, 1.2f), dim);
            for (int i = 0; i < 4; i++)
                Box(_lamp, new Vector3(317.7f + (i & 1) * 0.6f, 0.3f, -2.1f + (i >> 1) * 0.6f), new Vector3(0.6f, 0.6f, 0.6f), new Color(230, 190, 110));
        }

        private void Room(Vector3 floor, Vector3 size, float thick, Color color, bool openToward = false)
        {
            var (w, h, d) = (size.X, size.Y, size.Z);
            var t = thick;
            Box(_slab, floor + new Vector3(0, -t / 2, 0), new Vector3(w + 2 * t, t, d + 2 * t), color);
            Box(_slab, floor + new Vector3(0, h + t / 2, 0), new Vector3(w + 2 * t, t, d + 2 * t), color);
            Box(_slab, floor + new Vector3(0, h / 2, -d / 2 - t / 2), new Vector3(w + 2 * t, h, t), color);
            Box(_slab, floor + new Vector3(0, h / 2, d / 2 + t / 2), new Vector3(w + 2 * t, h, t), color);
            if (!openToward) Box(_slab, floor + new Vector3(-w / 2 - t / 2, h / 2, 0), new Vector3(t, h, d), color);
            Box(_slab, floor + new Vector3(w / 2 + t / 2, h / 2, 0), new Vector3(t, h, d), color);
        }

        private static void Box(Model slab, Vector3 middle, Vector3 size, Color color, float turn = 0) =>
            DrawModelEx(slab, middle, Vector3.UnitY, turn, size, color);

        public void Dispose()
        {
            UnloadModel(_slab);
            UnloadModel(_glow);
            UnloadModel(_strip);
            UnloadModel(_lamp);
        }
    }
}

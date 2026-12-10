using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

public sealed partial class GlobalIlluminationTests
{
    [NeedsVulkanTheory(Skip = SplitHolds.BounceLag)]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low)]
    [WholeData(GlobalIllumination.High)]
    public void The_Indirect_Light_Goes_Within_Two_Frames_Of_The_Light_That_Went_Out(GlobalIllumination quality)
    {
        // The room an emissive panel lights by indirect light alone, drawn into a render texture
        // read each frame after the panel goes dark. The indirect light goes within two frames of
        // the panel, under a level 2 frames on, though the room's surfaces are lit more by the
        // panel's indirect light than by the panel. The whole form
        // draws both qualities and the short form Low alone (WholeData), in 22 seconds where the
        // whole takes 39.
        Open();
        SetGlobalIllumination(quality);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var panel = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        panel.Materials[0].Emissive = Color.White;
        var target = LoadRenderTexture(160, 96);
        float Drawn(float glow, int frames)
        {
            panel.Materials[0].EmissiveIntensity = glow;
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                BeginTextureMode(target);
                ClearBackground(Color.Black);
                BeginMode3D(new Camera3D(new Vector3(0, 1.5f, 4.5f), new Vector3(0, 1.2f, 0), Vector3.UnitY, 50));
                DrawModelEx(slab, new Vector3(0, -0.15f, 0), Vector3.UnitY, 0, new Vector3(4, 0.3f, 4), Color.White);
                DrawModelEx(slab, new Vector3(0, 3.15f, 0), Vector3.UnitY, 0, new Vector3(4, 0.3f, 4), Color.White);
                DrawModelEx(slab, new Vector3(0, 1.5f, -1.85f), Vector3.UnitY, 0, new Vector3(4, 3, 0.3f), Color.White);
                DrawModelEx(slab, new Vector3(-1.85f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 4), Color.White);
                DrawModelEx(slab, new Vector3(1.85f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 4), Color.White);
                DrawModelEx(panel, new Vector3(0, 2.97f, 0), Vector3.UnitY, 0, new Vector3(1.2f, 0.06f, 1.2f), Color.White);
                EndMode3D();
                EndTextureMode();
                ClearBackground(Color.Black);
                DrawTexture(target.Texture, 0, 0, Color.White);
                EndDrawing();
            }
            return Mean(LoadImageFromTexture(target.Texture), 0, 0, 160, 96).X;
        }

        var emitting = Drawn(8, SceneFieldPlan.SettleFrames + 30);
        var after = Enumerable.Range(0, 6).Select(_ => Drawn(0, 1)).ToList();
        emitting.Should().BeGreaterThan(100, "the panel lights its room through indirect light");
        after.FindIndex(level => level < 1).Should().BeInRange(0, 2,
            $"the indirect light goes with the panel, the room reading {string.Join(", ", after.Select(level => $"{level:0.0}"))} the frames after");
        UnloadRenderTexture(target);
        UnloadModel(slab);
        UnloadModel(panel);
    }

    [NeedsVulkanTheory(Skip = SplitHolds.BounceLag)]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void The_Indirect_Light_Of_A_Panel_No_Glow_Light_Carries_Goes_Within_Two_Frames_Of_It(GlobalIllumination quality)
    {
        // The room of the test above twice as wide and deep, its panel 4.4 units across, past the
        // 2.4 a glow light carries at the field's first cell of 0.15, so the split's rays alone
        // carry its light, and their hits take their bounce from the store's own light, which
        // follows it.
        Open();
        SetGlobalIllumination(quality);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var panel = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        panel.Materials[0].Emissive = Color.White;
        var target = LoadRenderTexture(160, 96);
        float Drawn(float glow, int frames)
        {
            panel.Materials[0].EmissiveIntensity = glow;
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                BeginTextureMode(target);
                ClearBackground(Color.Black);
                BeginMode3D(new Camera3D(new Vector3(0, 1.5f, 9), new Vector3(0, 1.2f, 0), Vector3.UnitY, 50));
                DrawModelEx(slab, new Vector3(0, -0.15f, 0), Vector3.UnitY, 0, new Vector3(8, 0.3f, 8), Color.White);
                DrawModelEx(slab, new Vector3(0, 3.15f, 0), Vector3.UnitY, 0, new Vector3(8, 0.3f, 8), Color.White);
                DrawModelEx(slab, new Vector3(0, 1.5f, -3.85f), Vector3.UnitY, 0, new Vector3(8, 3, 0.3f), Color.White);
                DrawModelEx(slab, new Vector3(-3.85f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 8), Color.White);
                DrawModelEx(slab, new Vector3(3.85f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 8), Color.White);
                DrawModelEx(panel, new Vector3(0, 2.97f, 0), Vector3.UnitY, 0, new Vector3(4.4f, 0.06f, 4.4f), Color.White);
                EndMode3D();
                EndTextureMode();
                ClearBackground(Color.Black);
                DrawTexture(target.Texture, 0, 0, Color.White);
                EndDrawing();
            }
            return Mean(LoadImageFromTexture(target.Texture), 0, 0, 160, 96).X;
        }

        GlowLights.Carries(Vector3.One, new SceneFieldPlan.Box(new Vector3(-0.5f), new Vector3(0.5f)), Matrix4x4.CreateScale(4.4f, 0.06f, 4.4f), 0.15f)
            .Should().BeFalse("the panel is wider than a glow light carries");
        var emitting = Drawn(8, SceneFieldPlan.SettleFrames + 30);
        var after = Enumerable.Range(0, 4).Select(_ => Drawn(0, 1)).ToList();
        emitting.Should().BeGreaterThan(80, "the panel lights its room through indirect light");
        // From the second frame after the panel goes dark the room reads under 1, its indirect
        // light gone with the panel's.
        after.Skip(1).Max().Should().BeLessThan(1,
            $"the indirect light goes with the panel, the room reading {string.Join(", ", after.Select(level => $"{level:0.00}"))} the frames after");
        UnloadRenderTexture(target);
        UnloadModel(slab);
        UnloadModel(panel);
    }

    [NeedsSplitTraceTheory]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low)]
    [WholeData(GlobalIllumination.High)]
    public void A_Lamp_Put_Out_In_A_Room_Apart_Leaves_A_Corridor_Lit_By_Indirect_Light_Alone_As_It_Was(GlobalIllumination quality)
    {
        // A lit room with a corridor out of it that turns a corner, the camera down the turned leg,
        // which only indirect light around the corner reaches, and a second lit room apart, whose
        // lamp, bright enough to hold some half of every probe's own light, goes out at frame 0.
        // The corridor keeps its light within 1.5% of the frame before as the far room goes dark.
        // The whole form draws both qualities and the short form Low alone (WholeData), in 145
        // seconds where the whole takes 280.
        Open();
        SetGlobalIllumination(quality);
        CreatePointLight(new Vector3(0, 2.4f, 0), new Color(255, 236, 210), 14, range: 14, castsShadows: true);
        var apart = CreatePointLight(new Vector3(1, 2.4f, -8.5f), new Color(255, 236, 210), 80, range: 14, castsShadows: true);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var wall = new Color(220, 220, 215);
        var shots = new List<string>();
        for (int frame = -SceneFieldPlan.SettleFrames - 40; frame <= 6; frame++)
        {
            if (frame == 0) SetLightColor(apart, Color.Black);
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(new Camera3D(new Vector3(4.5f, 1.4f, 3.5f), new Vector3(4.5f, 1.0f, -3f), Vector3.UnitY, 60));
            // The room, 4 by 4, its wall at +x open from z -0.6 to 0.6, and the floor and ceiling over all.
            DrawModelEx(slab, new Vector3(-1, -0.15f, 0), Vector3.UnitY, 0, new Vector3(15, 0.3f, 9), wall);
            DrawModelEx(slab, new Vector3(-1, 3.15f, 0), Vector3.UnitY, 0, new Vector3(15, 0.3f, 9), wall);
            DrawModelEx(slab, new Vector3(-2.15f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 4.6f), wall);
            DrawModelEx(slab, new Vector3(0, 1.5f, -2.15f), Vector3.UnitY, 0, new Vector3(4.6f, 3, 0.3f), wall);
            DrawModelEx(slab, new Vector3(0, 1.5f, 2.15f), Vector3.UnitY, 0, new Vector3(4.6f, 3, 0.3f), wall);
            DrawModelEx(slab, new Vector3(2.15f, 1.5f, -1.4f), Vector3.UnitY, 0, new Vector3(0.3f, 3, 1.6f), wall);
            DrawModelEx(slab, new Vector3(2.15f, 1.5f, 1.4f), Vector3.UnitY, 0, new Vector3(0.3f, 3, 1.6f), wall);
            // The corridor, 1.2 wide, along x from the opening to x 5, then along +z to z 4.
            DrawModelEx(slab, new Vector3(3.6f, 1.5f, -0.75f), Vector3.UnitY, 0, new Vector3(2.9f, 3, 0.3f), wall);
            DrawModelEx(slab, new Vector3(5.45f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 1.8f), wall);
            DrawModelEx(slab, new Vector3(3.15f, 1.5f, 2.4f), Vector3.UnitY, 0, new Vector3(0.3f, 3, 3.3f), wall);
            DrawModelEx(slab, new Vector3(5.45f, 1.5f, 2.6f), Vector3.UnitY, 0, new Vector3(0.3f, 3, 3.4f), wall);
            DrawModelEx(slab, new Vector3(4.3f, 1.5f, 4.45f), Vector3.UnitY, 0, new Vector3(2.6f, 3, 0.3f), wall);
            // The room apart, closed, 4 by 3, behind the first room's back wall.
            DrawModelEx(slab, new Vector3(1, -0.15f, -8.5f), Vector3.UnitY, 0, new Vector3(4.6f, 0.3f, 3.6f), wall);
            DrawModelEx(slab, new Vector3(1, 3.15f, -8.5f), Vector3.UnitY, 0, new Vector3(4.6f, 0.3f, 3.6f), wall);
            DrawModelEx(slab, new Vector3(-1.15f, 1.5f, -8.5f), Vector3.UnitY, 0, new Vector3(0.3f, 3, 3.6f), wall);
            DrawModelEx(slab, new Vector3(3.15f, 1.5f, -8.5f), Vector3.UnitY, 0, new Vector3(0.3f, 3, 3.6f), wall);
            DrawModelEx(slab, new Vector3(1, 1.5f, -10.15f), Vector3.UnitY, 0, new Vector3(4, 3, 0.3f), wall);
            DrawModelEx(slab, new Vector3(1, 1.5f, -6.85f), Vector3.UnitY, 0, new Vector3(4, 3, 0.3f), wall);
            EndMode3D();
            if (frame >= -1)
            {
                shots.Add(Path.Combine(_folder.Path, $"{_captures++}.png"));
                TakeScreenshot(shots[^1]);
            }
            EndDrawing();
        }
        UnloadModel(slab);
        CloseWindow();
        UseApp(null);

        var reads = shots.Select(path => Mean(LoadImage(path), 0, 0, 160, 96).X).ToList();
        reads[0].Should().BeGreaterThan(40, "the corridor is lit by indirect light around its corner");
        reads.Skip(1).Min().Should().BeGreaterThan(reads[0] * 0.985f,
            $"and keeps it as the far room goes dark, reading {string.Join(", ", reads.Select(level => $"{level:0.0}"))} from the frame before");
    }

    [NeedsVulkanTheory(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low, Skip = SplitHolds.BounceLag)]
    [HeldWithoutRays(SplitHolds.BounceLag, GlobalIllumination.High)]
    public void A_Lamp_Carried_Away_Takes_Its_Indirect_Light_With_It(GlobalIllumination quality)
    {
        // A room split by an inner wall, its lamp carried from one side to the other at frame 0,
        // each frame after against a twin of the room with the lamp on the second side from its
        // first frame, at the same count of frames. The light left where the lamp was, the picture
        // brighter than its twin, is under half of it 4 frames on.
        var twin = CarriedLampFrames(quality, carried: false);
        var carried = CarriedLampFrames(quality, carried: true);
        var left = carried.Zip(twin, (path, at) =>
        {
            var (image, still) = (LoadImage(path), LoadImage(at));
            double sum = 0;
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    var (p, q) = (GetImageColor(image, x, y), GetImageColor(still, x, y));
                    sum += Math.Max(p.R - q.R, 0) + Math.Max(p.G - q.G, 0) + Math.Max(p.B - q.B, 0);
                }
            return sum / (image.Width * image.Height * 3);
        }).ToList();
        left[0].Should().BeGreaterThan(1, "the lamp's light is left behind the frame it is carried");
        left[4].Should().BeLessThan(left[0] * 0.5,
            $"and goes, the light left reading {string.Join(", ", left.Take(13).Select(level => $"{level:0.00}"))} frame by frame and {left[13]:0.00} at frame 90");
    }

    // The room of the lamp carried away drawn from before its field settles to frame 90, its lamp
    // on the first side until frame 0 where it is carried and on the second from the first frame
    // where it is not, the frames 0 to 12 and 90 saved, in that order.
    private List<string> CarriedLampFrames(GlobalIllumination quality, bool carried)
    {
        Open();
        SetGlobalIllumination(quality);
        var second = new Vector3(1.6f, 2.2f, -0.5f);
        var lamp = CreatePointLight(carried ? new Vector3(-1.5f, 2.2f, -0.5f) : second, new Color(255, 230, 200), 8, range: 10, castsShadows: true);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var shots = new List<string>();
        for (int frame = -SceneFieldPlan.SettleFrames - 40; frame <= 90; frame++)
        {
            if (frame == 0 && carried) SetLightPosition(lamp, second);
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(new Camera3D(new Vector3(0, 1.7f, 4.2f), new Vector3(0, 1.1f, -1), Vector3.UnitY, 65));
            DrawModelEx(slab, new Vector3(0, -0.15f, 0), Vector3.UnitY, 0, new Vector3(6, 0.3f, 6), Color.White);
            DrawModelEx(slab, new Vector3(0, 3.15f, 0), Vector3.UnitY, 0, new Vector3(6, 0.3f, 6), Color.White);
            DrawModelEx(slab, new Vector3(0, 1.5f, -2.85f), Vector3.UnitY, 0, new Vector3(6, 3, 0.3f), Color.White);
            DrawModelEx(slab, new Vector3(-2.85f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 6), new Color(200, 60, 40));
            DrawModelEx(slab, new Vector3(2.85f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 6), new Color(60, 160, 200));
            DrawModelEx(slab, new Vector3(0, 1.1f, -1.4f), Vector3.UnitY, 0, new Vector3(0.3f, 2.2f, 2.6f), Color.White);
            EndMode3D();
            if (frame >= 0 && (frame <= 12 || frame == 90))
            {
                shots.Add(Path.Combine(_folder.Path, $"{_captures++}.png"));
                TakeScreenshot(shots[^1]);
            }
            EndDrawing();
        }
        UnloadModel(slab);
        CloseWindow();
        UseApp(null);
        return shots;
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true, Skip = SplitHolds.BounceLag)]
    [Trait("Category", "Render")]
    public void Indirect_Light_Follows_A_Lamp_Brought_Into_The_Room_Within_Two_Frames()
    {
        // The red wall and the block of the test above, the lamp held out of its reach and brought
        // in at frame 30, the camera between the two looking at the block's side facing the wall,
        // which only the wall's light reaches. The side is read each frame from frame 28, and the
        // frames after 30 it takes to come and stay within a tenth of the way from its light before
        // to its light at frame 59 are how far global illumination lags the lamp, a lag that
        // blending a fifth of each frame's light drew out.
        Open();
        SetGlobalIllumination(GlobalIllumination.Low);
        var lamp = CreatePointLight(new Vector3(0.5f, 60, 0.8f), Color.White, 6, range: 10);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var reads = new List<(int Frame, string Path)>();
        for (int frame = 0; frame < 60; frame++)
        {
            if (frame == 30) SetLightPosition(lamp, new Vector3(0.5f, 2.6f, 0.8f));
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(new Camera3D(new Vector3(-1.3f, 0.8f, 0.9f), new Vector3(-0.3f, 0.75f, 0.3f), Vector3.UnitY, 50));
            DrawModelEx(slab, new Vector3(0, -0.15f, 0), Vector3.UnitY, 0, new Vector3(6, 0.3f, 6), Color.White);
            DrawModelEx(slab, new Vector3(-1.6f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 6), new Color(220, 20, 20));
            DrawModelEx(slab, new Vector3(-0.3f, 0.75f, 0.3f), Vector3.UnitY, 30, new Vector3(1, 1.5f, 1), Color.White);
            EndMode3D();
            if (frame >= 28)
            {
                reads.Add((frame, Path.Combine(_folder.Path, $"{_captures++}.png")));
                TakeScreenshot(reads[^1].Path);
            }
            EndDrawing();
        }
        UnloadModel(slab);
        CloseWindow();
        UseApp(null);

        var side = reads.Select(read => (read.Frame, Red: Mean(LoadImage(read.Path), 60, 30, 40, 36).X)).ToList();
        var (before, after) = (side[0].Red, side[^1].Red);
        (after - before).Should().BeGreaterThan(20, $"the lamp brought in lights the wall, whose light reaches the side, {before:0} to {after:0}");
        var lag = side.First(read => read.Frame >= 30 && side.Where(later => later.Frame >= read.Frame)
            .All(later => Math.Abs(later.Red - after) <= 0.1 * (after - before))).Frame - 30;
        lag.Should().BeLessThanOrEqualTo(2, $"global illumination follows the lamp, the side reading {string.Join(", ", side.Select(read => $"{read.Red:0}"))} from frame 28");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void Global_Illumination_Holds_Still_As_The_Camera_Slides()
    {
        // A Cornell box the camera slides through a hundredth of a unit a frame, along x either
        // way, up, ahead and askew, the picture's change from frame to frame with global
        // illumination set against its change with none. One slide's change differs from the next's
        // by as much as global illumination adds, so the change is read over the five. One app
        // draws every slide, each from thirty frames still, since an app opened for each of the
        // fifteen compiles its shaders again at its first frame.
        var slide = Vector3.UnitX;
        Open();
        CreatePointLight(new Vector3(0, 4.2f, 0), new Color(255, 236, 210), 9, range: 12);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        double Change(GlobalIllumination quality)
        {
            SetGlobalIllumination(quality);
            var shots = new List<string>();
            for (int frame = 0; frame < 50; frame++)
            {
                var moved = slide * (frame < 30 ? 0 : (frame - 30) * 0.01f);
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(new Camera3D(new Vector3(0, 2.5f, 8) + moved, new Vector3(0, 2.4f, 0) + moved, Vector3.UnitY, 45));
                DrawModelEx(slab, new Vector3(0, -0.15f, 0), Vector3.UnitY, 0, new Vector3(6, 0.3f, 6), Color.White);
                DrawModelEx(slab, new Vector3(0, 5.15f, 0), Vector3.UnitY, 0, new Vector3(6, 0.3f, 6), Color.White);
                DrawModelEx(slab, new Vector3(0, 2.5f, -3.15f), Vector3.UnitY, 0, new Vector3(6, 5, 0.3f), Color.White);
                DrawModelEx(slab, new Vector3(-3.15f, 2.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 5, 6), new Color(200, 30, 30));
                DrawModelEx(slab, new Vector3(3.15f, 2.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 5, 6), new Color(30, 200, 30));
                DrawModelEx(slab, new Vector3(-1, 1, -0.5f), Vector3.UnitY, 20, new Vector3(1.5f, 2, 1.5f), Color.White);
                EndMode3D();
                if (frame >= 36) shots.Add(Path.Combine(_folder.Path, $"{_captures++}.png"));
                if (frame >= 36) TakeScreenshot(shots[^1]);
                EndDrawing();
            }
            var changes = new List<double>();
            for (int i = 1; i < shots.Count - 2; i++)
            {
                var (a, b) = (LoadImage(shots[i - 1]), LoadImage(shots[i]));
                double sum = 0;
                int n = 0;
                for (int y = 8; y < 88; y++)
                    for (int x = 16; x < 144; x++, n += 3)
                    {
                        var (p, q) = (GetImageColor(a, x, y), GetImageColor(b, x, y));
                        sum += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
                    }
                changes.Add(sum / n);
            }
            return changes.Average();
        }

        // What global illumination adds to the change.
        var adds = new List<double>();
        foreach (var way in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, new Vector3(0.7f, 0.3f, -0.6f) })
        {
            slide = way;
            var still = Change(GlobalIllumination.Off);
            adds.Add(Change(GlobalIllumination.Medium) - still);
        }
        UnloadModel(slab);
        adds.Average().Should().BeLessThan(0.15,
            $"indirect light does not crawl as the camera slides, adding {adds.Average():0.00} levels a frame ({adds.Min():0.00} to {adds.Max():0.00})");
    }

    [NeedsVulkanTheory(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Light_That_Bounces_Settles_By_The_Fifth_Frame_After_A_Walk_Or_A_Turn(bool turn)
    {
        // A room at night, 11 blocks by 6 by 11 inside, white with a red wall and a green one, lit
        // by one emissive block on its floor, global illumination at High through a field of four
        // cascades of a quarter block, the camera walking four blocks ahead over 20 frames or
        // turning a quarter in one, and the picture's change from each frame to the next read
        // after. The light settles by the fifth frame after either, its mean change from one frame
        // to the next under 0.12 levels by then.
        var config = Config.Default.WithWindow("gi test", 320, 180) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(4, 0.25f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var lamp = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        lamp.Materials[0].Emissive = new Color(255, 200, 120);
        lamp.Materials[0].EmissiveIntensity = 4;
        void Box(Vector3 min, Vector3 max, Color color) => DrawModelEx(block, (min + max) / 2, Vector3.UnitY, 0, max - min, color);
        var (white, over, pitch) = (new Color(212, 216, 217), turn ? 1 : 20, -10 * MathF.PI / 180);
        var (eye, yaw) = (new Vector3(16.5f, 6.62f, -11.8f), 0f);
        var shots = new List<string>();
        for (int frame = 0; frame < 40 + over + 6; frame++)
        {
            if (frame >= 40 && frame < 40 + over && turn) yaw += MathF.PI / 2;
            else if (frame >= 40 && frame < 40 + over) eye.Z -= 4f / over;
            var look = new Vector3(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(new Camera3D(eye, eye + look, Vector3.UnitY, 70));
            Box(new Vector3(10, 4, -22), new Vector3(23, 5, -9), white);
            Box(new Vector3(10, 11, -22), new Vector3(23, 12, -9), white);
            Box(new Vector3(10, 5, -22), new Vector3(23, 11, -21), white);
            Box(new Vector3(10, 5, -10), new Vector3(23, 11, -9), white);
            Box(new Vector3(10, 5, -21), new Vector3(11, 11, -10), new Color(170, 35, 35));
            Box(new Vector3(22, 5, -21), new Vector3(23, 11, -10), new Color(75, 140, 40));
            DrawModelEx(lamp, new Vector3(16.5f, 5.5f, -15.5f), Vector3.UnitY, 0, Vector3.One, new Color(230, 190, 110));
            EndMode3D();
            if (frame >= 40 + over - 1)
            {
                shots.Add(Path.Combine(_folder.Path, $"{_captures++}.png"));
                TakeScreenshot(shots[^1]);
            }
            EndDrawing();
        }
        UnloadModel(block);
        UnloadModel(lamp);
        CloseWindow();
        UseApp(null);

        // Each frame's mean change from the one before, in sRGB levels over every pixel's channels.
        var changes = shots.Zip(shots.Skip(1), (a, b) =>
        {
            var (before, after) = (LoadImage(a), LoadImage(b));
            double sum = 0;
            for (int i = 0; i < before.Data.Length; i += 4)
                sum += Math.Abs(before.Data[i] - after.Data[i]) + Math.Abs(before.Data[i + 1] - after.Data[i + 1]) + Math.Abs(before.Data[i + 2] - after.Data[i + 2]);
            return sum / (before.Data.Length / 4 * 3);
        }).ToList();
        changes[4].Should().BeLessThan(0.12,
            $"the light settles by the fifth frame after the {(turn ? "turn" : "walk")}, changing {string.Join(", ", changes.Select(c => $"{c:0.00}"))} levels from the first");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void A_Mesh_Replaced_Beside_A_Lamp_Keeps_Its_Indirect_Light_While_Its_Replacement_Settles()
    {
        // Three walls around a lamp drawn apart, which lights them by indirect light alone, the
        // walls one mesh replaced at frame 60 by one of four, the fourth a block beside the lamp.
        // Taken out of the field at once, with their replacement standing in as a few boxes until
        // it settles, the walls would leave the wall and the floor dark, so they are kept in the
        // field until the replacement settles.
        Open();
        SetGlobalIllumination(GlobalIllumination.Medium);
        SetAmbientLight(Color.Black, 0);
        var cube = GenMeshCube(1, 1, 1);
        GetApp().World.Resource<MeshStore>().TryGetData(cube.Id, out var unit, out var unitIndices).Should().BeTrue();
        ModelMesh Boxes(params (Vector3 At, Vector3 Size)[] boxes) => UploadMesh(
            [.. boxes.SelectMany(b => unit.Select(v => v with { Position = v.Position * b.Size + b.At }))],
            [.. boxes.SelectMany((_, n) => unitIndices.Select(i => i + (uint)(n * unit.Length)))]);
        (Vector3, Vector3)[] walls = [(new Vector3(0, 1.5f, -1.5f), new Vector3(4, 3, 0.5f)), (new Vector3(-2, 1.5f, 0), new Vector3(0.5f, 3, 3)),
            (new Vector3(2, 1.5f, 0), new Vector3(0.5f, 3, 3))];
        var (before, after) = (Boxes(walls), Boxes([.. walls, (new Vector3(-0.9f, 0.5f, -0.6f), Vector3.One)]));
        var floor = GenMeshPlane(8, 8, 1, 1);
        var lamp = GenMeshCube(0.4f, 0.4f, 0.4f);
        var (white, glow) = (new ModelMaterial(Color.White), new ModelMaterial(Color.White) { Emissive = Color.White, EmissiveIntensity = 8 });
        var camera = new Camera3D(new Vector3(0, 2.5f, 4), new Vector3(0, 0.5f, 0), Vector3.UnitY, 50);
        var target = LoadRenderTexture(160, 96);
        var (wallAt, floorAt) = (GetWorldToScreen(new Vector3(0.6f, 1.5f, -1.24f), camera), GetWorldToScreen(new Vector3(0.8f, 0, 0.6f), camera));
        (float Wall, float Floor) Drawn(ModelMesh walls)
        {
            BeginDrawing();
            BeginTextureMode(target);
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawMesh(floor, white, Matrix4x4.Identity);
            DrawMesh(walls, white, Matrix4x4.Identity);
            DrawMesh(lamp, glow, Matrix4x4.CreateTranslation(0, 1, -0.6f));
            EndMode3D();
            EndTextureMode();
            ClearBackground(Color.Black);
            DrawTexture(target.Texture, 0, 0, Color.White);
            EndDrawing();
            var image = LoadImageFromTexture(target.Texture);
            return (Mean(image, (int)wallAt.X - 2, (int)wallAt.Y - 2, 5, 5).X, Mean(image, (int)floorAt.X - 2, (int)floorAt.Y - 2, 5, 5).X);
        }

        for (int frame = 0; frame < 59; frame++) Drawn(before);
        var lit = Drawn(before);
        lit.Wall.Should().BeGreaterThan(60, "the lamp lights the wall through indirect light");
        var edited = Enumerable.Range(0, SceneFieldPlan.SettleFrames + 4).Select(_ => Drawn(after)).ToList();
        foreach (var (wall, ground) in edited)
        {
            wall.Should().BeGreaterThan(lit.Wall * 0.95f, $"the wall keeps its light while the walls' replacement settles, {string.Join(", ", edited.Select(e => $"{e.Wall:0}"))} after {lit.Wall:0}");
            ground.Should().BeGreaterThan(lit.Floor * 0.95f, $"and the floor its, {string.Join(", ", edited.Select(e => $"{e.Floor:0}"))} after {lit.Floor:0}");
        }
        UnloadRenderTexture(target);
        UnloadMesh(before);
        UnloadMesh(after);
        UnloadMesh(floor);
        UnloadMesh(lamp);
        UnloadMesh(cube);
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void A_Room_Sealed_From_The_Sky_Reflects_None_Of_It_Where_An_Open_Floor_Reflects_It()
    {
        // A box sealed on every side and a floor under the open sky beside it, both of stone of
        // roughness 0.9, under a blue sky, looked at along the box's inside wall and across the
        // floor at a grazing angle, where a rough surface reflects most. Weighed by the occlusion
        // alone, the sky's reflection would light the inside of the box though it sees no sky, so
        // it is weighed by the share of the sky the split store lets through along the way each
        // point mirrors.
        Open();
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        var slab = GenMeshCube(1, 1, 1);
        var stone = new ModelMaterial(Color.Gray) { Roughness = 0.9f };
        var target = LoadRenderTexture(160, 96);
        var inside = new Camera3D(new Vector3(-1.6f, 1.2f, 1.6f), new Vector3(1.8f, 1.1f, -1.2f), Vector3.UnitY, 60);
        var open = new Camera3D(new Vector3(8, 1.2f, 3), new Vector3(8, 0, -3), Vector3.UnitY, 60);
        float Read(Camera3D camera, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                BeginTextureMode(target);
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                // The box, four by three by four inside, and the floor beside it.
                foreach (var (at, size) in new[] { (new Vector3(0, -0.25f, 0), new Vector3(5, 0.5f, 5)), (new Vector3(0, 3.25f, 0), new Vector3(5, 0.5f, 5)),
                    (new Vector3(0, 1.5f, -2.25f), new Vector3(5, 3, 0.5f)), (new Vector3(0, 1.5f, 2.25f), new Vector3(5, 3, 0.5f)),
                    (new Vector3(-2.25f, 1.5f, 0), new Vector3(0.5f, 3, 4)), (new Vector3(2.25f, 1.5f, 0), new Vector3(0.5f, 3, 4)),
                    (new Vector3(8, -0.25f, 0), new Vector3(6, 0.5f, 8)) })
                    DrawMesh(slab, stone, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(at));
                EndMode3D();
                EndTextureMode();
                ClearBackground(Color.Black);
                DrawTexture(target.Texture, 0, 0, Color.White);
                EndDrawing();
            }
            return Mean(LoadImageFromTexture(target.Texture), 0, 0, 160, 96).Z;
        }

        var dark = (Inside: Read(inside, SceneFieldPlan.SettleFrames + 30), Open: Read(open, 20));
        SetEnvironmentMap(GenImageColor(64, 32, new Color(60, 120, 255)));
        var sky = (Inside: Read(inside, 30), Open: Read(open, 30));
        sky.Open.Should().BeGreaterThan(dark.Open + 40, "the open floor reflects the sky");
        sky.Inside.Should().BeLessThan(dark.Inside + 3, $"and the sealed room none of it, {sky.Inside:0.0} in blue against {dark.Inside:0.0} with no sky");
        UnloadRenderTexture(target);
        UnloadMesh(slab);
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void A_Sunlit_Room_Reflects_Little_Of_The_Sky_It_Hides_Where_A_Floor_Outside_Reflects_It()
    {
        // A room of polished stone sealed but for an opening in its roof, through which the sun
        // lights a patch of its floor, and a floor of the same stone under the open sky beside it,
        // under a blue sky, each read with the surfaces' reflections on and with them off. The
        // environment's reflection is weighed by the share of the sky the split store lets through
        // along the way each point mirrors, so the room reflects the sky only along the ways that
        // pass out through the opening and reads within a tenth of its light with the reflections
        // off, where weighed by nothing it would reflect the sky off every face and read four
        // fifths brighter. The floor outside sees the whole sky and reflects it.
        Open();
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        SetEnvironmentMap(GenImageColor(64, 32, new Color(60, 120, 255)));
        CreateDirectionalLight(Vector3.Normalize(new Vector3(-0.3f, -1, -0.5f)), Color.White, 2, castsShadows: true);
        var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
        var slab = GenMeshCube(1, 1, 1);
        var stone = new ModelMaterial(Color.Gray) { Roughness = 0.4f };
        var target = LoadRenderTexture(160, 96);
        var inside = new Camera3D(new Vector3(-1.6f, 1.2f, 1.6f), new Vector3(1.8f, 1.1f, -1.2f), Vector3.UnitY, 60);
        var open = new Camera3D(new Vector3(8, 1.2f, 3), new Vector3(8, 0, -3), Vector3.UnitY, 60);
        float Read(Camera3D camera, bool reflects, int frames)
        {
            settings.SpecularOff = !reflects;
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                BeginTextureMode(target);
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                // The room, four by three by four inside with an opening of one and a half by one
                // and a half in its roof, and the floor beside it.
                foreach (var (at, size) in new[] { (new Vector3(0, -0.25f, 0), new Vector3(5, 0.5f, 5)),
                    (new Vector3(0, 3.25f, -1.25f), new Vector3(5, 0.5f, 2.5f)), (new Vector3(0, 3.25f, 2), new Vector3(5, 0.5f, 1)),
                    (new Vector3(-1.25f, 3.25f, 0.75f), new Vector3(2.5f, 0.5f, 1.5f)), (new Vector3(2, 3.25f, 0.75f), new Vector3(1, 0.5f, 1.5f)),
                    (new Vector3(0, 1.5f, -2.25f), new Vector3(5, 3, 0.5f)), (new Vector3(0, 1.5f, 2.25f), new Vector3(5, 3, 0.5f)),
                    (new Vector3(-2.25f, 1.5f, 0), new Vector3(0.5f, 3, 4)), (new Vector3(2.25f, 1.5f, 0), new Vector3(0.5f, 3, 4)),
                    (new Vector3(8, -0.25f, 0), new Vector3(6, 0.5f, 8)) })
                    DrawMesh(slab, stone, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(at));
                EndMode3D();
                EndTextureMode();
                ClearBackground(Color.Black);
                DrawTexture(target.Texture, 0, 0, Color.White);
                EndDrawing();
            }
            var mean = Mean(LoadImageFromTexture(target.Texture), 0, 0, 160, 96);
            return (mean.X + mean.Y + mean.Z) / 3;
        }

        var room = (Off: Read(inside, false, SceneFieldPlan.SettleFrames + 30), On: Read(inside, true, 10));
        var floor = (Off: Read(open, false, 30), On: Read(open, true, 10));
        floor.On.Should().BeGreaterThan(floor.Off + 1, $"the floor outside reflects the sky, {floor.On:0.0} against {floor.Off:0.0} with the reflections off");
        room.On.Should().BeLessThan(room.Off * 1.1f, $"and the room little of it, {room.On:0.0} against {room.Off:0.0} with the reflections off");
        UnloadRenderTexture(target);
        UnloadMesh(slab);
    }
}

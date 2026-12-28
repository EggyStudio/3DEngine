using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// A still view of a room lit by a glow light alone, read for how much its light changes from one
/// frame to the next.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class GlowStillTests : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    // GlowFarFromOriginTests' lantern room at the origin, its lantern the one light, held still in a
    // window of the size given at the quality given, settled and then drawn on for 80 frames more.
    // The mean change of the frame's level in sRGB's 255ths between the last two frames.
    private static double Still(GlobalIllumination quality, int width, int height)
    {
        var config = Config.Default.WithWindow("glow still", width, height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(4, 0.25f);
        SetGlobalIllumination(quality);
        SetAmbientLight(Color.Black, 0);
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        Vector3[] square = [new(5, 0, 0), new(6, 0, 0), new(6, 1, 0), new(5, 1, 0)];
        var lantern = LoadModelFromMesh(UploadMesh(square, [0, 1, 2, 0, 2, 3], null, null));
        lantern.Materials[0].Emissive = new Color(200, 235, 255);
        lantern.Materials[0].EmissiveIntensity = 6;
        var blocks = GlowFarFromOriginTests.Blocks().ToArray();
        var view = new Camera3D(new Vector3(1.5f, 2.6f, 4.3f), new Vector3(8, 2.6f, 0.6f), Vector3.UnitY, 70);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var device = (GraphicsDevice)renderer.Context.Graphics!;
        float[] Frame() => device.ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        float[]? first = null, second = null;
        const int Frames = SceneFieldPlan.SettleFrames + 80;
        for (int frame = 0; frame < Frames; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(view);
            SetSceneFieldCenter(new Vector3(4, 2, 2));
            foreach (var b in blocks) DrawModel(block, b + new Vector3(0.5f), 1, new Color(210, 210, 205));
            DrawModelEx(block, new Vector3(5.5f, 0.5f, -0.51f), Vector3.UnitY, 0, new Vector3(1, 1, 0.98f), new Color(210, 210, 205));
            DrawModel(lantern, Vector3.Zero, 1, Color.White);
            EndMode3D();
            EndDrawing();
            if (frame == Frames - 2) first = Frame();
            if (frame == Frames - 1) second = Frame();
        }
        static float Level(float l) => 255 * Math.Clamp(l <= 0.0031308f ? 12.92f * l : 1.055f * MathF.Pow(l, 1 / 2.4f) - 0.055f, 0, 1);
        var change = Enumerable.Range(0, width * height).Average(i =>
            Enumerable.Range(0, 3).Average(c => Math.Abs(Level(first![i * 4 + c]) - Level(second![i * 4 + c]))));
        UnloadModel(block);
        UnloadModel(lantern);
        CloseWindow();
        UseApp(null);
        return change;
    }

    [NeedsVulkanTheory(SplitAtWindowSize = true)]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void A_Still_View_Holds_Its_Glow_Lights_Light_From_Frame_To_Frame(GlobalIllumination quality)
    {
        // Each window is a strip a few tens of pixels wide, which a device that draws on its CPU
        // draws in the time a test has.
        foreach (var (width, height) in new[] { (48, 720), (48, 1440) })
        {
            var change = Still(quality, width, height);
            change.Should().BeLessThan(0.1, $"at {quality} and {height} rows a still view's light holds from frame to frame");
        }
    }
}

using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The window's frame holds linear light until it is shown. What lies behind a see-through shape
/// keeps the share of its light the shape's alpha leaves, a pixel a bright face half covers holds
/// half its light, and an opaque color comes out as the program gave it, whichever pass drew it.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class LinearFrameTests : IDisposable
{
    private readonly TestFolder _folder = new("engine-linear-");
    private readonly int _validationErrorsBefore = GraphicsDevice.ValidationErrors.Count;

    // A unit of the world to a pixel, the world's middle where the four middle pixels meet.
    private readonly Camera3D _camera = new(new Vector3(0, 0, 10), Vector3.Zero, Vector3.UnitY, 120, CameraProjection.Orthographic);

    private const string ShapeShader = """
        import engine;

        [shader("fragment")]
        float4 fragmentMain(VertexOutput input) : SV_Target
        {
            return input.color;
        }
        """;

    // The color written a channel at a time, with a return before the end.
    private const string ChannelShader = """
        import engine;

        [shader("fragment")]
        void fragmentMain(VertexOutput input, out float4 shown : SV_Target)
        {
            shown.a = input.color.a;
            shown.r = input.color.r;
            shown.b = input.color.b;
            if (input.color.r > 0.5)
            {
                shown.g = input.color.g;
                return;
            }
            shown.g = input.color.g;
        }
        """;

    private const string ModelShader = """
        import modelpass;

        [shader("fragment")]
        float4 fragmentMain(ModelVertexOutput input) : SV_Target
        {
            float4 color = baseColor(input);
            return float4(unlit(color.rgb), color.a);
        }
        """;

    public LinearFrameTests()
    {
        var config = Config.Default.WithWindow("linear frame test", 160, 120) with { Headless = true, Offscreen = true, Samples = 4 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetTonemap(Tonemap.None);
        SetDither(false);
    }

    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
        _folder.Dispose();
    }

    private Image Capture(Action draw)
    {
        var path = Path.Combine(_folder.Path, "frame.png");
        for (int frame = 0; frame < 10 && !File.Exists(path); frame++)
        {
            BeginDrawing();
            draw();
            if (frame == 0) TakeScreenshot(path);
            EndDrawing();
        }
        File.Exists(path).Should().BeTrue("the capture is written once its frame has finished on the GPU");
        GraphicsDevice.ValidationErrors.Skip(_validationErrorsBefore).Should().BeEmpty("the validation layer, where it runs, reports nothing wrong with the frames drawn");
        return LoadImage(path);
    }

    private static float Light(Image image, int x, int y) => SrgbToLinear(GetImageColor(image, x, y).G / 255f);

    // Draws a color over a box of the screen with one of the passes that draw into the scene.
    private static Action<Vector3, Vector3, Color> Drawing(string pass)
    {
        var model = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        if (pass == "model shader") model.Materials[0].Shader = LoadShaderFromMemory(ModelShader, "own.slang");
        model.Materials[0] = model.Materials[0] with { AlphaMode = MaterialAlphaMode.Blend };
        var shader = pass switch
        {
            "shape shader" => LoadShaderFromMemory(ShapeShader, "shape.slang"),
            "channel shader" => LoadShaderFromMemory(ChannelShader, "channel.slang"),
            _ => default,
        };
        return (at, size, color) =>
        {
            if (pass.StartsWith("model", StringComparison.Ordinal)) DrawModelEx(model, at, Vector3.UnitY, 0, size, color);
            else if (pass == "shape") DrawCubeV(at, size, color);
            else
            {
                BeginShaderMode(shader);
                DrawCubeV(at, size, color);
                EndShaderMode();
            }
        };
    }

    [NeedsVulkanTheory]
    [InlineData("model")]
    [InlineData("model shader")]
    [InlineData("shape")]
    [InlineData("shape shader")]
    [InlineData("channel shader")]
    public void A_Pane_Before_A_Bright_Face_Leaves_The_Share_Of_Its_Light_Its_Alpha_Says(string pass)
    {
        // A face three times white under a quarter of the exposure, with a black pane of alpha 0.4
        // over the left half of the view. Blended as encoded, the pane leaves 0.31 of the light.
        SetExposure(0.25f);
        var wall = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        wall.Materials[0] = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 3 };
        var draw = Drawing(pass);
        var image = Capture(() =>
        {
            ClearBackground(Color.Black);
            BeginMode3D(_camera);
            DrawModelEx(wall, new Vector3(0, 0, -4), Vector3.UnitY, 0, new Vector3(200, 200, 1), Color.White);
            draw(new Vector3(-50, 0, 0), new Vector3(100, 200, 1), new Color(0, 0, 0, 102));
            EndMode3D();
        });

        var (behind, past) = (Light(image, 40, 60), Light(image, 120, 60));
        past.Should().BeApproximately(0.75f, 0.01f, "the face shows three times white at a quarter of the exposure");
        (behind / past).Should().BeApproximately(0.6f, 0.01f, $"an alpha of 0.4 leaves 0.6 of the light behind it, {behind} of {past}");
    }

    [NeedsVulkanFact]
    public void A_Pixel_A_Bright_Face_Half_Covers_Holds_Half_Its_Light()
    {
        // The face's edge down the middle of a column of pixels, two of each pixel's four samples
        // on either side of it. Averaged as encoded, such a pixel holds 0.20 of the light.
        SetExposure(0.25f);
        var wall = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        wall.Materials[0] = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 3 };
        var image = Capture(() =>
        {
            ClearBackground(Color.Black);
            BeginMode3D(_camera);
            DrawModelEx(wall, new Vector3(-49.5f, 0, 0), Vector3.UnitY, 0, new Vector3(100, 200, 1), Color.White);
            EndMode3D();
        });

        var (inside, edge, outside) = (Light(image, 79, 60), Light(image, 80, 60), Light(image, 81, 60));
        outside.Should().Be(0, "nothing covers the pixel past the edge");
        (edge / inside).Should().BeApproximately(0.5f, 0.01f, $"half the pixel's samples meet the face, {edge} of {inside}");
    }

    [NeedsVulkanTheory]
    [InlineData("2D")]
    [InlineData("model")]
    [InlineData("model shader")]
    [InlineData("shape")]
    [InlineData("shape shader")]
    [InlineData("channel shader")]
    public void An_Opaque_Color_Comes_Out_As_It_Was_Given(string pass)
    {
        // Every level of each channel, a color to a box of 10 by 7 pixels, over a clear color.
        var draw = pass == "2D" ? null : Drawing(pass);
        static Color Given(int i) => new((byte)i, (byte)(255 - i), (byte)(i * 7));
        var clear = new Color(37, 81, 143);
        var image = Capture(() =>
        {
            ClearBackground(clear);
            for (int i = 0; draw is null && i < 256; i++) DrawRectangle(i % 16 * 10, i / 16 * 7, 10, 7, Given(i));
            BeginMode3D(_camera);
            for (int i = 0; draw is not null && i < 256; i++)
                draw(new Vector3(i % 16 * 10 + 5 - 80, 60 - (i / 16 * 7 + 3.5f), 0), new Vector3(10, 7, 1), Given(i));
            // The scene ends with this shape, so what was drawn before it is drawn into the frame.
            DrawCubeV(new Vector3(75, -57, 0), new Vector3(10, 6, 1), Color.White);
            EndMode3D();
        });

        GetImageColor(image, 20, 116).Should().Be(clear, "the clear color is shown as it was given");
        var off = Enumerable.Range(0, 256).Where(i => GetImageColor(image, i % 16 * 10 + 5, i / 16 * 7 + 3) != Given(i)).ToList();
        off.Should().BeEmpty("each color is shown as it was given, byte for byte");
    }
}

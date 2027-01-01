using FluentAssertions;
using System.Numerics;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>What a surface reflects of the scene around it, which the light gathered at its pixels
/// stands in for, on blocks that stand in the shade before a sunlit floor.</summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class SceneReflectionTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    // The green light of the shaded faces of three blocks, each of a material of its own, by each
    // of the terms asked for. The sun comes from behind them, and nothing else lights the scene.
    private static float[][] Shaded(ModelMaterial[] materials, params string[] terms)
    {
        var config = Config.Default.WithWindow("scene reflection", 192, 96) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(2, 0.25f);
        SetGlobalIllumination(GlobalIllumination.Low);
        CreateDirectionalLight(Vector3.Normalize(new Vector3(0, -1, 0.6f)), Color.White, 2);
        var floor = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        floor.Materials[0] = new ModelMaterial(new Color(200, 200, 200)) { Roughness = 1 };
        var blocks = materials.Select(material =>
        {
            var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            block.Materials[0] = material;
            return block;
        }).ToArray();
        var view = new Camera3D(new Vector3(0, 2.4f, 5), new Vector3(0, 0.6f, 0), Vector3.UnitY, 45);
        void Draw()
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(view);
            SetSceneFieldCenter(Vector3.Zero);
            DrawModelEx(floor, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(14, 1, 14), Color.White);
            for (int i = 0; i < blocks.Length; i++)
                DrawModelEx(blocks[i], new Vector3((i - 1) * 2.2f, 0.75f, -0.5f), Vector3.UnitY, 0, new Vector3(1.6f, 1.5f, 1), Color.White);
            EndMode3D();
            EndDrawing();
        }
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 30; frame++) Draw();
        var read = blocks.Select((_, i) =>
        {
            var at = GetWorldToScreen(new Vector3((i - 1) * 2.2f, 0.75f, 0), view);
            return LightTermsTests.Green((int)at.X, (int)at.Y, Draw, terms);
        }).ToArray();
        foreach (var block in blocks) UnloadModel(block);
        UnloadModel(floor);
        return read;
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void A_Metal_In_The_Shade_Is_Lit_By_What_Lights_A_Plain_Surface_In_Its_Place()
    {
        var white = new Color(230, 230, 230);
        ModelMaterial Metal(float roughness) => new(white) { Metallic = 1, Roughness = roughness };
        var plain = Shaded([new(white) { Roughness = 1 }, new(white) { Roughness = 1 }, new(white) { Roughness = 1 }], "indirect light", "drawn with every term");
        CloseWindow();
        var metal = Shaded([Metal(0.8f), Metal(0.5f), Metal(0.2f)], "the scene around, reflected", "drawn with every term");
        for (int i = 0; i < 3; i++)
            output.WriteLine($"plain gathered {plain[i][0]:0.0000}, drawn {plain[i][1]:0.0000}, metal reflected {metal[i][0]:0.0000}, drawn {metal[i][1]:0.0000}, {metal[i][0] / plain[i][0]:0.000} of it");
        plain.Should().OnlyContain(p => p[0] > 0.02f, "the sunlit floor lights each shaded face");
        // The lobe of a rough metal gives back less than its color says, since the light it throws
        // from one of its slopes onto another is left out of its closed form.
        (metal[0][0] / plain[0][0]).Should().BeInRange(0.35f, 0.75f, "a rough metal gives back over a third of the light gathered in its place");
        (metal[1][0] / plain[1][0]).Should().BeInRange(0.5f, 1.05f, "one between them gives back more");
        (metal[2][0] / plain[2][0]).Should().BeInRange(0.7f, 1.1f, "and a smooth one near all its color leaves");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void A_Smooth_Pane_Takes_Little_Of_The_Gathered_Light_A_Rough_One_Reflects()
    {
        var read = Shaded([new(Color.Black) { Roughness = 0.9f }, new(Color.Black) { Roughness = 0.5f }, new(Color.Black) { Roughness = 0.05f }], "the scene around, reflected");
        output.WriteLine($"rough {read[0][0]:0.00000}, half {read[1][0]:0.00000}, smooth {read[2][0]:0.00000}");
        read[0][0].Should().BeGreaterThan(0.0005f, "a rough black surface reflects a share of the light gathered at it");
        read[1][0].Should().BeInRange(0.3f * read[0][0], read[0][0], "a surface between them takes a part between");
        read[2][0].Should().BeLessThan(0.2f * read[0][0], "a smooth pane reflects one way alone, for which the mean of every way does not stand");
    }
}

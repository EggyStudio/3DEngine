using System.Numerics;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The light a post about a pixel wide takes from a glow light, far before a wall that takes more
/// or less of the light than the post does. Many of the post's pixels lie between the points the
/// light's share is found at, and some have none on the post beside them but the wall's.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class GlowThinTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Size = 96;

    // What a slab beside the view keeps the lamp's light from.
    private enum Shaded { Nothing, Post, Wall }

    [NeedsVulkanTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Thin_Post_In_Shadow_Takes_No_Light_From_The_Lit_Wall_Behind_It(bool traced)
    {
        var (open, shaded) = (Light(Shaded.Nothing, traced), Light(Shaded.Post, traced));
        output.WriteLine($"the post takes {shaded / open:0.0000} of {open:0.0000}");
        open.Should().BeGreaterThan(0.01f, "the lamp lights the post");
        shaded.Should().BeLessThan(0.01f * open, "a slab hides the lamp from the whole of the post");
    }

    [NeedsVulkanTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Thin_Post_A_Lamp_Lights_Keeps_Its_Light_Before_A_Wall_In_Shadow(bool traced)
    {
        var (open, dark) = (Light(Shaded.Nothing, traced), Light(Shaded.Wall, traced));
        output.WriteLine($"the post takes {dark / open:0.0000} of {open:0.0000}");
        (dark / open).Should().BeApproximately(1, 0.05f, "a slab hides the lamp from the wall alone");
    }

    // The glow lights' light summed over the frame, which the post alone gives back, since the
    // wall is black. A pixel at the post is about as wide as the post and as a cell of the field,
    // and the post leans, so along it runs of its pixels lie over a cell from any point on it.
    private static float Light(Shaded shaded, bool traced)
    {
        var config = Config.Default.WithWindow("glow thin", Size, Size) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.1f);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
        (settings.Term, settings.RaysOff) = (2, !traced);
        var cube = GenMeshCube(1, 1, 1);
        var (white, black) = (new ModelMaterial(Color.White) { Roughness = 1 }, new ModelMaterial(Color.Black) { Roughness = 1 });
        var lit = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 60 };
        var camera = new Camera3D(new Vector3(0, 0, 8), Vector3.Zero, Vector3.UnitY, 60);
        void Block(ModelMaterial of, Vector3 low, Vector3 high) => DrawMesh(cube, of, Matrix4x4.CreateScale(high - low) * Matrix4x4.CreateTranslation((low + high) / 2));
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 4; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            SetSceneFieldCenter(Vector3.Zero);
            Block(lit, new Vector3(-4.2f, -0.2f, 2.8f), new Vector3(-3.8f, 0.2f, 3.2f));
            Block(black, new Vector3(-9, -9, -5), new Vector3(9, 9, -4));
            DrawMesh(cube, white, Matrix4x4.CreateScale(0.1f, 4, 0.1f) * Matrix4x4.CreateRotationZ(0.17f));
            if (shaded == Shaded.Post) Block(black, new Vector3(-1.7f, -3, 0.2f), new Vector3(-1.3f, 3, 2.2f));
            if (shaded == Shaded.Wall) Block(black, new Vector3(-1.7f, -3.5f, -3.8f), new Vector3(-1.3f, 3.5f, 0));
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var rgba = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        var sum = 0f;
        for (int i = 1; i < rgba.Length; i += 4) sum += rgba[i];
        UnloadMesh(cube);
        CloseWindow();
        UseApp(null);
        return sum;
    }
}

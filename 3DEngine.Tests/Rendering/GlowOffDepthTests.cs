using System.Numerics;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The light a glow light sends a surface the view's depth leaves out or holds in part, one that
/// casts no shadow or is seen through, in front of a wall a ledge hides from the light.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class GlowOffDepthTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Size = 96;

    // The surface's half width and how far it stands before the wall, near enough for the eye's
    // distance that a point of the wall passes for one of the surface's plane.
    private const float Half = 0.3f, Before = 0.4f;

    // What stands in the view, the surface with the wall and its ledge behind it, the surface
    // alone or the wall alone.
    private enum Stands { Both, Surface, Wall }

    [NeedsVulkanFact]
    public void A_Pane_Seen_Through_Takes_Its_Own_Share_Of_A_Lamp_Before_A_Wall_In_Shadow() =>
        TakesItsOwn(new ModelMaterial(new Color(255, 255, 255, 100)) { Roughness = 1 });

    [NeedsVulkanFact]
    public void A_Block_That_Casts_No_Shadow_Takes_Its_Own_Share_Of_A_Lamp_Before_A_Wall_In_Shadow() =>
        TakesItsOwn(new ModelMaterial(Color.White) { Roughness = 1, AlphaMode = MaterialAlphaMode.Opaque, CastsShadows = false });

    // Each pixel of the surface takes the lamp's light it takes with nothing behind it, within a
    // tenth, where the wall the depth holds there takes under a fiftieth of that. It is read at
    // High, whose points find the wall's share by the device's rays where it traces them and by
    // marching the field where it does not.
    private void TakesItsOwn(ModelMaterial material)
    {
        var alone = Light(material, Stands.Surface);
        var both = Light(material, Stands.Both);
        var wall = Light(material, Stands.Wall);
        var mean = alone.Average();
        var shares = both.Zip(alone, (b, a) => b / a).ToArray();
        output.WriteLine($"alone {alone.Min():0.00000} to {alone.Max():0.00000}, before the wall {shares.Min():0.0000} to {shares.Max():0.0000} of it, "
            + $"the wall {wall.Max() / mean:0.0000}");
        mean.Should().BeGreaterThan(0.001f, "the lamp lights the surface");
        wall.Max().Should().BeLessThan(0.02f * mean, "the ledge hides the wall behind the surface from the lamp");
        shares.Should().OnlyContain(share => share > 0.9f && share < 1.1f, "a surface the depth does not hold takes none of what the wall behind it takes");
    }

    // The glow lights' light alone at each pixel well inside the surface, a lamp over it and a
    // ledge on the wall between the lamp and the wall behind the surface.
    private static float[] Light(ModelMaterial material, Stands stands)
    {
        var config = Config.Default.WithWindow("glow off depth", Size, Size) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.1f);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        GetApp().World.Resource<GlobalIlluminationSettings>().Term = 2;
        var cube = GenMeshCube(1, 1, 1);
        var (gray, lit) = (new ModelMaterial(Color.White) { Roughness = 1 }, new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 60 });
        var camera = new Camera3D(new Vector3(0, 0, 20), Vector3.Zero, Vector3.UnitY, 8);
        void Block(ModelMaterial of, Vector3 low, Vector3 high) => DrawMesh(cube, of, Matrix4x4.CreateScale(high - low) * Matrix4x4.CreateTranslation((low + high) / 2));
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 4; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            SetSceneFieldCenter(Vector3.Zero);
            Block(lit, new Vector3(-0.1f, 2.9f, 0.5f), new Vector3(0.1f, 3.1f, 0.7f));
            if (stands != Stands.Surface)
            {
                Block(gray, new Vector3(-3, -3, -1), new Vector3(3, 4, 0));
                Block(gray, new Vector3(-3, 0.4f, 0), new Vector3(3, 0.55f, 0.2f));
            }
            if (stands != Stands.Wall) Block(material, new Vector3(-Half, -Half, Before - 0.02f), new Vector3(Half, Half, Before));
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var rgba = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        var (low, high) = (GetWorldToScreen(new Vector3(-Half, Half, Before), camera), GetWorldToScreen(new Vector3(Half, -Half, Before), camera));
        var light = new List<float>();
        for (int y = (int)low.Y + 3; y < (int)high.Y - 2; y++)
            for (int x = (int)low.X + 3; x < (int)high.X - 2; x++)
                light.Add(rgba[(y * Size + x) * 4 + 1]);
        UnloadMesh(cube);
        CloseWindow();
        UseApp(null);
        return [.. light];
    }
}

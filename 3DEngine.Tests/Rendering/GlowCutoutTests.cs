using System.Numerics;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The light a wall takes from a glow light past a card its texture's alpha cuts out, as leaves
/// painted on cards are, against the light it takes with no card.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class GlowCutoutTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Size = 96;

    // The texture's left half stands in one column of four and its right half in three of four,
    // the others at an alpha of 100. The card shows the texture from left to right, so what
    // stands of it is a half of the whole, a quarter of the left half and three quarters of the
    // right one, and all of it where the cutoff lies under the others' alpha. Every ray to the
    // lamp crosses the card, and the rays' levels lie a sixteenth apart, so four, eight and
    // twelve of sixteen pass it. A ray to a near place of the lamp counts more than one to a far
    // place, so the share may stray by up to half the way from one level to the next.
    [NeedsRayQueryTheory]
    [InlineData(0f, 1f, 0.5f, 0.5f)]
    [InlineData(0f, 0.5f, 0.5f, 0.75f)]
    [InlineData(0.5f, 1f, 0.5f, 0.25f)]
    [InlineData(0f, 1f, 0.3f, 0f)]
    public void A_Card_Lets_A_Lamps_Light_Through_By_The_Part_Of_It_Cut_Away(float left, float right, float cutoff, float cut)
    {
        var open = Light(null);
        var behind = Light((left, right, cutoff));
        var shares = behind.Zip(open, (b, o) => b / o).ToArray();
        output.WriteLine($"the wall takes {shares.Min():0.0000} to {shares.Max():0.0000} of {open.Min():0.00000} to {open.Max():0.00000}");
        open.Min().Should().BeGreaterThan(0.001f, "the lamp lights the wall");
        shares.Should().OnlyContain(share => MathF.Abs(share - cut) < 1 / 32f, "the card's part cut away lets the light through");
    }

    // The glow lights' light alone over the middle of a wall seen from the front, a lamp over it
    // and the card, where there is one, lying flat between the two.
    private static float[] Light((float Left, float Right, float Cutoff)? card)
    {
        var config = Config.Default.WithWindow("glow cutout", Size, Size) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.1f);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        GetApp().World.Resource<GlobalIlluminationSettings>().Term = 2;
        var cube = GenMeshCube(1, 1, 1);
        var (white, lit) = (new ModelMaterial(Color.White) { Roughness = 1 }, new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 60 });
        var (left, right, cutoff) = card ?? default;
        var flat = UploadMesh([new(new(-3, 1.5f, 0.01f), Vector3.UnitY, new(left, 0)), new(new(3, 1.5f, 0.01f), Vector3.UnitY, new(right, 0)),
            new(new(3, 1.5f, 2), Vector3.UnitY, new(right, 1)), new(new(-3, 1.5f, 2), Vector3.UnitY, new(left, 1))], [0, 2, 1, 0, 3, 2]);
        var texture = LoadTextureFromImage(new Image(Columns(), 64, 64));
        var painted = new ModelMaterial(Color.White, texture) { Roughness = 1, AlphaMode = MaterialAlphaMode.Mask, AlphaCutoff = cutoff };
        var camera = new Camera3D(new Vector3(0, 0, 20), Vector3.Zero, Vector3.UnitY, 8);
        void Block(ModelMaterial of, Vector3 low, Vector3 high) => DrawMesh(cube, of, Matrix4x4.CreateScale(high - low) * Matrix4x4.CreateTranslation((low + high) / 2));
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 4; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            SetSceneFieldCenter(Vector3.Zero);
            Block(lit, new Vector3(-0.1f, 2.9f, 0.5f), new Vector3(0.1f, 3.1f, 0.7f));
            Block(white, new Vector3(-3, -3, -1), new Vector3(3, 4, 0));
            if (card is not null) DrawMesh(flat, painted, Matrix4x4.Identity);
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var rgba = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        var light = new List<float>();
        for (int y = Size / 3; y < 2 * Size / 3; y++)
            for (int x = Size / 3; x < 2 * Size / 3; x++)
                light.Add(rgba[(y * Size + x) * 4 + 1]);
        UnloadMesh(cube);
        UnloadMesh(flat);
        UnloadTexture(texture);
        CloseWindow();
        UseApp(null);
        return [.. light];
    }

    private static byte[] Columns()
    {
        var pixels = new byte[64 * 64 * 4];
        Array.Fill(pixels, (byte)255);
        for (int i = 0; i < 64 * 64; i++)
            if (i % 4 >= (i % 64 < 32 ? 1 : 3)) pixels[i * 4 + 3] = 100;
        return pixels;
    }
}

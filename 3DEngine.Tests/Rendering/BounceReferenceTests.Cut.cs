using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The reference passing a masked copy where its texture's alpha is below its material's cutoff.
public sealed partial class BounceReferenceTests
{
    [NeedsRayQueryFact]
    public void A_Hole_Cut_In_A_Card_By_Its_Alpha_Lets_The_References_Rays_Through()
    {
        // A card with a square hole in its picture stands two units before a wall under a sun from
        // the left, so its shadow lies on the wall to its right, past the card as the camera sees
        // it. Taken as solid, the card hid the wall behind its hole and kept the sun off the wall
        // where the hole's light falls. Cut as the model pass cuts it, both read what the wall
        // reads with no card, and the card beside its hole and its shadow about the spot what they
        // read with a card that is not cut.
        Start();
        CreateDirectionalLight(Vector3.Normalize(new Vector3(1.25f, 0, -1)), Color.White, 1, castsShadows: true);
        var picture = GenImageColor(64, 64, new Color(200, 60, 40));
        for (int y = 16; y < 48; y++)
            for (int x = 16; x < 48; x++)
                ImageDrawPixel(ref picture, x, y, new Color(0, 0, 0, 0));
        var holed = LoadTextureFromImage(picture);
        var wall = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        wall.Materials[0] = new ModelMaterial(new Color(200, 200, 200)) { Roughness = 1 };
        var card = LoadModelFromMesh(GenMeshPlane(2, 2, 1, 1));
        var camera = new Camera3D(new Vector3(0, 0, 7), Vector3.Zero, Vector3.UnitY, 45);
        float[] Traced(string name, MaterialAlphaMode? mode)
        {
            if (mode is { } given) card.Materials[0] = new ModelMaterial(Color.White, holed) { Roughness = 1, AlphaMode = given, AlphaCutoff = 0.5f, DoubleSided = true };
            return Reference(name, 0, camera, () =>
            {
                DrawModelEx(wall, new Vector3(0, 0, -1.1f), Vector3.UnitY, 0, new Vector3(8, 6, 0.2f), Color.White);
                if (mode is not null) DrawModelEx(card, new Vector3(-1.2f, 0, 1), Vector3.UnitX, 90, Vector3.One, Color.White);
            });
        }
        var (open, solid, cut) = (Traced("open", null), Traced("solid", MaterialAlphaMode.Opaque), Traced("cut", MaterialAlphaMode.Mask));

        // The green of a block of pixels about a point of the world.
        float Block(float[] light, float x, float y, float z)
        {
            var at = GetWorldToScreenEx(new Vector3(x, y, z), camera, 160, 120);
            var sum = 0f;
            for (int j = -2; j <= 2; j++)
                for (int i = -2; i <= 2; i++)
                    sum += light[(((int)at.Y + j) * 160 + (int)at.X + i) * 3 + 1];
            return sum / 25;
        }
        var (hole, beside, spot, shadow) = (new Vector3(-1.2f, 0, 1), new Vector3(-1.95f, 0, 1), new Vector3(1.3f, 0, -1), new Vector3(2.05f, 0, -1));
        float Of(float[] light, Vector3 p) => Block(light, p.X, p.Y, p.Z);
        Of(solid, hole).Should().BeLessThan(0.5f * Of(open, hole), "a card not cut hides the wall behind it");
        Of(solid, spot).Should().BeLessThan(0.01f * Of(open, spot), "and keeps the sun off it");
        Of(cut, hole).Should().BeApproximately(Of(open, hole), 0.001f, "the eye's rays pass the hole to the wall");
        Of(cut, spot).Should().BeApproximately(Of(open, spot), 0.001f, "the sun's rays pass it too");
        Of(cut, beside).Should().BeApproximately(Of(solid, beside), 0.001f, "the card beside its hole is met");
        Of(cut, beside).Should().BeLessThan(0.5f * Of(open, beside), "and hides the wall");
        Of(cut, shadow).Should().BeApproximately(Of(solid, shadow), 0.001f, "and its shadow lies about the spot");
        UnloadModel(card);
        UnloadModel(wall);
        UnloadTexture(holed);
    }

    [NeedsRayQueryTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Sheet_Cut_Away_Whole_Leaves_The_References_Bounced_Light_As_It_Is_Without_It(bool through)
    {
        // A sheet whose picture is clear everywhere lies over a floor through the middle of a
        // block, under a lamp and a sky. Every path, whatever faces it meets and however many,
        // brings back what it does with no sheet drawn. Taken as solid, the sheet kept the lamp and
        // the sky off the floor. A block that lets light through has the paths' rays ask which
        // faces they leave it by and how deep they run in it, which the sheet inside it changes
        // nothing of either.
        Start();
        SetAmbientLight(Color.White, 0.5f);
        CreatePointLight(new Vector3(1.5f, 2.5f, 1.5f), new Color(255, 230, 200), 3, range: 10, castsShadows: true);
        var clear = LoadTextureFromImage(GenImageColor(16, 16, new Color(200, 60, 40, 0)));
        var floor = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        floor.Materials[0] = new ModelMaterial(new Color(200, 200, 200)) { Roughness = 1 };
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        block.Materials[0] = new ModelMaterial(new Color(80, 160, 80)) { Roughness = 1, LightThrough = through ? 0.5f : 0 };
        var sheet = LoadModelFromMesh(GenMeshPlane(3, 3, 1, 1));
        sheet.Materials[0] = new ModelMaterial(Color.White, clear) { Roughness = 1, AlphaMode = MaterialAlphaMode.Mask, AlphaCutoff = 0.5f, DoubleSided = true };
        float[] Traced(string name, bool sheeted) => Reference(name, 4, new Camera3D(new Vector3(0, 3, 4), Vector3.Zero, Vector3.UnitY, 45), () =>
        {
            DrawModelEx(floor, new Vector3(0, -0.1f, 0), Vector3.UnitY, 0, new Vector3(4, 0.2f, 4), Color.White);
            DrawModelEx(block, new Vector3(0, 0.75f, 0), Vector3.UnitY, 0, Vector3.One, Color.White);
            if (sheeted) DrawModelEx(sheet, new Vector3(0, 0.75f, 0), Vector3.UnitY, 0, Vector3.One, Color.White);
        });
        var (without, with) = (Traced("without", false), Traced("with", true));
        without.Average().Should().BeGreaterThan(0.05f, "the lamp and the sky light the floor");
        var most = without.Zip(with, (a, b) => Math.Abs(a - b)).Max();
        most.Should().BeLessThan(0.001f, $"each pixel's paths go as they do with no sheet, {most} apart at the most");
        UnloadModel(sheet);
        UnloadModel(block);
        UnloadModel(floor);
        UnloadTexture(clear);
    }

    private static void Start()
    {
        var config = Config.Default.WithWindow("bounce reference test", 160, 120) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(2, 0.25f, 1);
        SetGlobalIllumination(GlobalIllumination.High);
        SetTonemap(Tonemap.None);
    }

    // The light a reference of 64 paths a pixel holds of what draw draws, each path bouncing as
    // many times as given at most.
    private float[] Reference(string name, int bounces, Camera3D camera, Action draw)
    {
        for (int frame = 0; frame < 12; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            draw();
            EndMode3D();
            EndDrawing();
        }
        var path = Path.Combine(_folder.Path, name + ".png");
        BounceReference.Trace(GetApp().World, path, 64, bounces).Should().StartWith("traced");
        return BounceReference.ReadPfm(path + ".pfm").Light;
    }
}

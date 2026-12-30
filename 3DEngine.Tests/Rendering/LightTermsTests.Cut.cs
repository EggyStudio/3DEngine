using System.Globalization;
using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The gathered light on a card cut out by its alpha, which the screen's occlusion leaves whole.
public sealed partial class LightTermsTests
{
    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void A_Card_Cut_By_Its_Alpha_Takes_The_Gathered_Light_Whole_Where_A_Solid_One_Is_Darkened()
    {
        // A card with a hole in its picture stands on a floor before a wall under a sky, read at
        // its foot, where the floor closes it off, and on the floor before the foot. Drawn solid,
        // its foot takes less of the gathered light with the occlusion on than with it off. Cut by
        // its alpha it takes the same light either way, and the floor before it is darkened still.
        var config = Config.Default.WithWindow("light on a cut card", 160, 90) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(2, 0.25f);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(new Color(220, 230, 255), 1);
        var picture = GenImageColor(64, 64, Color.White);
        for (int y = 16; y < 32; y++)
            for (int x = 24; x < 40; x++)
                ImageDrawPixel(ref picture, x, y, new Color(0, 0, 0, 0));
        var holed = LoadTextureFromImage(picture);
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var card = LoadModelFromMesh(GenMeshPlane(2, 2, 1, 1));
        var view = new Camera3D(new Vector3(0, 0.8f, 2.6f), new Vector3(0, 0.4f, 0), Vector3.UnitY, 60);
        void Draw()
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(view);
            SetSceneFieldCenter(Vector3.Zero);
            DrawModelEx(block, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(8, 1, 8), new Color(200, 200, 200));
            DrawModelEx(block, new Vector3(0, 1.5f, -1.5f), Vector3.UnitY, 0, new Vector3(8, 3, 1), new Color(200, 200, 200));
            DrawModelEx(card, new Vector3(0, 1, 0), Vector3.UnitX, 90, Vector3.One, Color.White);
            EndMode3D();
            EndDrawing();
        }
        // The green of the gathered light a point of the world takes.
        float Gathered(Vector3 point)
        {
            var at = GetWorldToScreenEx(point, view, 160, 90);
            var line = Line().Matches(Terms((int)at.X, (int)at.Y, Draw)).Single(m => m.Groups["what"].Value.EndsWith("indirect light"));
            return float.Parse(line.Groups["g"].Value, CultureInfo.InvariantCulture);
        }
        var settled = false;
        (float Foot, float Floor) Read(MaterialAlphaMode mode, float occlusion)
        {
            card.Materials[0] = new ModelMaterial(Color.White, holed) { Roughness = 1, AlphaMode = mode, AlphaCutoff = 0.5f, DoubleSided = true };
            SetAmbientOcclusion(occlusion, 0.5f);
            // The field settles on the first frames alone, and the occlusion's history on fewer.
            for (int frame = 0; frame < (settled ? 24 : SceneFieldPlan.SettleFrames + 20); frame++) Draw();
            settled = true;
            return (Gathered(new Vector3(0, 0.1f, 0)), Gathered(new Vector3(0, 0, 0.1f)));
        }
        var (solid, solidClosed) = (Read(MaterialAlphaMode.Opaque, 0), Read(MaterialAlphaMode.Opaque, 1));
        var (cut, cutClosed) = (Read(MaterialAlphaMode.Mask, 0), Read(MaterialAlphaMode.Mask, 1));
        var read = $"solid {solid} and {solidClosed}, cut {cut} and {cutClosed}";
        solid.Foot.Should().BeGreaterThan(0.05f, $"the card's foot takes the sky's light, {read}");
        solidClosed.Foot.Should().BeLessThan(0.9f * solid.Foot, $"the occlusion darkens a solid card's foot, {read}");
        cutClosed.Foot.Should().BeApproximately(cut.Foot, 0.02f * cut.Foot, $"a cut card's foot takes its light whole, {read}");
        cutClosed.Floor.Should().BeLessThan(0.9f * cut.Floor, $"the floor before a cut card is darkened, {read}");
        UnloadModel(card);
        UnloadModel(block);
        UnloadTexture(holed);
    }
}

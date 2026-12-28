using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// A closed room of glossy walls, the gloss of what the rays meet.
public sealed partial class GlobalIlluminationTests
{
    [NeedsRayQueryFact(Skip = SplitHolds.OverTheGrid)]
    [Trait("Category", "Render")]
    public void A_Closed_Room_Of_Smooth_White_Walls_Under_A_Lamp_Holds_Its_Light_Steady()
    {
        // A closed room whose walls are a white of 250 and nearly smooth, a lamp inside, its back
        // wall read in linear light once the light has settled and again 300 frames later. A split
        // ray's hit sends on its gloss's share and its diffuse share of what the gloss leaves
        // (reflectedShare in gi_split.slang), no more than reaches it, so the wall reads the same
        // both times. With the whole diffuse share beside the gloss's, a wall met at a grazing way
        // sent on nearly twice what reached it, and the light past the first bounce, which comes
        // back to the store each frame, grew without end. The bound on the wall's light is 15% over
        // the light this test measured on it.
        Open();
        SetSceneField(3, 0.25f, 2);
        SetSceneFieldCenter(new Vector3(0, 1.5f, 0));
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        CreatePointLight(new Vector3(0, 2.4f, 0), Color.White, 3, range: 12);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        slab.Materials[0] = new ModelMaterial(new Color(250, 250, 250)) { Roughness = 0.05f };
        var camera = new Camera3D(new Vector3(0, 1.5f, 1.6f), new Vector3(0, 1.4f, -2), Vector3.UnitY, 70);
        void Box(float x0, float x1, float y0, float y1, float z0, float z1) =>
            DrawModelEx(slab, new Vector3(x0 + x1, y0 + y1, z0 + z1) / 2, Vector3.UnitY, 0, new Vector3(x1 - x0, y1 - y0, z1 - z0), Color.White);
        float Wall(int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                Box(-2.3f, 2.3f, -0.3f, 0, -2.3f, 2.3f);
                Box(-2.3f, 2.3f, 3, 3.3f, -2.3f, 2.3f);
                Box(-2.3f, -2, 0, 3, -2.3f, 2.3f);
                Box(2, 2.3f, 0, 3, -2.3f, 2.3f);
                Box(-2, 2, 0, 3, -2.3f, -2);
                Box(-2, 2, 0, 3, 2, 2.3f);
                EndMode3D();
                EndDrawing();
            }
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
            var (width, sum, count) = ((int)GetScreenWidth(), 0.0, 0);
            for (int y = 40; y < 80; y++)
                for (int x = width / 2 - 30; x < width / 2 + 30; x++)
                {
                    var i = (y * width + x) * 4;
                    sum += 0.2126 * light[i] + 0.7152 * light[i + 1] + 0.0722 * light[i + 2];
                    count++;
                }
            return (float)(sum / count);
        }
        var settled = Wall(SceneFieldPlan.SettleFrames + 300);
        var later = Wall(300);
        float.IsFinite(later).Should().BeTrue("the wall's light stays a number");
        (later / settled).Should().BeInRange(0.99f, 1.01f, $"the wall reads {settled:0.0000} and 300 frames later {later:0.0000}");
        later.Should().BeLessThan(13.4f, "the walls send on no more of the lamp's light than reaches them");
        UnloadModel(slab);
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void A_Lamp_Placed_Neither_Brings_The_Sky_Into_A_Sealed_Hall_Nor_Takes_It_From_An_Open_Floor()
    {
        // A hall sealed on every side with three pillars along it, and a floor of its length under
        // the open sky beside it, both of polished stone under a blue sky, and a red lamp placed
        // over each in turn. The lamp lets go the ways of the split store whose rays may cross it,
        // and down the hall, where a probe has few points of the picture to send its rays, some
        // ways are left for frames with no probe telling how much of the sky a point sees along
        // them. Read as all of the sky, the hall would flash with it, and read as none, the floor
        // would lose its reflection there. The hall holds no blue but the sky's, and is read from
        // the second frame, a probe the lamp left without a ray facing the mirror telling nothing
        // in the first. The scene's field holds the whole hall, a ray that marches the field and
        // leaves it reading the sky.
        Open();
        SetSceneField(4, 0.25f);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        SetEnvironmentMap(GenImageColor(64, 32, new Color(0, 0, 255)));
        var slab = GenMeshCube(1, 1, 1);
        var stone = new ModelMaterial(Color.Gray) { Roughness = 0.4f };
        var red = new ModelMaterial(Color.Black) { Emissive = new Color(255, 0, 0), EmissiveIntensity = 4 };
        var target = LoadRenderTexture(160, 96);
        void Draw(Camera3D camera, Vector3? lamp, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                BeginDrawing();
                BeginTextureMode(target);
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                // The hall, four by three by sixteen inside, its pillars, and the floor beside it.
                foreach (var (at, size) in new[] { (new Vector3(0, -0.25f, -6), new Vector3(5, 0.5f, 17)), (new Vector3(0, 3.25f, -6), new Vector3(5, 0.5f, 17)),
                    (new Vector3(-2.25f, 1.5f, -6), new Vector3(0.5f, 3, 16)), (new Vector3(2.25f, 1.5f, -6), new Vector3(0.5f, 3, 16)),
                    (new Vector3(0, 1.5f, 2.25f), new Vector3(5, 3, 0.5f)), (new Vector3(0, 1.5f, -14.25f), new Vector3(5, 3, 0.5f)),
                    (new Vector3(1.6f, 1.5f, -2), new Vector3(0.4f, 3, 0.4f)), (new Vector3(-1.6f, 1.5f, -6), new Vector3(0.4f, 3, 0.4f)),
                    (new Vector3(1.6f, 1.5f, -10), new Vector3(0.4f, 3, 0.4f)), (new Vector3(8, -0.25f, -6), new Vector3(5, 0.5f, 17)) })
                    DrawMesh(slab, stone, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(at));
                if (lamp is { } place)
                    DrawMesh(slab, red, Matrix4x4.CreateScale(0.3f) * Matrix4x4.CreateTranslation(place));
                EndMode3D();
                EndTextureMode();
                ClearBackground(Color.Black);
                DrawTexture(target.Texture, 0, 0, Color.White);
                EndDrawing();
            }
        }

        // How far the blue of any square of 8 pixels stands over its settled blue and how far
        // under it, for each frame after the lamp came.
        (float Over, float Under)[] Place(float x)
        {
            var camera = new Camera3D(new Vector3(x - 1.2f, 1.6f, 1.5f), new Vector3(x + 0.3f, 1, -8), Vector3.UnitY, 60);
            var lamp = new Vector3(x + 0.6f, 1.5f, -0.6f);
            float[] Blue()
            {
                Draw(camera, lamp, 1);
                var image = LoadImageFromTexture(target.Texture);
                return [.. Enumerable.Range(0, 240).Select(i => Mean(image, i % 20 * 8, i / 20 * 8, 8, 8).Z)];
            }

            Draw(camera, null, SceneFieldPlan.SettleFrames + 30);
            var after = Enumerable.Range(0, 10).Select(_ => Blue()).ToArray();
            Draw(camera, lamp, 80);
            var settled = Blue();
            return [.. after.Select(blue => (blue.Zip(settled, (b, s) => b - s).Max(), blue.Zip(settled, (b, s) => s - b).Max()))];
        }

        var hall = Place(0);
        var floor = Place(8);
        output.WriteLine($"HALL over {string.Join(" ", hall.Select(f => $"{f.Over:0.0}"))} | FLOOR under {string.Join(" ", floor.Select(f => $"{f.Under:0.0}"))} over {string.Join(" ", floor.Select(f => $"{f.Over:0.0}"))}");
        hall.Skip(1).Max(f => f.Over).Should().BeLessThan(4, $"the sealed hall reflects none of the sky after the lamp came, {string.Join(", ", hall.Select(f => $"{f.Over:0}"))} over its settled blue");
        floor.Max(f => f.Under).Should().BeLessThan(30, $"and the open floor goes on reflecting it, {string.Join(", ", floor.Select(f => $"{f.Under:0}"))} under its settled blue");
        UnloadRenderTexture(target);
        UnloadMesh(slab);
    }
}

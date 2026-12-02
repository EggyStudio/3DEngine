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
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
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
}

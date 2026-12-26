using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The top level of the window's copies as the device's rays meet them, kept while none changes.
public sealed partial class GlobalIlluminationTests
{
    [NeedsRayQueryFact(OnTheCpu = true)]
    [Trait("Category", "Render")]
    public void The_Ray_Scenes_Top_Level_Is_Built_Again_The_Frame_A_Copy_Moves_Comes_Or_Goes_And_Kept_While_None_Does()
    {
        // The top level is kept while its copies' records are those its last build read, which
        // spares global illumination a build each frame. Kept past a copy's move, coming or going,
        // it would hold a wall where none stands, which the split's rays would meet, and leave out
        // one that does.
        var config = Config.Default.WithWindow("gi test", 160, 96) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(1, 0.15f, 1);
        SetAmbientLight(Color.White, 0.3f);
        CreateDirectionalLight(Vector3.Normalize(new Vector3(0.2f, -1, 0.3f)), Color.White, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        var wall = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var blocks = new List<Vector3> { new(0, 1.2f, 25) };
        void Draw()
        {
            DrawModelEx(wall, new Vector3(0, 1.2f, -1.5f), Vector3.UnitY, 0, new Vector3(4, 3, 0.2f), Color.White);
            foreach (var at in blocks)
                DrawModelEx(block, at, Vector3.UnitY, 0, new Vector3(8, 8, 1), new Color(30, 200, 40));
        }
        var camera = new Camera3D(new Vector3(0, 1.5f, 4.5f), new Vector3(0, 1.2f, 0), Vector3.UnitY, 50);
        void Frames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                Draw();
                EndMode3D();
                EndDrawing();
            }
        }

        Frames(20);
        var rays = GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<GlobalIlluminationRenderer>()?.Rays;
        rays.Should().NotBeNull("High traces the device's rays here");
        var settled = rays!.TopBuilds;
        // The whole form holds the room still for 580 frames and the short form for 80 (WholeForm),
        // past the count of frames after which a mesh no copy places is given back, in under two
        // minutes where the whole takes seven and a half.
        var still = WholeForm.Here ? 580 : 80;
        Frames(still);
        rays.TopBuilds.Should().Be(settled, $"no copy moved, came or went in {still} frames");

        void Changed(string change)
        {
            var before = rays.TopBuilds;
            Frames(1);
            rays.TopBuilds.Should().Be(before + 1, $"the frame {change} builds the top level again");
        }
        blocks[0] = new Vector3(60, 1.2f, 25);
        Changed("the block moved");
        blocks.Add(new Vector3(0, 1.2f, 25));
        Changed("a second block came where the first stood");
        blocks.RemoveAt(1);
        Changed("the second went");
        UnloadModel(wall);
        UnloadModel(block);
    }
}

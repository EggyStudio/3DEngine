using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// A lamp that casts shadows near a surface, close under a closed room's floor, close to a wall
// inside it and in a fitting of its own.
public sealed partial class GlobalIlluminationTests
{
    // The mean linear light on the floor and the back wall of a closed room of slabs on a floor as
    // thick as given, seen from inside after some frames of it with what more is drawn.
    private static double LightInRoom(Action<Vector3, Vector3> slab, float thick, int frames, Action more)
    {
        const int width = 320, height = 180;
        const float Half = 0.15f, Low = -1, Up = 3, Floor = 0.125f, High = Floor + 3;
        var camera = new Camera3D(new Vector3(-0.6f, 1.9f, 2.6f), new Vector3(2.8f, 0.4f, -0.4f), Vector3.UnitY, 70);
        for (int frame = 0; frame < frames; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            slab(new(Low - 5, Floor - thick, Low - 5), new(Up + 5, Floor, Up + 5));
            slab(new(Low - Half, High, Low - Half), new(Up + Half, High + 0.6f, Up + Half));
            slab(new(Low - Half, Floor, Low - Half), new(Low + Half, High, Up + Half));
            slab(new(Up - Half, Floor, Low - Half), new(Up + Half, High, Up + Half));
            slab(new(Low + Half, Floor, Low - Half), new(Up - Half, High, Low + Half));
            slab(new(Low + Half, Floor, Up - Half), new(Up - Half, High, Up + Half));
            more();
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        var floor = from i in Enumerable.Range(0, 12) from j in Enumerable.Range(0, 12) select new Vector3(-0.6f + i * 0.29f, Floor, -0.7f + j * 0.29f);
        var wall = from i in Enumerable.Range(0, 12) from j in Enumerable.Range(0, 5) select new Vector3(-0.2f + i * 0.25f, 0.3f + j * 0.3f, Low + Half);
        var seen = floor.Concat(wall).Select(place => GetWorldToScreenEx(place, camera, width, height)).Where(at => at.X >= 0 && at.Y >= 0 && at.X < width && at.Y < height)
            .Select(at => ((int)at.Y * width + (int)at.X) * 4).ToArray();
        seen.Length.Should().BeGreaterThan(20, "the floor and the wall are in view");
        return seen.Average(i => 0.2126 * light[i] + 0.7152 * light[i + 1] + 0.0722 * light[i + 2]);
    }

    private static (Model Model, Action<Vector3, Vector3> Draw) SlabInField(float cell)
    {
        UseApp(new App(Config.Default.WithWindow("lamp ends", 320, 180) with { Headless = true, Offscreen = true, Samples = 1 }).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, cell, 2);
        SetSceneFieldCenter(new Vector3(1, 1.5f, 1));
        SetAmbientLight(Color.Black, 0);
        var model = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        return (model, (from, to) => DrawModelEx(model, (from + to) / 2, Vector3.UnitY, 0, to - from, new Color(200, 200, 200)));
    }

    [NeedsRayQueryTheory]
    [Trait("Category", "Render")]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void A_Lamp_Close_Under_A_Closed_Rooms_Floor_Lights_None_Of_The_Room(float cell)
    {
        // A closed room on a floor 0.2 thick, a dim lamp inside and a bright one that casts
        // shadows 0.1 under the floor, over a slab that sends its light back up. The room is read
        // with the bright lamp and without it, and the bound holds its light with the lamp within
        // a tenth over its light without it.
        var (model, slab) = SlabInField(cell);
        SetGlobalIllumination(GlobalIllumination.High);
        CreatePointLight(new Vector3(1, 2.325f, 1), Color.White, 0.6f, range: 8);
        var under = CreatePointLight(new Vector3(1, -0.175f, 1), Color.White, 25, range: 10, castsShadows: true);
        double Read() => LightInRoom(slab, 0.2f, SceneFieldPlan.SettleFrames + 90, () => slab(new(-6, -2, -6), new(8, -1.6f, 8)));
        var lit = Read();
        UnloadLight(under);
        var dark = Read();
        UnloadModel(model);

        dark.Should().BeGreaterThan(0, "the dim lamp inside lights the room");
        (lit / dark).Should().BeLessThan(1.1, $"the room reads {lit:0.0000} with the lamp under its floor and {dark:0.0000} without it");
    }

    [NeedsRayQueryTheory]
    [Trait("Category", "Render")]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void A_Lamp_Close_To_A_Wall_Keeps_Its_Indirect_Light(float cell) => LampKeepsItsLight(cell, new Vector3(2.8f, 1.9f, 1.07f), 0);

    [NeedsRayQueryTheory]
    [Trait("Category", "Render")]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void A_Lamp_In_A_Small_Closed_Fitting_Keeps_Its_Indirect_Light(float cell) => LampKeepsItsLight(cell, new Vector3(1.03f, 1.9f, 1.07f), 0.3f);

    private static void LampKeepsItsLight(float cell, Vector3 at, float fitting)
    {
        // A closed room with one lamp in it, 0.05 from a wall or in the middle of a closed cube
        // 0.3 wide. The room's indirect light, its light less that with global illumination off, is
        // read with the lamp casting shadows and casting none. The least read of the four is 0.877
        // of the light without shadows, by the wall in cells of 0.5, and the bound leaves it some
        // room.
        var (model, slab) = SlabInField(cell);
        // The linear picture is drawn with global illumination off where bloom reads it.
        SetBloom(0.001f);
        double Indirect(bool shadows)
        {
            var lamp = CreatePointLight(at, Color.White, 6, range: 14, castsShadows: shadows);
            double Read(GlobalIllumination quality, int frames)
            {
                SetGlobalIllumination(quality);
                return LightInRoom(slab, 0.6f, frames, () =>
                {
                    if (fitting > 0) slab(at - new Vector3(fitting / 2), at + new Vector3(fitting / 2));
                });
            }
            var light = Read(GlobalIllumination.High, SceneFieldPlan.SettleFrames + 90) - Read(GlobalIllumination.Off, 6);
            UnloadLight(lamp);
            return light;
        }
        var (held, free) = (Indirect(true), Indirect(false));
        UnloadModel(model);

        free.Should().BeGreaterThan(0.1, "the lamp's light goes round the room");
        (held / free).Should().BeGreaterThan(0.8, $"the room's indirect light reads {held:0.0000} where the lamp casts shadows and {free:0.0000} where it casts none");
    }
}

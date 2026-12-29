using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// A lit room beside a dark one, both seen at once by more points than the split store's finest pool
// holds probes for.
public sealed partial class GlobalIlluminationTests
{
    [NeedsSplitTraceTheory(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low)]
    [InlineData(GlobalIllumination.High)]
    public void Split_Points_The_Finest_Pool_Refuses_A_Probe_Take_The_Light_Of_Their_Side_Of_A_Wall_One_Cell_Thick(GlobalIllumination quality)
    {
        // A wall parts two rooms open at the front to a black sky. A lamp lights the room on the
        // left and nothing lights the other. The eye stands before the room on the right, looks
        // along the wall and sees both. They ask for more probes than the finest pool holds, so
        // the points far from the eye stand without one and read the cascades above, whose probes
        // stand farther apart than the wall is thick. Each in the light takes light of them, and
        // none in the dark takes any. The field's finest cascade lies over the far end, where the
        // wall is one of its cells thick. Everywhere else the wall is thicker on its lit side,
        // since the cells there are wider. Each box runs into the next, so no seam is open. Low
        // marches the field and High traces the device's rays where it has them.
        const int width = 640, height = 360;
        const float thick = 0.25f, wide = 15, tall = 16, back = -24, near = -11, front = 6;
        UseApp(new App(Config.Default.WithWindow("pressed wall", width, height) with { Headless = true, Offscreen = true, Samples = 1 }).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, thick, 2);
        SetSceneFieldCenter(new Vector3(thick / 2, tall / 2, back + 6.5f));
        SetAmbientLight(Color.Black, 0);
        SetGlobalIllumination(quality);
        GetApp().World.Resource<GlobalIlluminationSettings>().SplitCauseRead = true;
        CreatePointLight(new Vector3(-7, 6, -12), Color.White, 60, range: 60, castsShadows: true);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        slab.Materials[0] = new ModelMaterial(new Color(230, 230, 230)) { Roughness = 0.9f };
        void Box(float x0, float x1, float y0, float y1, float z0, float z1) =>
            DrawModelEx(slab, new Vector3(x0 + x1, y0 + y1, z0 + z1) / 2, Vector3.UnitY, 0, new Vector3(x1 - x0, y1 - y0, z1 - z0), Color.White);
        var eye = new Vector3(5, tall / 2, front + 6);
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 120; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(new Camera3D(eye, eye - Vector3.UnitZ, Vector3.UnitY, 90));
            Box(-wide - 1, wide + 1, -1, 0, back - 1, front);
            Box(-wide - 1, wide + 1, tall, tall + 1, back - 1, front);
            Box(-wide - 1, wide + 1, -0.5f, tall + 0.5f, back - 1, back);
            Box(-wide - 1, -wide, -0.5f, tall + 0.5f, back - 0.5f, front);
            Box(wide, wide + 1, -0.5f, tall + 0.5f, back - 0.5f, front);
            Box(0, thick, -0.5f, tall + 0.5f, back - 0.5f, near + 0.5f);
            Box(-1, thick, -0.5f, tall + 0.5f, near, front);
            Box(-1, thick, -0.5f, 2, back - 0.5f, near + 0.5f);
            Box(-1, thick, tall - 2, tall + 0.5f, back - 0.5f, near + 0.5f);
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var stages = GlobalIlluminationStages.Of((GraphicsDevice)renderer.Context.Graphics!);
        var surface = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Surface!;
        var (causes, light) = (stages.ReadSplitCauses(surface), stages.ReadSurfaceGather(surface));
        UnloadModel(slab);

        // Each point's light by its room and whether one of its finest probes stands, its place
        // taken from its distance in the gather's w. The wall's end toward the eye is in neither
        // room.
        var (columns, rows) = ((int)surface.Width, (int)surface.Height);
        Vector3 Place(int i)
        {
            var way = new Vector3(((i % columns + 0.5f) / columns * 2 - 1) * columns / rows, 1 - (i / columns + 0.5f) / rows * 2, -1);
            return eye + Vector3.Normalize(way) * light[i * 4 + 3];
        }
        var points = Enumerable.Range(0, columns * rows).Where(i => light[i * 4 + 3] > 0).Select(i => (At: Place(i), Held: causes[i * 4 + 1] > 0, Light: light[i * 4]))
            .Where(p => p.At.Z < front - 0.1f).ToLookup(p => (Lit: p.At.X < thick / 2, p.Held), p => p.Light);
        var (litRefused, darkRefused) = (points[(true, false)].ToArray(), points[(false, false)].ToArray());
        var mean = points[(true, true)].Average();
        output.WriteLine($"{quality} the finest pool refuses {litRefused.Length} lit points and {darkRefused.Length} dark ones, {litRefused.Count(l => l <= 0)} of the lit take no light, "
            + $"the dark take {darkRefused.Max() / mean:0.000000} of the lit points' mean of {mean:0.0000} at most and the dark ones that hold a probe {points[(false, true)].Max() / mean:0.000000}");
        litRefused.Length.Should().BeGreaterThan(400, "the lit room asks for more probes than the finest pool holds");
        darkRefused.Length.Should().BeGreaterThan(1000, "the dark room asks for more probes than the finest pool holds");
        litRefused.Should().OnlyContain(l => l > 0, $"each point in the light takes the light of the cascades above at {quality}");
        darkRefused.Concat(points[(false, true)]).Max().Should().BeLessThan(0.002f * mean, $"no light passes the wall to the dark room at {quality}");
    }
}

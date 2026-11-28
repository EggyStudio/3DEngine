using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The foot of a rough wall standing on a floor whose probes under it see the sky, which the wall's
// reflection along its mirror way down to the floor takes none of.
public sealed partial class GlobalIlluminationTests
{
    [NeedsVulkanFact(SplitAtWindowSize = true, SplitAlongMeshes = true)]
    [Trait("Category", "Render")]
    public void The_Foot_Of_A_Rough_Wall_Reflects_None_Of_The_Sky_The_Probes_Under_Its_Floor_See()
    {
        // The room under a sky 64 times as bright as its lamp, which the probes under its floor
        // see. Where the probes under the floor lent the foot's reflection the sky, the wall's foot
        // was brighter than the wall above it, which with them left out it is not.
        var (foot, wall) = ReadRoughRoom(64, fieldAlone: false);
        foot.Should().BeLessThan(wall, $"the wall's foot reflects none of the sky under the floor, {foot:0.0} where the wall above it reads {wall:0.0}");
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void The_Foot_Of_A_Rough_Wall_Takes_None_Of_The_Sky_Through_The_Split_s_March_Of_The_Field()
    {
        // The room with the device's rays left off, so the split's rays march the scene field, and
        // the grid's bounce at their hits at zero, so no probe brings the sky in, under the sky
        // and under none. Where a march the module's count of steps cut short read as a ray that
        // left the field, the foot under the sky read near twice its light under none, which with
        // such a march ending where its last step stood it does not.
        var (lit, _) = ReadRoughRoom(64, fieldAlone: true);
        var (dark, _) = ReadRoughRoom(0, fieldAlone: true);
        output.WriteLine($"the foot {lit:0.00} under the sky and {dark:0.00} under none");
        // Within 1.05, over the 1.009 this test measured.
        (lit / dark).Should().BeLessThan(1.05f, $"the closed room's foot takes none of the sky through the field, {lit:0.0} under it and {dark:0.0} under none");
    }

    // A closed room of rough gray slabs two cells thick lit by a dim lamp under a sky of the light
    // given, read along its right wall a hand above the floor and a unit up at four places through
    // a camera inside looking along it, the device's rays and the grid's bounce at the split's
    // hits left off where fieldAlone asks.
    private (float Foot, float Wall) ReadRoughRoom(float sky, bool fieldAlone)
    {
        Open();
        SetGlobalIllumination(GlobalIllumination.High);
        if (fieldAlone)
        {
            GetApp().World.Resource<GlobalIlluminationSettings>().RaysOff = true;
            SetBounceGain(0);
        }
        SetAmbientLight(Color.White, sky);
        CreatePointLight(new Vector3(0, 2.2f, 0), new Color(255, 240, 220), 1, range: 8);
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        slab.Materials[0].Roughness = 0.4f;
        var gray = new Color(150, 150, 150);
        void Draw()
        {
            DrawModelEx(slab, new Vector3(0, -0.15f, 0), Vector3.UnitY, 0, new Vector3(4.6f, 0.3f, 4.6f), gray);
            DrawModelEx(slab, new Vector3(0, 3.15f, 0), Vector3.UnitY, 0, new Vector3(4.6f, 0.3f, 4.6f), gray);
            DrawModelEx(slab, new Vector3(0, 1.5f, -2.15f), Vector3.UnitY, 0, new Vector3(4.6f, 3, 0.3f), gray);
            DrawModelEx(slab, new Vector3(0, 1.5f, 2.15f), Vector3.UnitY, 0, new Vector3(4.6f, 3, 0.3f), gray);
            DrawModelEx(slab, new Vector3(-2.15f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 4.6f), gray);
            DrawModelEx(slab, new Vector3(2.15f, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 3, 4.6f), gray);
        }
        var camera = new Camera3D(new Vector3(-0.6f, 1.1f, 1.7f), new Vector3(2.0f, 0.3f, -1.2f), Vector3.UnitY, 60);
        var image = Capture(Draw, camera);
        float Read(Vector3 point)
        {
            var at = GetWorldToScreenEx(point, camera, image.Width, image.Height);
            return Mean(image, (int)at.X - 2, (int)at.Y - 1, 4, 3).Y;
        }
        var along = new[] { -1.2f, -0.6f, 0f, 0.6f };
        var read = (along.Average(z => Read(new Vector3(2.0f, 0.06f, z))), along.Average(z => Read(new Vector3(2.0f, 1.0f, z))));
        UnloadModel(slab);
        CloseWindow();
        UseApp(null);
        return read;
    }
}

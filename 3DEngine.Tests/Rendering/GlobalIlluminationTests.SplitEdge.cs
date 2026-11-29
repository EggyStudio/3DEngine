using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The split gather a pixel at a surface's edge reads, whose texel of the depth at half the
// window's size may show the surface behind it.
public sealed partial class GlobalIlluminationTests
{
    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void Split_A_Pixel_Along_A_Pillar_s_Edge_Reads_The_Gather_Of_The_Pillar_And_Not_Of_The_Floor_Behind_It()
    {
        // A black pillar on a black floor under a sky of 1, seen from above in front of it, so its
        // front gathers about half the sky and the floor beside and behind it more. The camera
        // looks down, so the front's upright edges slant across the picture's columns and cross
        // the depth's texels at each offset. The gathered light alone is drawn, each surface
        // white. Where a pixel read the gather of the texel its middle falls in, the pixels along
        // the pillar's edges whose texel shows the floor took the floor's light, brighter than the
        // pillar's middle on the same row.
        Open();
        SetAmbientLight(Color.White, 1);
        SetGlobalIllumination(GlobalIllumination.High);
        var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
        settings.Term = 1;
        settings.AlbedoOff = true;
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var camera = new Camera3D(new Vector3(0, 3.6f, 4.2f), new Vector3(0, 1.0f, 0), Vector3.UnitY, 50);
        var image = Capture(() =>
        {
            DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(30, 1, 30), Color.Black);
            DrawModelEx(slab, new Vector3(0, 1.5f, 0), Vector3.UnitY, 0, new Vector3(1.2f, 3, 1.2f), Color.Black);
        }, camera);
        // Each row across the pillar's front between a fifth and four fifths of its height, its
        // edges where the front's two upright edges cross the row, the first pixel inside each
        // edge and the pillar's middle on the row.
        Vector2 On(Vector3 p) => GetWorldToScreenEx(p, camera, image.Width, image.Height);
        float Lit(int x, int y) => GetImageColor(image, x, y).G;
        var (leftLow, leftHigh) = (On(new Vector3(-0.6f, 0.6f, 0.6f)), On(new Vector3(-0.6f, 2.4f, 0.6f)));
        var (rightLow, rightHigh) = (On(new Vector3(0.6f, 0.6f, 0.6f)), On(new Vector3(0.6f, 2.4f, 0.6f)));
        float Along(Vector2 low, Vector2 high, float y) => low.X + (high.X - low.X) * (y - low.Y) / (high.Y - low.Y);
        var ratios = new List<float>();
        for (int y = (int)MathF.Ceiling(leftHigh.Y); y <= (int)MathF.Floor(leftLow.Y); y++)
        {
            var left = Along(leftLow, leftHigh, y + 0.5f);
            var right = Along(rightLow, rightHigh, y + 0.5f);
            var middle = Lit((int)((left + right) / 2), y);
            if (middle <= 0) continue;
            ratios.Add(Lit((int)MathF.Floor(left + 0.5f), y) / middle);
            ratios.Add(Lit((int)MathF.Ceiling(right - 0.5f) - 1, y) / middle);
        }
        var most = ratios.Max();
        output.WriteLine($"{ratios.Count} edge pixels, the most {most:0.000} of the middle on its row, the mean {ratios.Average():0.000}");
        ratios.Count.Should().BeGreaterThan(20, "the pillar's front spans rows enough to read");
        // Within 1.1 of the middle, over the 1.005 this test measured.
        most.Should().BeLessThan(1.1f, $"each pixel along the pillar's edges reads the pillar's gather, the most {most:0.000} of its middle");
        UnloadModel(slab);
        CloseWindow();
        UseApp(null);
    }
}

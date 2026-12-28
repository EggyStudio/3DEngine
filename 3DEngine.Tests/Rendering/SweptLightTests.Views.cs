using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// What the pixels of each view and the fog's air read of the light swept through the field's cells.
public sealed partial class SweptLightTests
{
    private const int Across = 96, Down = 64;

    // Draws until the volume is held and then for two rounds of the cascades' turns over each of
    // the four sets of the ways, after which it holds the scene's light.
    private static void Settle(Action frame)
    {
        for (int i = 0; i < 200 && Renderer.Sweep is null; i++) frame();
        for (int i = 0; i < 32; i++) frame();
    }

    // The green of the window's light as it was last drawn, before it is encoded, a float a pixel.
    private static float[] Drawn()
    {
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
        return [.. Enumerable.Range(0, Across * Down).Select(i => light[i * 4 + 1])];
    }

    // The green of the window's picture, from 0 to 1, a float a pixel, taken as a frame is drawn.
    private static float[] Shown(Action frame)
    {
        using var folder = new TestFolder("engine-swept-");
        var path = Path.Combine(folder.Path, "shown.png");
        TakeScreenshot(path);
        for (int i = 0; i < 10 && !File.Exists(path); i++) frame();
        File.Exists(path).Should().BeTrue("the picture is written once its frame has finished on the GPU");
        var image = LoadImage(path);
        return [.. Enumerable.Range(0, Across * Down).Select(i => GetImageColor(image, i % Across, i / Across).G / 255f)];
    }

    [NeedsVulkanFact]
    public void A_Glow_Light_Lights_A_Pixel_That_Reads_The_Swept_Light_Once()
    {
        // A lamp over a floor and no other light. The swept light holds the lamp's, so a pixel that
        // marched to the lamp as well would take its light twice. The floor is read as it is drawn
        // and by its indirect light alone, which are then the same light.
        var block = Open(swept: true);
        var glow = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        glow.Materials[0] = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = 4 };
        void Draw() => Frame(new Vector3(0, 1.2f, 3), () =>
        {
            Block(block, new(-6, -1, -6), new(6, 0, 6));
            DrawModelEx(glow, new Vector3(0, 1.5f, 0), Vector3.UnitY, 0, new Vector3(0.6f), Color.White);
        });
        float Floor(int term)
        {
            GetApp().World.Resource<GlobalIlluminationSettings>().Term = term;
            for (int frame = 0; frame < 3; frame++) Draw();
            var light = Drawn();
            return Enumerable.Range(48, 12).SelectMany(y => Enumerable.Range(32, 32).Select(x => light[y * Across + x])).Average();
        }
        Settle(Draw);
        var (whole, swept, marched) = (Floor(0), Floor(1), Floor(2));
        output.WriteLine($"the floor {whole:0.0000}, its indirect light {swept:0.0000}, its glow lights' {marched:0.0000}");
        swept.Should().BeGreaterThan(0.01f, "the swept light holds the lamp's");
        marched.Should().Be(0, "no pixel that reads it marches to the lamp");
        (whole / swept).Should().BeApproximately(1, 0.02f, "the lamp lights the floor once");
        UnloadModel(glow);
        UnloadModel(block);
    }

    // A black pillar on a black floor under a sky of a half, seen from above in front of it, so its
    // front gathers about half the sky and the floor beside and behind it more. The camera looks
    // down, so the front's upright edges slant across the picture's columns and cross the depth's
    // texels at each offset.
    private static readonly Camera3D AbovePillar = new(new Vector3(0, 3.6f, 4.2f), new Vector3(0, 1.0f, 0), Vector3.UnitY, 50);

    // The gathered light alone is drawn, each surface white.
    private static Model OpenPillar()
    {
        var block = Open(swept: true);
        SetAmbientLight(Color.White, 0.5f);
        var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
        settings.Term = 1;
        settings.AlbedoOff = true;
        return block;
    }

    private static void DrawPillar(Model block)
    {
        DrawModelEx(block, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(30, 1, 30), Color.Black);
        DrawModelEx(block, new Vector3(0, 1.5f, 0), Vector3.UnitY, 0, new Vector3(1.2f, 3, 1.2f), Color.Black);
    }

    [NeedsVulkanFact]
    public void A_Pixel_Along_A_Pillar_s_Edge_Reads_The_Swept_Light_Of_The_Pillar_And_Not_Of_The_Floor_Behind_It()
    {
        // The depth is half the window's size, and the light is read once for each of its texels.
        // Where a pixel took the light of the texel its middle falls in, the pixels along the
        // pillar's edges whose texel shows the floor took the floor's light, brighter than the
        // pillar's middle on the same row.
        var block = OpenPillar();
        Settle(() => Frame(AbovePillar, () => DrawPillar(block)));
        var light = Drawn();
        Vector2 On(float x, float y) => GetWorldToScreenEx(new Vector3(x, y, 0.6f), AbovePillar, Across, Down);
        var (leftLow, leftHigh, rightLow, rightHigh) = (On(-0.6f, 0.6f), On(-0.6f, 2.4f), On(0.6f, 0.6f), On(0.6f, 2.4f));
        float Along(Vector2 low, Vector2 high, float y) => low.X + (high.X - low.X) * (y - low.Y) / (high.Y - low.Y);
        // Each row across the pillar's front, the first pixel inside each edge against its middle,
        // which is darker than the floor in the open at the picture's lower corner.
        var ratios = new List<float>();
        var (floor, front) = (light[(Down - 4) * Across + 4], 0f);
        for (int y = (int)MathF.Ceiling(leftHigh.Y); y <= (int)MathF.Floor(leftLow.Y); y++)
        {
            var (left, right) = (Along(leftLow, leftHigh, y + 0.5f), Along(rightLow, rightHigh, y + 0.5f));
            var middle = light[y * Across + (int)((left + right) / 2)];
            middle.Should().BeGreaterThan(0, "the pillar's front takes light on row {0}", y);
            front = MathF.Max(front, middle);
            ratios.Add(light[y * Across + (int)MathF.Floor(left + 0.5f)] / middle);
            ratios.Add(light[y * Across + (int)MathF.Ceiling(right - 0.5f) - 1] / middle);
        }
        output.WriteLine($"{ratios.Count} edge pixels, the most {ratios.Max():0.000} of the middle on its row, the mean {ratios.Average():0.000}, the least {ratios.Min():0.000}, the front's most {front / floor:0.000} of the floor");
        ratios.Count.Should().BeGreaterThan(20, "the pillar's front spans rows enough to read");
        ratios.Max().Should().BeLessThan(1.1f, "each pixel along the pillar's edges reads the pillar's light");
        (front / floor).Should().BeLessThan(0.75f, "the front sees half the sky and the floor all of it but the pillar's share");
        UnloadModel(block);
    }

    [NeedsVulkanFact]
    public void A_Render_Texture_s_Pixels_Read_The_Swept_Light_Over_Their_Own_Depth_As_The_Windows_Do()
    {
        // The pillar drawn into the window and then into a texture as high and half as wide, which
        // the window shows alone, so the volume is read over the texture's depth and none of the
        // window's. The texture shows the middle half of what the window did, pixel for pixel.
        const int Wide = Across / 2;
        var block = OpenPillar();
        var texture = LoadRenderTexture(Wide, Down);
        void InWindow() => Frame(AbovePillar, () => DrawPillar(block));
        Settle(InWindow);
        var window = Shown(InWindow);
        void Draw()
        {
            BeginDrawing();
            BeginTextureMode(texture);
            ClearBackground(Color.Black);
            BeginMode3D(AbovePillar);
            DrawPillar(block);
            EndMode3D();
            EndTextureMode();
            ClearBackground(Color.Black);
            DrawTexture(texture.Texture, 0, 0, Color.White);
            EndDrawing();
        }
        IlluminationBinding Read() => GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<TargetIllumination>()!.ByTarget.Values.Single();
        for (int frame = 0; frame < 4; frame++) Draw();
        var surface = Read().Surface!;
        Draw();
        Read().Surface.Should().BeSameAs(surface, "a texture drawn each frame keeps its images");
        var depth = GetApp().World.Resource<Engine.Renderer>().RenderWorld.TryGet<TargetOcclusion>()!.Depths.Values.Single().Extent;
        (surface.Width, surface.Height, surface.Corners is null).Should().Be((depth.Width, depth.Height, true), "a texel for each of its depth's");
        Renderer.Surface.Should().BeNull("the window draws no meshes through a camera");
        var drawn = Shown(Draw);
        var off = Enumerable.Range(0, Wide * Down).Select(i => MathF.Abs(drawn[i / Wide * Across + i % Wide]
            - window[i / Wide * Across + i % Wide + Wide / 2])).ToArray();
        output.WriteLine($"the texture's pixels lie within {off.Max():0.0000} of the window's, {off.Average():0.00000} on the mean, whose most is {window.Max():0.000}");
        window.Max().Should().BeGreaterThan(0.3f, "the floor takes the sky's light");
        off.Max().Should().BeLessThan(0.02f, "the texture shows what the window did");
        UnloadRenderTexture(texture);
        UnloadModel(block);
    }

    [NeedsVulkanFact]
    public void Fog_In_A_Sealed_Room_Scatters_None_Of_The_Light_Swept_Outside_It()
    {
        // A black room two units across inside walls a unit thick under a bright sky, with the eye
        // inside it. The fog's light is the frame's with fog less without, at the wall ahead,
        // against the same room with its roof off. No light enters the sealed room, so its cells
        // hold none and its fog has none to scatter.
        var block = Open(swept: true);
        SetAmbientLight(Color.White, 2);
        double Fog(bool roofed)
        {
            void Draw() => Frame(new Vector3(0, 1, 0.6f), () =>
            {
                void Black(Vector3 at, Vector3 size) => DrawModelEx(block, at, Vector3.UnitY, 0, size, Color.Black);
                Black(new(0, -0.5f, 0), new(30, 1, 30));
                foreach (var side in new[] { -1f, 1f })
                {
                    Black(new(side * 1.5f, 1, 0), new(1, 2, 4));
                    Black(new(0, 1, side * 1.5f), new(2, 2, 1));
                }
                if (roofed) Black(new(0, 2.5f, 0), new(4, 1, 4));
            });
            double Wall(float density)
            {
                SetVolumetricFog(density, 0, 0, 0);
                for (int frame = 0; frame < 4; frame++) Draw();
                var light = Drawn();
                return Enumerable.Range(27, 10).SelectMany(y => Enumerable.Range(43, 10).Select(x => (double)light[y * Across + x])).Average();
            }
            for (int frame = 0; frame < SceneFieldPlan.SettleFrames; frame++) Draw();
            Settle(Draw);
            var clear = Wall(0);
            return Wall(0.3f) - clear;
        }
        var (open, sealedFog) = (Fog(roofed: false), Fog(roofed: true));
        output.WriteLine($"the sealed room's fog adds {sealedFog:0.00000} where the open room's adds {open:0.00000}");
        open.Should().BeGreaterThan(0.01, "the fog in the open room scatters the sky's light");
        sealedFog.Should().BeLessThan(open * 0.05, "the sealed room's fog has no light to scatter");
        UnloadModel(block);
    }
}

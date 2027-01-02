using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The views drawn beside the window through cameras of their own, lit from the cells of the voxel
// store over depths of their own.
public sealed partial class VoxelLightTests
{
    private static RenderWorld Drawn => GetApp().World.Resource<Engine.Renderer>().RenderWorld;

    // The red light a view's points took, a row after another from the picture's top, or none
    // where the frame gathered no such view.
    private static float[]? LightOf(int view)
    {
        if (Drawn.TryGet<TargetIllumination>()?.ByTarget.GetValueOrDefault(view)?.Surface is not { } surface) return null;
        var light = GlobalIlluminationStages.Of((GraphicsDevice)GetApp().World.Resource<Engine.Renderer>().Context.Graphics!).ReadSurfaceGather(surface);
        return [.. Enumerable.Range(0, light.Length / 4).Select(i => light[i * 4])];
    }

    // The red light a view's points took and how far from the eye each lies, or none where the
    // frame gathered no such view.
    private static (float Light, float Far)[]? PointsOf(int view)
    {
        if (Drawn.TryGet<TargetIllumination>()?.ByTarget.GetValueOrDefault(view)?.Surface is not { } surface) return null;
        var light = GlobalIlluminationStages.Of((GraphicsDevice)GetApp().World.Resource<Engine.Renderer>().Context.Graphics!).ReadSurfaceGather(surface);
        return [.. Enumerable.Range(0, light.Length / 4).Select(i => (light[i * 4], MathF.Abs(light[i * 4 + 3])))];
    }

    // Draws into the texture through a camera, and the window through its own where it has one.
    private static void Frame(RenderTexture2D texture, Camera3D beside, Camera3D? window, Action draw)
    {
        BeginDrawing();
        BeginTextureMode(texture);
        ClearBackground(Color.Black);
        BeginMode3D(beside);
        draw();
        EndMode3D();
        EndTextureMode();
        ClearBackground(Color.Black);
        if (window is { } own)
        {
            BeginMode3D(own);
            draw();
            EndMode3D();
        }
        DrawTexture(texture.Texture, 0, 0, Color.White);
        EndDrawing();
    }

    // A room of walls half a unit thick, open to the sky at the end toward +z, with a floor or
    // without one, its walls and its ceiling as much farther out as told. Where they lie between
    // two rows of cells, as they do at 0, the last bit of a point's place says which row it reads,
    // and the two rows hold the light of other rays.
    private static void OpenRoom(Model block, bool floor = true, float wider = 0)
    {
        var (side, top, back) = (3 + wider, 3 + wider, -4 - wider);
        if (floor) Block(block, new(-side, -0.5f, back), new(side, 0, 4));
        Block(block, new(-side, top, back), new(side, top + 0.5f, 4));
        Block(block, new(-side - 0.5f, -0.5f, back), new(-side, top + 0.5f, 4));
        Block(block, new(side, -0.5f, back), new(side + 0.5f, top + 0.5f, 4));
        Block(block, new(-side - 0.5f, -0.5f, back - 0.5f), new(side + 0.5f, top + 0.5f, back));
    }

    private static Camera3D Through(Vector3 from, Vector3 at) => new(from, at, Vector3.UnitY, 60);

    [NeedsVulkanFact]
    public void A_Render_Texture_Seen_From_The_Window_s_Eye_Takes_The_Window_s_Light_And_One_That_Looks_Away_Its_Own()
    {
        // Both hold as many texels, and enough from top to foot that the texture's cells are as
        // wide as the window's.
        var block = Open(voxels: true, sky: 1);
        SetWindowSize(320, 200);
        var texture = LoadRenderTexture(320, 200);
        var (inward, outward) = (Through(new(0.3f, 1.5f, 3), new(0, 1.2f, -4)), Through(new(0.3f, 1.5f, -3), new(0, 0.2f, 4)));
        var beside = inward;
        void Draw() => Frame(texture, beside, inward, () => OpenRoom(block));
        output.WriteLine($"filled in {UntilShown(Draw)} frames");
        for (int frame = 0; frame < 400; frame++) Draw();
        float[] Window() => [.. Rows().Reverse().SelectMany(row => row)];
        var (window, same) = (Window(), LightOf(texture.Texture.Id)!);
        same.Should().HaveSameCount(window, "the texture has the window's size");
        var apart = Apart(i => same[i], window);
        Say("texture over the window", apart);
        apart.Should().HaveCountGreaterThan(window.Length * 9 / 10, "the room fills the window");
        apart.Average().Should().BeInRange(0.99f, 1.01f, "one eye sees one light in both");
        apart.Count(ratio => ratio is >= 0.98f and <= 1.02f).Should().BeGreaterThan(apart.Length * 95 / 100, "point by point");

        // The eye at the room's far end sees the floor toward the opening, which the window does
        // not show.
        beside = outward;
        Draw();
        for (int frame = 0; frame < 30; frame++) Draw();
        var soon = LightOf(texture.Texture.Id)!;
        for (int frame = 0; frame < 200; frame++) Draw();
        var rest = LightOf(texture.Texture.Id)!;
        var (early, late) = (Mean(soon), Mean(rest));
        output.WriteLine($"away {early:F4} after 30 frames and {late:F4} at rest, {rest.Count(light => light < -1.5f)} points without a cell");
        rest.Count(light => light < -1.5f).Should().BeLessThan(rest.Length / 100, "the points the texture alone shows have cells of their own");
        (early / late).Should().BeInRange(0.95f, 1.05f, "and they take their light within half a second");
        late.Should().BeGreaterThan(0.1f, "the opening lets the sky in");
        var now = Window();
        var held = Apart(i => now[i], window);
        Say("the window beside a texture that looks away over the window before", held);
        held.Average().Should().BeInRange(0.99f, 1.01f, "the cells the texture asks for take none of the window's");
        held.Count(ratio => ratio is >= 0.98f and <= 1.02f).Should().BeGreaterThan(held.Length * 95 / 100, "point by point");
        UnloadRenderTexture(texture);

        static float[] Apart(Func<int, float> light, float[] over) =>
            [.. Enumerable.Range(0, over.Length).Where(i => over[i] > 0 && light(i) >= 0).Select(i => light(i) / over[i]).Order()];
        void Say(string what, float[] ratios) => output.WriteLine(
            $"{what} mean {ratios.Average():F4}, 1 in 100 under {ratios[ratios.Length / 100]:F3}, half {ratios[ratios.Length / 2]:F3}, 1 in 100 over {ratios[^(ratios.Length / 100 + 1)]:F3}, "
            + $"{ratios.Count(ratio => ratio is < 0.98f or > 1.02f)} of {ratios.Length} past 2 in 100");
        static float Mean(float[] light) => light.Where(value => value >= 0).Average();
    }

    [NeedsVulkanFact]
    public void A_View_Mirrored_In_The_Floor_Takes_The_Light_A_Render_Texture_At_The_Mirrored_Eye_Does()
    {
        var block = Open(voxels: true, sky: 1);
        SetWindowSize(320, 200);
        // A floor of polished metal, which shows the mirrored view alone, and a render texture of
        // the mirrored view's size that looks up from under it, where it is not drawn.
        var polished = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        polished.Materials[0] = new ModelMaterial(Color.White) { Metallic = 1, Roughness = 0.04f };
        var texture = LoadRenderTexture(160, 100);
        var (camera, under) = (Through(new(0.3f, 1.5f, 3), new(0, 1, -4)), Through(new(0.3f, -1.5f, 3), new(0, -1, -4)));
        using var folder = new TestFolder("engine-mirrored-light-");
        var shot = Path.Combine(folder.Path, "mirrored.png");
        void Draw(string? path = null)
        {
            BeginDrawing();
            BeginTextureMode(texture);
            ClearBackground(Color.Black);
            BeginMode3D(under);
            OpenRoom(block, floor: false, wider: 0.03f);
            EndMode3D();
            EndTextureMode();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            OpenRoom(block, floor: false, wider: 0.03f);
            DrawModelEx(polished, new(0, -0.25f, 0), Vector3.UnitY, 0, new(6.06f, 0.5f, 8.06f), Color.White);
            EndMode3D();
            if (path is not null) TakeScreenshot(path);
            EndDrawing();
        }
        output.WriteLine($"filled in {UntilShown(() => Draw())} frames");
        for (int frame = 0; frame < 400; frame++) Draw();
        float[] Window() => [.. Rows().Reverse().SelectMany(row => row)];
        var window = Window();
        LightOf(ModelRenderer.MirrorLights).Should().BeNull("no plane is set");

        SetReflectionPlane(0, Vector3.UnitY);
        for (int frame = 0; frame < 600 && Drawn.TryGet<MirrorRenderer>() is not { Whole: true }; frame++) Draw();
        for (int frame = 0; frame < 120; frame++) Draw();
        var (mirrored, beside) = (PointsOf(ModelRenderer.MirrorLights)!, PointsOf(texture.Texture.Id)!);
        mirrored.Should().HaveSameCount(beside, "the texture has the mirrored view's size");
        // The points both show, as far from the one eye, which leaves out what the texture sees
        // of the walls under the floor.
        float[] apart = [.. mirrored.Zip(beside).Where(two => two.First.Light > 0 && two.Second.Light > 0 && MathF.Abs(two.First.Far / two.Second.Far - 1) < 0.001f)
            .Select(two => two.First.Light / two.Second.Light).Order()];
        output.WriteLine($"mirrored over the texture mean {apart.Average():F4}, 1 in 100 under {apart[apart.Length / 100]:F3}, 1 in 100 over {apart[^(apart.Length / 100 + 1)]:F3}, "
            + $"{apart.Length} of {beside.Length} points");
        var lit = mirrored.Count(point => point.Light > 0);
        output.WriteLine($"{lit} points of the mirrored view have light, {beside.Count(point => point.Light > 0)} of the texture");
        apart.Should().HaveCountGreaterThan(lit * 9 / 10, "both see the room's walls and its ceiling");
        apart.Average().Should().BeInRange(0.98f, 1.02f, "both read the same cells");
        apart.Count(ratio => ratio is >= 0.95f and <= 1.05f).Should().BeGreaterThan(apart.Length * 95 / 100, "point by point");
        var now = Window();
        float[] held = [.. Enumerable.Range(0, window.Length).Where(i => window[i] > 0 && now[i] >= 0).Select(i => now[i] / window[i])];
        output.WriteLine($"the window beside the mirrored view over the window before mean {held.Average():F4}");
        held.Average().Should().BeInRange(0.99f, 1.01f, "the cells the mirrored view asks for take none of the window's");

        // The floor shows the end wall as bright as the wall itself is.
        for (int frame = 0; frame < 10 && !File.Exists(shot); frame++) Draw(frame == 0 ? shot : null);
        var picture = LoadImage(shot);
        int At(Vector3 place) => GetWorldToScreenEx(place, camera, 320, 200) is var at ? GetImageColor(picture, (int)at.X, (int)at.Y).R : 0;
        foreach (var height in new[] { 1f, 1.5f })
        {
            var (wall, image) = (At(new(0.5f, height, -4)), At(new(0.5f, -height, -4)));
            output.WriteLine($"the wall at {height} shows {wall} and its image in the floor {image}");
            wall.Should().BeGreaterThan(30, "the opening's sky lights the wall");
            ((float)image / wall).Should().BeInRange(0.9f, 1.1f, "the floor mirrors the wall in its own light");
        }
        UnloadModel(polished);
        UnloadRenderTexture(texture);
    }

    [NeedsVulkanFact]
    public void A_Floor_Drawn_Into_A_Render_Texture_Alone_Takes_The_Sky_From_The_Voxels()
    {
        // The window draws nothing through a camera, so the store lies about the texture's eye.
        var block = Open(voxels: true, sky: 1);
        var texture = LoadRenderTexture(96, 64);
        void Draw() => Frame(texture, Through(new(0, 2, 6), new(0, 0, 0)), null, () => Block(block, new(-20, -1, -20), new(20, 0, 20)));
        output.WriteLine($"filled in {UntilShown(Draw)} frames");
        for (int frame = 0; frame < 100; frame++) Draw();
        Renderer.Surface.Should().BeNull("the window has no points of its own");
        var light = LightOf(texture.Texture.Id)!;
        var (sky, floor) = (light[..40], light[^(4 * 48)..]);
        output.WriteLine($"floor {floor.Min():F4} to {floor.Max():F4}, sky {sky.Min():F4} to {sky.Max():F4}");
        sky.Should().AllSatisfy(value => value.Should().Be(-1, "a point of the sky holds no surface"));
        floor.Should().AllSatisfy(value => value.Should().BeApproximately(1, 0.03f, "nothing stands between the floor and the sky"));
        UnloadRenderTexture(texture);
    }

    [NeedsVulkanFact]
    public void A_Probe_s_Faces_Wait_For_The_Cells_Their_Points_Ask_For()
    {
        // The window looks out of the room, so no point of its own asks for the cells at the
        // room's far end.
        var block = Open(voxels: true, sky: 1);
        void Draw() => Frame(new(0, 1.5f, 3), new(0, 1.2f, 10), () => OpenRoom(block));
        output.WriteLine($"filled in {UntilShown(Draw)} frames");
        for (int frame = 0; frame < 60; frame++) Draw();
        var probe = CreateReflectionProbe(new Vector3(0, 1.5f, -2), new Vector3(3, 2, 3));
        var passes = new List<(int Frame, float[] Light)>();
        int frames = 0;
        for (; frames < 120 && !IsReflectionProbeReady(probe); frames++)
        {
            Draw();
            if (LightOf(ModelRenderer.ProbeCaptureLights) is { } light) passes.Add((frames, light));
        }
        foreach (var (at, light) in passes)
            output.WriteLine($"frame {at} light {light.Where(value => value >= 0).DefaultIfEmpty().Average():F4}, {light.Count(value => value < -1.5f)} points without a cell");
        IsReflectionProbeReady(probe).Should().BeTrue("the probe is captured");
        passes.Should().HaveCount(12, "each face is lit as it is drawn, in both passes of the capture");
        passes.Should().AllSatisfy(face => face.Light.Count(value => value < -1.5f).Should().BeLessThan(face.Light.Length / 50, "its points find their cells"));
        // A render texture drawn from the probe's place through each face's way holds the light
        // of the second pass, the one the probe shows.
        var texture = LoadRenderTexture(128, 128);
        Vector3[] ways = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        for (int face = 0; face < 6; face++)
        {
            var camera = new Camera3D(new(0, 1.5f, -2), new Vector3(0, 1.5f, -2) + ways[face], face is 2 or 3 ? Vector3.UnitZ : Vector3.UnitY, 90);
            for (int frame = 0; frame < 60; frame++) Frame(texture, camera, Through(new(0, 1.5f, 3), new(0, 1.2f, 10)), () => OpenRoom(block));
            var (seen, held) = (LightOf(texture.Texture.Id)!.Where(value => value >= 0).Average(), passes[face + 6].Light.Where(value => value >= 0).Average());
            output.WriteLine($"face {face} light {held:F4}, a texture there {seen:F4}");
            (held / seen).Should().BeInRange(0.95f, 1.05f, "the face {0} holds what a texture there does", face);
        }
        // The first pass is drawn in the frame its points have all their cells in. The light of a
        // cell so new is the mean of few rays and lies on either side of its rest, by another
        // share in each run. It lights the second pass alone.
        for (int face = 0; face < 6; face++)
        {
            var (first, second) = (passes[face].Light, passes[face + 6].Light);
            (first.Where(value => value >= 0).Average() / second.Where(value => value >= 0).Average())
                .Should().BeInRange(0.8f, 1.2f, "the first pass holds the light the second does on face {0}", face);
        }
        UnloadRenderTexture(texture);
        UnloadReflectionProbe(probe);
    }
}

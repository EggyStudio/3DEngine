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

    // A room of walls half a unit thick, open to the sky at the end toward +z.
    private static void OpenRoom(Model block)
    {
        Block(block, new(-3, -0.5f, -4), new(3, 0, 4));
        Block(block, new(-3, 3, -4), new(3, 3.5f, 4));
        Block(block, new(-3.5f, -0.5f, -4), new(-3, 3.5f, 4));
        Block(block, new(3, -0.5f, -4), new(3.5f, 3.5f, 4));
        Block(block, new(-3.5f, -0.5f, -4.5f), new(3.5f, 3.5f, -4));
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
        for (int face = 0; face < 6; face++)
        {
            var (first, second) = (passes[face].Light, passes[face + 6].Light);
            (first.Where(value => value >= 0).Average() / second.Where(value => value >= 0).Average())
                .Should().BeInRange(0.9f, 1.1f, "the first pass holds the light the second does on face {0}", face);
        }
        // A render texture drawn from the probe's place through each face's way holds its light.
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
        UnloadRenderTexture(texture);
        UnloadReflectionProbe(probe);
    }
}

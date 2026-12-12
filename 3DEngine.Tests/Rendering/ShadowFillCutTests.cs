using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// Draws a scene offscreen with the sun's fill leaving out the casters in the middle of the last
/// cascade, which no surface reads it at, and with the fill drawn whole, and reads the two frames
/// alike pixel for pixel, the fill left whole where a surface may read it there.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class ShadowFillCutTests : IDisposable
{
    private readonly TestFolder _folder = new("engine-fillcut-");
    private readonly int _validationErrorsBefore = GraphicsDevice.ValidationErrors.Count;
    private readonly List<(ModelMesh Mesh, ModelMaterial Material, Matrix4x4 World)> _drawn = [];
    private bool _sky;

    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
        _folder.Dispose();
    }

    [NeedsVulkanFact]
    public void A_Caster_In_The_Middle_Of_The_Last_Cascade_Is_Left_Out_Of_The_Fill_And_The_Frame_Keeps_Its_Pixels()
    {
        Open();
        Scene();

        var (cut, cutCalls) = Capture("cut");
        Renderer.FillCut.Should().BeTrue("every surface the frame draws lies within the last cascade's depth where its tile holds it alone");
        var (whole, wholeCalls) = Whole("whole");
        cutCalls.Should().BeLessThan(wholeCalls, "the floor and the pole lie in the middle of the last cascade, which no surface reads the fill at");
        cutCalls.Should().BeGreaterThan(0, "the far wall and the square before it lie past the last cascade, where the fill is read");
        Differing(cut, whole).Should().Be(0, "no surface reads the fill where the casters left out of it lie");

        SetShadowFill(false);
        var (unfilled, _) = Capture("unfilled");
        Differing(cut, unfilled).Should().BeGreaterThan(0, "the fill shadows the far wall, so the frames read the casters it holds");
    }

    [NeedsVulkanFact]
    public void The_Engines_Sky_Around_The_Eye_Is_No_Surface_The_Fill_Is_Read_At()
    {
        // The engine's sky is drawn with a shader of the engine's own on a cube a hundred units
        // out from the eye on every side, and the shader reads none of the sun's light.
        Open();
        SetEnvironmentMap(GenImageColor(256, 128, new Color(90, 140, 220)));
        Scene();
        _sky = true;

        var (cut, cutCalls) = Capture("sky cut");
        Renderer.FillCut.Should().BeTrue("the sky's shader reads none of the light, so its cube is no receiver");
        var (whole, wholeCalls) = Whole("sky whole");
        cutCalls.Should().BeLessThan(wholeCalls);
        Differing(cut, whole).Should().Be(0);
    }

    [NeedsVulkanFact]
    public void A_Surface_Past_The_Last_Cascades_Far_Plane_In_The_Middle_Of_Its_Tile_Draws_The_Fill_Whole()
    {
        // A box beyond the last cascade's depth range where its tile holds a point alone, which
        // reads the fill there since the cascade holds nothing of it.
        Open();
        Scene();
        Capture("fitted");
        Box(InLastCascade(0, 0, 1.5f), new Vector3(4));

        var (seen, calls) = Capture("beyond");
        Renderer.FillCut.Should().BeFalse("a surface past the last cascade's far plane reads the fill in the middle of its tile");
        var (whole, wholeCalls) = Whole("whole");
        calls.Should().Be(wholeCalls);
        Differing(seen, whole).Should().Be(0);
    }

    [NeedsVulkanFact]
    public void A_Mesh_Drawn_With_A_Program_Shader_That_Said_No_Reach_Draws_The_Fill_Whole_Until_It_Says_One()
    {
        Open();
        var shader = LoadShaderFromMemory("""
            import modelpass;

            [shader("vertex")]
            ModelVertexOutput vertexMain(float3 position : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0, ModelInstance instance)
            {
                return transformModelVertex(position, normal, uv, instance);
            }

            [shader("fragment")]
            float4 fragmentMain(ModelVertexOutput input) : SV_Target
            {
                return float4(lit(input.color.rgb, input), 1);
            }
            """, "reach.slang");
        SetShaderKeepsPositions(shader, true);
        Scene(pole: new ModelMaterial(new Color(160, 80, 60)) { Shader = shader });

        var (unsaid, _) = Capture("unsaid");
        Renderer.FillCut.Should().BeFalse("a program's shader that said no reach may read the light anywhere");
        var (unsaidWhole, _) = Whole("unsaid whole");
        Differing(unsaid, unsaidWhole).Should().Be(0);

        SetShaderLightReach(shader, 0);
        var (said, saidCalls) = Capture("said");
        Renderer.FillCut.Should().BeTrue("the shader reads the light at its own surface through lit");
        var (saidWhole, wholeCalls) = Whole("said whole");
        saidCalls.Should().BeLessThan(wholeCalls);
        Differing(said, saidWhole).Should().Be(0);

        SetShaderLightReach(shader, -1);
        Capture("taken back");
        Renderer.FillCut.Should().BeFalse("a negative reach takes the word back");
        UnloadShader(shader);
    }

    [NeedsVulkanFact]
    public void A_Steep_Face_Before_The_Last_Cascades_Near_Plane_Draws_The_Fill_Whole_Under_A_Sun_With_A_Width()
    {
        // With a width the fill's taps reach 25 of its texels from a point, and the cut keeps
        // them clear, so the scene keeps its pixels cut. Its texels are 3.8 units wide past a
        // shadow distance of 150, where 25 of them pass the last cascade's middle, so the shadows
        // reach 600 units. A tall thin wall before the last cascade's near plane, toward the sun,
        // reads the fill in the middle of the tile.
        Open();
        SetShadowSoftness(3);
        SetShadowDistance(600);
        Scene();

        var (cut, cutCalls) = Capture("soft cut");
        Renderer.FillCut.Should().BeTrue("every surface lies within the last cascade's depth");
        var (whole, wholeCalls) = Whole("soft whole");
        cutCalls.Should().BeLessThan(wholeCalls);
        Differing(cut, whole).Should().Be(0, "the taps of a point past the middle do not reach the casters left out");

        Box(InLastCascade(0, 0, -0.2f), new Vector3(0.5f, 20, 0.5f));
        var (near, _) = Capture("near");
        Renderer.FillCut.Should().BeFalse("a face before the last cascade's near plane reads the fill in the middle of its tile");
        var (nearWhole, _) = Whole("near whole");
        Differing(near, nearWhole).Should().Be(0);
    }

    private static ModelRenderer Renderer => GetApp().World.Resource<Engine.Renderer>().RenderWorld.Get<ModelRenderer>();

    private static readonly Camera3D Camera = new(new Vector3(0, 15, -20), new Vector3(0, 10, -200), Vector3.UnitY, 45);

    private static void Open()
    {
        var config = Config.Default.WithWindow("fill test", 160, 90) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        CreateDirectionalLight(Vector3.Normalize(new Vector3(0.3f, -0.5f, -1)), Color.White, 1, castsShadows: true);
    }

    // A floor with a pole on it eighty units before the camera, in the last cascade, and a wall
    // 680 units off with a square sixty units before it, whose shadow on the wall the fill alone
    // holds. Each is a mesh of its own, so each is a batch with a box of its own.
    private void Scene(ModelMaterial? pole = null)
    {
        Box(new Vector3(0, -0.1f, -100), new Vector3(30, 0.2f, 30), new Color(200, 200, 200));
        _drawn.Add((GenMeshCube(1, 1, 1), pole ?? new ModelMaterial(new Color(160, 80, 60)),
            Matrix4x4.CreateScale(1, 10, 1) * Matrix4x4.CreateTranslation(0, 5, -100)));
        Box(new Vector3(0, 100, -700), new Vector3(300, 300, 2), new Color(200, 200, 200));
        Box(new Vector3(-20, 110, -640), new Vector3(40, 40, 2), new Color(80, 120, 160));
    }

    private void Box(Vector3 middle, Vector3 size, Color? color = null) =>
        _drawn.Add((GenMeshCube(1, 1, 1), new ModelMaterial(color ?? Color.White), Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(middle)));

    // The place in the world at a point of the last cascade's clip space, as the frame drawn last
    // fitted it against the frame's origin.
    private static Vector3 InLastCascade(float x, float y, float z)
    {
        var shadow = GetApp().World.Resource<Engine.Renderer>().RenderWorld.Get<FrameShadow>();
        Matrix4x4.Invert(shadow.Cascades[^1].ViewProjection, out var inverse).Should().BeTrue();
        var at = Vector4.Transform(new Vector4(x, y, z, 1), inverse);
        return shadow.Origin.AsVector3 + new Vector3(at.X, at.Y, at.Z) / at.W;
    }

    // The frame with the fill drawn whole, and its calls, the cut put back after it.
    private (Color[] Pixels, int FillCalls) Whole(string name)
    {
        Renderer.CutsFill = false;
        var whole = Capture(name);
        Renderer.FillCut.Should().BeFalse();
        Renderer.CutsFill = true;
        return whole;
    }

    // Draws frames until the capture asked for in the first has been written, and answers its
    // pixels and the calls the fill took in the last frame.
    private (Color[] Pixels, int FillCalls) Capture(string name)
    {
        var path = Path.Combine(_folder.Path, name + ".png");
        for (int frame = 0; frame < 10 && !File.Exists(path); frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Camera);
            foreach (var (mesh, material, world) in _drawn) DrawMesh(mesh, material, world);
            if (_sky) DrawSkybox();
            EndMode3D();
            if (frame == 0) TakeScreenshot(path);
            EndDrawing();
        }
        File.Exists(path).Should().BeTrue("the capture is written once its frame has finished on the GPU");
        GraphicsDevice.ValidationErrors.Skip(_validationErrorsBefore).Should().BeEmpty("the validation layer, where it runs, reports nothing wrong with the frames drawn");
        return (LoadImageColors(LoadImage(path)), Renderer.CallsByPass.GetValueOrDefault("fill cascade"));
    }

    private static int Differing(Color[] a, Color[] b)
    {
        a.Length.Should().Be(b.Length);
        return a.Where((color, i) => !color.Equals(b[i])).Count();
    }
}

using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering.Models;

/// <summary>
/// A mesh of many triangles drawn once, which each pass draws as the runs of its indices it sees,
/// read against the same mesh drawn whole.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class MeshPartsTests : IDisposable
{
    private readonly TestFolder _folder = new("engine-parts-");
    private readonly int _validationErrorsBefore = GraphicsDevice.ValidationErrors.Count;

    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
        _folder.Dispose();
    }

    // A run of floor from x0 along x by width and four units across z, of a part's triangles, in
    // quads a 16th of a unit along x and the rest across, every quad's corners at the fourth and
    // fifth of every eight along x from the origin raised into a ridge whose shadow falls on the
    // floor beside it. Each quad has its four corners and its normal.
    private static void Ridges(List<ModelVertex> vertices, List<uint> indices, float x0, float width)
    {
        const float step = 1 / 16f;
        var along = (int)(width / step);
        var across = GpuMeshes.PartTriangles / 2 / along;
        var first = (int)MathF.Round(x0 / step);
        static float Height(int i) => ((i % 8) + 8) % 8 is 3 or 4 ? 0.3f : 0;
        for (int i = 0; i < along; i++)
            for (int k = 0; k < across; k++)
            {
                var (xa, xb) = (x0 + step * i, x0 + step * (i + 1));
                var (za, zb) = (-2 + 4f * k / across, -2 + 4f * (k + 1) / across);
                Vector3[] corners = [new(xa, Height(first + i), za), new(xa, Height(first + i), zb), new(xb, Height(first + i + 1), zb), new(xb, Height(first + i + 1), za)];
                var normal = Vector3.Normalize(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]));
                var at = (uint)vertices.Count;
                foreach (var corner in corners) vertices.Add(new ModelVertex(corner, normal, Vector2.Zero));
                indices.AddRange([at, at + 1, at + 2, at, at + 2, at + 3]);
            }
    }

    // The floor of three groups of runs turned half a turn about y, so each pass takes its planes
    // into the mesh's space by a matrix that turns them. The first group lies before the camera,
    // the second 40 units off along x, outside its view and the nearest cascade's box, and the
    // third half before the camera and half 40 units off. It is drawn once, or with a copy of it
    // far down the sun's way, past the camera's far plane, where it shadows nothing seen. Its first
    // frame's picture and the calls each pass made.
    private (Color[] Picture, Dictionary<string, int> Calls) Drawn(bool copied)
    {
        var config = Config.Default.WithWindow("parts test", 160, 120) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        var sun = Vector3.Normalize(new Vector3(1, -1.5f, 0.3f));
        CreateDirectionalLight(sun, Color.White, 1, castsShadows: true);
        var (vertices, indices) = (new List<ModelVertex>(), new List<uint>());
        for (int i = 0; i < 8; i++) Ridges(vertices, indices, -2 + i / 4f, 1 / 4f);
        for (int i = 0; i < 8; i++) Ridges(vertices, indices, 38 + i / 4f, 1 / 4f);
        for (int i = 0; i < 8; i++) Ridges(vertices, indices, (i < 4 ? 0 : 36) + i / 2f, 1 / 2f);
        var floor = UploadMesh([.. vertices], [.. indices]);
        var material = new ModelMaterial(Color.White);
        var world = Matrix4x4.CreateRotationY(MathF.PI);
        var camera = new Camera3D(new Vector3(0, 4, 3), Vector3.Zero, Vector3.UnitY, 50);
        var path = Path.Combine(_folder.Path, (copied ? "whole" : "parts") + ".png");
        for (int frame = 0; frame < 10 && !File.Exists(path); frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawMesh(floor, material, world);
            if (copied) DrawMesh(floor, material, world * Matrix4x4.CreateTranslation(sun * 20_000));
            EndMode3D();
            if (frame == 0) TakeScreenshot(path);
            EndDrawing();
        }
        File.Exists(path).Should().BeTrue("the capture is written once its frame has finished on the GPU");
        GraphicsDevice.ValidationErrors.Skip(_validationErrorsBefore).Should().BeEmpty("the validation layer, where it runs, reports nothing wrong with the frames drawn");
        var calls = GetApp().World.Resource<Engine.Renderer>().RenderWorld.Get<ModelRenderer>().CallsByPass.ToDictionary();
        var picture = LoadImageColors(LoadImage(path));
        UnloadMesh(floor);
        CloseWindow();
        UseApp(null);
        return (picture, calls);
    }

    [NeedsVulkanFact]
    public void A_Mesh_Drawn_Once_Is_Drawn_As_The_Runs_Each_Pass_Sees_In_The_Picture_It_Draws_Whole()
    {
        var (parts, partCalls) = Drawn(copied: false);
        var (whole, wholeCalls) = Drawn(copied: true);
        string Read(Dictionary<string, int> calls) => string.Join(", ", calls.Select(c => $"{c.Key} {c.Value}"));

        partCalls.GetValueOrDefault("camera").Should().Be(2, $"the camera's pass draws the first group whole and the third's runs it sees, {Read(partCalls)}");
        partCalls.GetValueOrDefault("cascade 0").Should().Be(2, $"the nearest cascade leaves out the runs outside its box, {Read(partCalls)}");
        wholeCalls.GetValueOrDefault("camera").Should().Be(1, $"a mesh drawn twice is drawn whole in one call, {Read(wholeCalls)}");
        wholeCalls.GetValueOrDefault("cascade 0").Should().Be(1, $"a mesh drawn twice is drawn whole in one call, {Read(wholeCalls)}");
        parts.Count(c => c.R > 60).Should().BeGreaterThan(parts.Length / 4, "the sun lights the floor across the picture");
        // The picture's middle row across the floor, lit and dark, the ridges' shadows dark bands
        // on it.
        var row = new string([.. parts.Skip(60 * 160).Take(160).Select(c => c.R > 60 ? '#' : '.')]).Trim('.');
        row.Split('#', StringSplitOptions.RemoveEmptyEntries).Length.Should().BeGreaterThan(2, $"the ridges' shadows fall on the floor in bands, {row}");
        Enumerable.Range(0, parts.Length).Count(i => parts[i] != whole[i]).Should().Be(0, "the runs a pass leaves out draw nothing it holds");
    }
}

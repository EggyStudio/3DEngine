using System.Numerics;
using FluentAssertions;

namespace Engine.Tests.Rendering.Models;

/// <summary>
/// The test the model and shadow passes leave a block of instances out by, the four side planes
/// of a view, which keeps what a view shows and leaves out what lies wholly to a side of it, and
/// for a light's pass its near and far planes, past which the GPU clips what is drawn anyway, and
/// for a mesh drawn in parts its box in its own space and the runs of its triangles.
/// </summary>
[Trait("Category", "Unit")]
public class ViewCullingTests
{
    private static readonly Vector3 Half = new(0.5f);

    // A camera at the origin looking down -Z, as Camera3D builds its view and projection.
    private static readonly Matrix4x4 Camera =
        Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY) *
        Matrix4x4.CreatePerspectiveFieldOfView(float.DegreesToRadians(60), 16 / 9f, 0.1f, 100);

    private static bool Seen(Matrix4x4 view, Vector3 at) => ModelRenderer.Seen(view, at - Half, at + Half);

    [Fact]
    public void A_Camera_Sees_A_Box_In_Front_And_Leaves_Out_One_Behind_Or_Wholly_Aside()
    {
        Seen(Camera, new Vector3(0, 0, -10)).Should().BeTrue();
        Seen(Camera, new Vector3(0, 0, 10)).Should().BeFalse("it is behind the camera");
        Seen(Camera, new Vector3(100, 0, -10)).Should().BeFalse("it is far to the right of the view");
        Seen(Camera, new Vector3(0, -100, -10)).Should().BeFalse("it is far below the view");
    }

    [Fact]
    public void A_Box_The_Edge_Of_A_View_Crosses_Is_Seen()
    {
        // At 10 units the view's right edge is about 10 * tan(30) * 16 / 9, a little over 10.2.
        ModelRenderer.Seen(Camera, new Vector3(9, -1, -11), new Vector3(12, 1, -9)).Should().BeTrue();
    }

    [Fact]
    public void A_Box_Lies_Inside_Across_Or_Outside_A_View()
    {
        ModelRenderer.SideOf(Camera, new Vector3(-1, -1, -11), new Vector3(1, 1, -9)).Should().Be(ModelRenderer.BoxSide.Inside);
        ModelRenderer.SideOf(Camera, new Vector3(9, -1, -11), new Vector3(12, 1, -9)).Should().Be(ModelRenderer.BoxSide.Across, "the view's right edge crosses it");
        ModelRenderer.SideOf(Camera, new Vector3(-1, -1, 9), new Vector3(1, 1, 11)).Should().Be(ModelRenderer.BoxSide.Outside, "it is behind the camera");
        ModelRenderer.SideOf(Camera, new Vector3(-1, -1, -500), new Vector3(1, 1, -490)).Should().Be(ModelRenderer.BoxSide.Inside, "a camera's pass leaves near and far to the depth test");
    }

    [Fact]
    public void A_Box_In_A_Meshs_Space_Lies_Inside_Across_Or_Outside_The_View_Where_The_Meshs_Matrix_Places_It()
    {
        ModelRenderer.BoxSide Side(Matrix4x4 world, Vector3 min, Vector3 max) => ModelRenderer.SideOf(Camera, world, min, max);
        var turned = Matrix4x4.CreateRotationY(MathF.PI);

        Side(Matrix4x4.Identity, new Vector3(-1, -1, -11), new Vector3(1, 1, -9)).Should().Be(ModelRenderer.BoxSide.Inside);
        Side(Matrix4x4.Identity, new Vector3(9, -1, -11), new Vector3(12, 1, -9)).Should().Be(ModelRenderer.BoxSide.Across, "the view's right edge crosses it");
        Side(Matrix4x4.Identity, new Vector3(-1, -1, 9), new Vector3(1, 1, 11)).Should().Be(ModelRenderer.BoxSide.Outside, "it is behind the camera");
        Side(turned, new Vector3(-1, -1, 9), new Vector3(1, 1, 11)).Should().Be(ModelRenderer.BoxSide.Inside, "half a turn places it before the camera");
        Side(turned, new Vector3(-12, -1, 9), new Vector3(-9, 1, 11)).Should().Be(ModelRenderer.BoxSide.Across, "half a turn places it across the right edge");
        Side(turned, new Vector3(-1, -1, -11), new Vector3(1, 1, -9)).Should().Be(ModelRenderer.BoxSide.Outside, "half a turn places it behind the camera");
    }

    [Fact]
    public void A_Box_In_A_Meshs_Space_Is_Found_Against_A_Lights_Near_And_Far_Planes()
    {
        // A sun straight down whose box reaches from 50 units above the origin to 50 below it.
        var light = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitY, -Vector3.UnitZ) *
                    Matrix4x4.CreateOrthographicOffCenter(-10, 10, -10, 10, -50, 50);
        var (above, low) = (Matrix4x4.CreateTranslation(0, 60, 0), Matrix4x4.CreateTranslation(0, -49.8f, 0));

        ModelRenderer.SideOf(light, Matrix4x4.Identity, -Half, Half, light: true).Should().Be(ModelRenderer.BoxSide.Inside);
        ModelRenderer.SideOf(light, low, -Half, Half, light: true).Should().Be(ModelRenderer.BoxSide.Across, "the far plane crosses it");
        ModelRenderer.SideOf(light, above, -Half, Half, light: true).Should().Be(ModelRenderer.BoxSide.Outside, "it lies before the near plane, which the GPU clips it by");
        ModelRenderer.SideOf(light, above, -Half, Half, light: true, clipsNear: false).Should().Be(ModelRenderer.BoxSide.Inside,
            "a shadow map that clamps depth draws a caster before its near plane onto it");
    }

    [Fact]
    public void A_Box_Past_The_Far_Plane_Is_Still_Drawn_Since_Only_The_Sides_Cull()
    {
        Seen(Camera, new Vector3(0, 0, -500)).Should().BeTrue("near and far are left to the depth test");
    }

    [Fact]
    public void A_Shadow_Box_Keeps_What_Lies_Along_The_Light_And_Leaves_Out_What_Lies_Beside_It()
    {
        // A sun straight down over a box 20 units across, as a cascade is fitted.
        var light = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitY, -Vector3.UnitZ) *
                    Matrix4x4.CreateOrthographicOffCenter(-10, 10, -10, 10, -50, 50);

        Seen(light, new Vector3(0, 0, 0)).Should().BeTrue();
        Seen(light, new Vector3(3, 400, -3)).Should().BeTrue("a caster high above, toward the light, still throws its shadow in");
        Seen(light, new Vector3(30, 0, 0)).Should().BeFalse("it is beside the box");
    }

    [Fact]
    public void A_Lights_Pass_Leaves_Out_A_Box_Past_Its_Far_Plane_Or_Before_Its_Near_One_And_Keeps_One_Across_Either()
    {
        // A sun straight down whose box reaches from 50 units above the origin to 50 below it.
        var light = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitY, -Vector3.UnitZ) *
                    Matrix4x4.CreateOrthographicOffCenter(-10, 10, -10, 10, -50, 50);
        bool ByLight(Vector3 at) => ModelRenderer.Seen(light, at - Half, at + Half, light: true);

        ByLight(new Vector3(0, 0, 0)).Should().BeTrue();
        ByLight(new Vector3(0, 49.8f, 0)).Should().BeTrue("the near plane crosses it");
        ByLight(new Vector3(0, -49.8f, 0)).Should().BeTrue("the far plane crosses it");
        ByLight(new Vector3(0, -60, 0)).Should().BeFalse("it lies past the far plane, where its shadow could fall on nothing the box holds");
        ByLight(new Vector3(0, 60, 0)).Should().BeFalse("it lies before the near plane, which the GPU clips it by");
        Seen(light, new Vector3(0, -60, 0)).Should().BeTrue("a camera's pass leaves near and far to the depth test");

        // A shadow map that clamps depth draws a caster before its near plane onto it.
        bool ByClampingLight(Vector3 at) => ModelRenderer.Seen(light, at - Half, at + Half, light: true, clipsNear: false);
        ByClampingLight(new Vector3(0, 60, 0)).Should().BeTrue("a caster nearer the light than the box still shadows what the box holds");
        ByClampingLight(new Vector3(0, 400, 0)).Should().BeTrue();
        ByClampingLight(new Vector3(0, -60, 0)).Should().BeFalse("past the far plane it still shadows nothing the box holds");
        ByClampingLight(new Vector3(30, 60, 0)).Should().BeFalse("beside the box it is left out as before");
    }

    [Fact]
    public void A_Mesh_Is_In_Runs_Of_A_Parts_Triangles_Each_In_The_Box_Around_The_Positions_It_Reads_And_In_Groups_Of_Runs()
    {
        // Nine runs and a half of a part's triangles, the triangle t at t along x, its corners
        // rising in y and sinking in z.
        var (run, size) = ((uint)GpuMeshes.PartTriangles * 3, GpuMeshes.PartTriangles);
        var triangles = size * 19 / 2;
        var vertices = new ModelVertex[triangles * 3];
        var indices = new uint[triangles * 3];
        for (int i = 0; i < indices.Length; i++)
        {
            vertices[i] = new ModelVertex(new Vector3(i / 3, i % 3, -(i % 3)), Vector3.UnitY, Vector2.Zero);
            indices[i] = (uint)i;
        }

        var (runs, groups) = GpuMeshes.PartsOf(vertices, indices)!;
        runs.Select(p => p.FirstIndex).Should().Equal(Enumerable.Range(0, 10).Select(p => (uint)p * run));
        runs.Select(p => p.IndexCount).Should().Equal([.. Enumerable.Repeat(run, 9), run / 2]);
        runs[1].Min.Should().Be(new Vector3(size, 0, -2));
        runs[1].Max.Should().Be(new Vector3(2 * size - 1, 2, 0));
        runs[9].Max.X.Should().Be(triangles - 1, "the last run holds the rest");
        GpuMeshes.RunsInGroup.Should().Be(8);
        groups.Select(p => p.FirstIndex).Should().Equal(0, 8 * run);
        groups.Select(p => p.IndexCount).Should().Equal(8 * run, run + run / 2);
        groups[0].Max.Should().Be(new Vector3(8 * size - 1, 2, 0));
        groups[1].Min.Should().Be(new Vector3(8 * size, 0, -2), "a group's box is the box around its runs'");
        GpuMeshes.PartsOf(vertices, indices[..(int)run]).Should().BeNull("a mesh of one run is drawn whole");
        indices[5] = (uint)vertices.Length;
        GpuMeshes.PartsOf(vertices, indices).Should().BeNull("a mesh with an index past its vertices is drawn whole, as the device reads it");
    }

    [Theory]
    [InlineData(0f, 0f, true)]
    [InlineData(0.7f, 0f, true)]
    [InlineData(0.7f, 0.01f, false)]
    [InlineData(0f, -0.01f, false)]
    public void A_Mesh_Is_Flat_Where_Every_Vertex_Lies_In_One_Plane(float turned, float raised, bool flat)
    {
        // A grid of five by five about a place away from the origin, turned about an axis of no
        // world plane, its last vertex raised off it, after two vertices at one place and a third
        // on the line through the first and the fourth, which name no plane.
        var place = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1, 2, 3)), turned) * Matrix4x4.CreateTranslation(20, -7, 11);
        Vector3[] grid = [new(0, 0, 0), new(0, 0, 0), .. Enumerable.Range(0, 25).Select(i => new Vector3(i % 5, i == 24 ? raised : 0, i / 5))];
        var vertices = grid.Select(p => new ModelVertex(Vector3.Transform(p, place), Vector3.UnitY, Vector2.Zero)).ToArray();

        GpuMeshes.IsFlat(vertices).Should().Be(flat);
        GpuMeshes.IsFlat([]).Should().BeTrue("a mesh with no face hides nothing");
    }
}

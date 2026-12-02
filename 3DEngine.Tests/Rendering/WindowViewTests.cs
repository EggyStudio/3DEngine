using System.Numerics;
using FluentAssertions;

namespace Engine.Tests.Rendering;

/// <summary>The window's camera as the effects read it far from the world's origin, worked on the CPU with no device.</summary>
[Trait("Category", "Unit")]
public sealed class WindowViewTests
{
    // The window's camera at a place, looking down at a point before it, with the eye noted or not.
    private static WindowView View(Vector3 at, bool noted)
    {
        var camera = new Camera3D(at + new Vector3(0, 2.5f, 5.5f), at + new Vector3(0, 0.5f, 0), Vector3.UnitY, 60);
        var projection = camera.ProjectionMatrix(16f / 9);
        return new WindowView(camera.View * projection, camera.Position) { Turned = noted ? camera.TurnedView * projection : null };
    }

    [Fact]
    public void A_Camera_Moved_A_Unit_Far_Out_Is_Not_The_Same_Camera_Where_No_Eye_Was_Noted()
    {
        var at = new Vector3(1140736, 0, 285696);
        var still = View(at, noted: false);
        still.Same(View(at, noted: false)).Should().BeTrue("a camera standing still is the same camera");
        // The view-projection's translations are of the world's size, so a move of a unit is a
        // millionth of each, inside a tolerance relative to the entry.
        still.Same(View(at + Vector3.UnitZ, noted: false)).Should().BeFalse("the camera moved a unit, which temporal antialiasing reprojects by");
        View(at, noted: true).Same(View(at + Vector3.UnitZ, noted: true)).Should().BeFalse();
    }

    [Fact]
    public void Two_Cameras_Whose_View_Projections_Are_One_Matrix_Keep_Neither_Eye()
    {
        // Two eyes a float's step apart at 1,140,736, an eighth, can give one view-projection, its
        // translations of the world's size rounded alike, and the eye noted last would serve both
        // cameras' draws.
        var one = View(new Vector3(1140736, 0, 285696), noted: true);
        var eye = new ViewEye(one.Eye, one.Turned!.Value);
        var draws = new ModelDrawList();
        draws.NoteEye(one.ViewProjection, eye);
        draws.NoteEye(one.ViewProjection, eye);
        draws.EyeOf(one.ViewProjection).Should().Be(eye, "a camera noted twice keeps its eye");
        draws.NoteEye(one.ViewProjection, eye with { Eye = one.Eye with { X = MathF.BitIncrement(one.Eye.X) } });
        draws.EyeOf(one.ViewProjection).Should().BeNull("two cameras noted with one matrix keep neither eye");
    }
}

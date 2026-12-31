using System.Numerics;
using FluentAssertions;
using RadianceCascades;

namespace Engine.Tests.Rendering;

/// <summary>
/// The meshes that move in the voxel store, each filled once and then a copy where it is drawn.
/// </summary>
[Trait("Category", "Unit")]
public sealed class VoxelMoversTests
{
    private static readonly ModelVertex[] CubeVertices =
        [.. Enumerable.Range(0, 8).Select(i => new ModelVertex(new Vector3(i & 1, i >> 1 & 1, i >> 2) - new Vector3(0.5f), Vector3.UnitY, Vector2.Zero))];
    private static readonly uint[] CubeIndices = [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5];

    private static readonly Vector3[] Corners =
        [.. Enumerable.Range(0, GpuVoxelStore.Form.Levels).Select(l => new Vector3(-GpuVoxelStore.Form.Side / 2 * GpuVoxelStore.Form.CellOf(l)))];

    private static VoxelScene.Copy Cube(float x, float color = 0.5f) =>
        new(1, CubeVertices, CubeIndices, Matrix4x4.CreateTranslation(x, 0.5f, 0), new Vector3(color), 1, false);

    // A frame's work, with the copies laid out about an eye at the middle.
    private static VoxelWork? Frame(VoxelMovers movers, long frame, bool refills, params VoxelScene.Copy[] drawn)
    {
        movers.Take(drawn, refills, frame);
        var work = movers.Next()?.Work;
        movers.Stand(Vector3.Zero, Corners);
        return work;
    }

    [Fact]
    public void A_Mesh_That_Moves_Is_Filled_Once_And_Its_Copy_Goes_On_With_It()
    {
        var movers = new VoxelMovers(GpuVoxelStore.Form);
        var filled = Frame(movers, 0, false, Cube(0))!;
        filled.Batch.OfThings.Should().BeTrue("the mesh is filled in a space of its own");
        filled.Batch.ChunkCount.Should().Be(filled.Batch.LevelCount, "its few triangles go over each width it is held at");
        for (int frame = 1; frame <= 20; frame++) Frame(movers, frame, false, Cube(0.1f * frame)).Should().BeNull("a copy that moves fills nothing");
        movers.Copies.Standing.Should().Be(1, "one copy went on through all the frames");
        Frame(movers, 21, false);
        (movers.Copies.Standing, movers.Read).Should().Be((0, true), "the light is still to let the cells on it go");
        Frame(movers, 1000, false)!.Batch.ChunkCount.Should().Be(0, "a mesh long gone gives its pages back");
        (movers.Read, movers.Next() is null).Should().Be((false, true), "and nothing is left of it");
    }

    [Fact]
    public void Copies_Of_One_Mesh_Are_Told_Apart_By_Where_They_Stood()
    {
        var movers = new VoxelMovers(GpuVoxelStore.Form);
        Frame(movers, 0, false, Cube(0), Cube(10), Cube(20)).Should().NotBeNull();
        Frame(movers, 1, false, Cube(0), Cube(10), Cube(20)).Should().BeNull();
        var changes = new VoxelLightChanges(GpuVoxelStore.Form);
        Turn(movers, changes);
        // The first comes to rest and is drawn as one that moves no more.
        Frame(movers, 2, true, Cube(10.5f), Cube(20.5f));
        movers.Copies.Standing.Should().Be(3, "the copy stands for the mesh until the store is filled where it rests");
        var boxes = Turn(movers, changes);
        boxes.Should().HaveCount(2, "the two that went on are named to the light").And.OnlyContain(box => box.High.X - box.Low.X < 2, "each half a unit on from its own place");
        Frame(movers, 3, false, Cube(10.5f), Cube(20.5f));
        movers.Copies.Standing.Should().Be(2, "and then goes");
    }

    // The boxes the light is told of, and the frames of the turn done with.
    private static List<VoxelLightBox> Turn(VoxelMovers movers, VoxelLightChanges changes)
    {
        List<VoxelLightBox> boxes = [];
        for (int frame = 0; frame < 8; frame++)
        {
            movers.Copies.Tell(changes);
            if (changes.Next(Corners, null, new Vector3?[VoxelLightShape.Lamps]) is { } turn && boxes.Count == 0) boxes = [.. turn.Boxes];
        }
        return boxes;
    }

    [Fact]
    public void A_Thing_Is_Filled_Again_Where_A_Pool_Had_No_Room_And_Where_The_Store_Let_All_Go()
    {
        var movers = new VoxelMovers(GpuVoxelStore.Form);
        var work = Frame(movers, 0, false, Cube(0));
        for (int refusal = 0; refusal < 3; refusal++)
        {
            movers.Refuse(work!);
            work = Frame(movers, 1 + refusal, false, Cube(0));
            work.Should().NotBeNull("a refused thing is asked for again");
        }
        movers.LostAnew().Should().Be(0, "it may find room yet");
        movers.Refuse(work!);
        Frame(movers, 9, false, Cube(0)).Should().BeNull("but not without end");
        (movers.LostAnew(), movers.LostAnew()).Should().Be((1, 0), "and is told of once as lost");
        movers.Forget();
        Frame(movers, 10, false, Cube(0)).Should().NotBeNull("a store that let all it held go is filled with it again");
    }

    [Fact]
    public void A_Color_That_Goes_Up_And_Down_Fills_A_Mesh_A_Few_Times_Alone()
    {
        var movers = new VoxelMovers(GpuVoxelStore.Form);
        var fills = 0;
        for (int frame = 0; frame < 2000; frame++)
            if (Frame(movers, frame, false, Cube(0, 0.5f + 0.4f * MathF.Sin(0.01f * frame))) is not null) fills++;
        fills.Should().BeInRange(20, 40, "looks a step apart are one thing");
    }
}

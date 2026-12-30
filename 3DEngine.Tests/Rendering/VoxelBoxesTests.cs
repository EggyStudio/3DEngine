using System.Numerics;
using FluentAssertions;
using RadianceCascades;
using Xunit.Abstractions;

namespace Engine.Tests.Rendering;

/// <summary>
/// The boxes of the voxel store's levels as they follow an eye, what each frame asks to be filled
/// followed by hand from entry to entry.
/// </summary>
[Trait("Category", "Unit")]
public sealed class VoxelBoxesTests(ITestOutputHelper output)
{
    private static readonly VoxelStoreShape Shape = GpuVoxelStore.Form;
    private static readonly int Across = Shape.Side / VoxelStoreShape.RegionCells;

    private static readonly ModelVertex[] CubeVertices =
        [.. Enumerable.Range(0, 8).Select(i => new ModelVertex(new Vector3(i & 1, i >> 1 & 1, i >> 2) - new Vector3(0.5f), Vector3.UnitY, Vector2.Zero))];
    private static readonly uint[] CubeIndices = [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5];

    private static VoxelScene.Copy Cube(Vector3 middle, Vector3 size) =>
        new(1, CubeVertices, CubeIndices, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(middle), new Vector3(0.5f), 1, false);

    // A long floor with a row of blocks beside the eye's way.
    private static List<VoxelScene.Copy> Street() =>
        [Cube(new(0, -0.5f, 0), new(400, 1, 400)), .. Enumerable.Range(-20, 41).SelectMany(i => new[] { Cube(new(5 * i, 1.5f, 4), new(2, 3, 2)), Cube(new(5 * i, 1, -5), new(1, 2, 3)) })];

    // What the entries of a store hold, each by the level and the place of its region and the
    // eighths filled, as the frames' work leaves them.
    private sealed class Entries
    {
        private readonly Dictionary<int, (int Level, VoxelPlace Place, int Eighths)> _held = [];

        public int Filled { get; private set; }

        public void Take(VoxelBoxes boxes, VoxelWork work)
        {
            if (work.Clears) _held.Clear();
            var (levels, regions) = (work.Batch.Uints(), work.Batch.Regions());
            for (int r = 0; r < work.Batch.RegionCount; r++)
            {
                var row = regions.AsSpan(r * VoxelBatch.RegionUints, VoxelBatch.RegionUints);
                var level = levels.AsSpan(VoxelBatch.LevelAt + VoxelBatch.LevelUints * (int)row[2], VoxelBatch.LevelUints);
                var side = VoxelStoreShape.RegionCells * BitConverter.UInt32BitsToSingle(level[0]);
                var corner = VoxelPlace.Of(new Vector3(BitConverter.UInt32BitsToSingle(level[1]), BitConverter.UInt32BitsToSingle(level[2]),
                    BitConverter.UInt32BitsToSingle(level[3])) + new Vector3(side / 2), side);
                var named = (Level: (int)level[4] / Shape.LevelRegions, Place: corner + VoxelPlace.At((int)row[1], Across));
                var eighths = (int)(row[3] & 255);
                if ((row[3] & 256) == 0 && _held.TryGetValue((int)row[0], out var before))
                {
                    (before.Level, before.Place).Should().Be(named, "an eighth is added to the region its entry holds");
                    eighths |= before.Eighths;
                }
                _held[(int)row[0]] = (named.Level, named.Place, eighths);
                Filled++;
            }
            foreach (var stride in work.Strides)
            {
                var (top, beside, by) = (stride.Level * Shape.LevelRegions, boxes.Beside(stride.Level), stride.Up ? 1 : -1);
                var moved = new Dictionary<int, (int, VoxelPlace, int)>();
                for (int p = 0; p < Shape.LevelRegions; p++)
                {
                    var place = VoxelPlace.At(p, Across);
                    var from = place + VoxelPlace.Along(stride.Axis, by);
                    var (u, v) = stride.Axis == 0 ? (place.Y, place.Z) : stride.Axis == 1 ? (place.X, place.Z) : (place.X, place.Y);
                    if (_held.TryGetValue(from.Within(Across) ? top + from.In(Across) : beside + u + Across * v, out var held)) moved[top + p] = held;
                }
                for (int p = 0; p < Shape.LevelRegions; p++) _held.Remove(top + p);
                for (int p = 0; p < Across * Across; p++) _held.Remove(beside + p);
                foreach (var (entry, held) in moved) _held[entry] = held;
            }
        }

        // Every region a ray may read that a triangle reaches is held whole at its own entry, and
        // no entry holds another place's.
        public void Hold(VoxelBoxes boxes, VoxelScene scene, string when)
        {
            for (int l = 0; l < Shape.Levels; l++)
            {
                var side = VoxelStoreShape.RegionCells * Shape.CellOf(l);
                var corner = VoxelPlace.Of(boxes.Corners[l] + new Vector3(side / 2), side);
                var regions = Enumerable.Range(0, Shape.LevelRegions).Select(p => new VoxelRegion(VoxelPlace.At(p, Across) + corner)).ToList();
                scene.Reach(regions, side, Shape.CellOf(l));
                for (int p = 0; p < regions.Count; p++)
                {
                    var stands = _held.TryGetValue(l * Shape.LevelRegions + p, out var held);
                    if (stands) (held.Level, held.Place).Should().Be((l, regions[p].Place), "an entry holds its own place {0}", when);
                    var low = regions[p].Place.AsVector3 * side;
                    var under = l > 0 && Vector3.Max(low, boxes.Corners[l - 1]) == low
                        && Vector3.Min(low + new Vector3(side), boxes.Corners[l - 1] + new Vector3(side / 2 * Across)) == low + new Vector3(side);
                    if (regions[p].Groups.Count > 0 && !under)
                        (stands ? held.Eighths : 0).Should().Be(VoxelRegion.Whole, "level {0} holds the region at {1} {2}", l, regions[p].Place, when);
                }
            }
        }
    }

    private static int FillFirst(VoxelBoxes boxes, VoxelScene scene, Entries entries, Vector3 eye)
    {
        for (int frame = 1; frame < 200; frame++)
        {
            if (boxes.Next(scene, eye) is { } work) entries.Take(boxes, work);
            if (boxes.Shown) return frame;
        }
        throw new InvalidOperationException("The levels were not filled in 200 frames.");
    }

    [Theory]
    [InlineData(0.02f)]
    [InlineData(0.1f)]
    [InlineData(0.4f)]
    [InlineData(1.5f)]
    public void Every_Region_A_Ray_May_Read_Is_Filled_As_The_Boxes_Follow_The_Eye(float speed)
    {
        var scene = new VoxelScene(Street());
        var (boxes, entries, eye) = (new VoxelBoxes(Shape), new Entries(), new Vector3(-20, 1.7f, 0));
        output.WriteLine($"filled in {FillFirst(boxes, scene, entries, eye)} frames");
        entries.Hold(boxes, scene, "once filled");
        var way = Vector3.Normalize(new Vector3(1, 0.08f, 0.35f)) * speed;
        var most = 0.0;
        for (int frame = 0; frame < 300; frame++)
        {
            eye += way;
            if (boxes.Next(scene, eye) is { } work)
            {
                work.Clears.Should().BeFalse("no walk empties the store");
                entries.Take(boxes, work);
                if (work.Batch.RegionCount > 1) most = Math.Max(most, work.Pieces);
            }
            boxes.Uncovered.Should().Be(0, "every region a ray may read is filled in frame {0}", frame);
            if (frame % 20 == 0) entries.Hold(boxes, scene, $"in frame {frame}");
        }
        entries.Hold(boxes, scene, "at the end");
        output.WriteLine($"{boxes.Strides} steps, {entries.Filled} regions, {most:0} pieces in the fullest frame");
        most.Should().BeLessThanOrEqualTo(VoxelBoxes.MostPieces, "a frame cuts no more than its share");
        boxes.Strides.Should().BeGreaterThan(speed * 300 > 8 ? 1 : 0, "the boxes step as the eye goes");
        for (int l = 0; l < Shape.Levels; l++)
        {
            var wide = Shape.Side * Shape.CellOf(l);
            var off = Vector3.Abs(eye - boxes.Corners[l] - new Vector3(wide / 2)) / (wide / Across);
            Math.Max(off.X, Math.Max(off.Y, off.Z)).Should().BeLessThan(1.7f, "level {0} stands about the eye", l);
        }
    }

    [Fact]
    public void An_Eye_That_Jumps_Has_Every_Level_Filled_Anew()
    {
        var scene = new VoxelScene(Street());
        var (boxes, entries) = (new VoxelBoxes(Shape), new Entries());
        FillFirst(boxes, scene, entries, new(-60, 1.7f, 0));
        var work = boxes.Next(scene, new(60, 1.7f, 0));
        work!.Clears.Should().BeTrue("the store is emptied");
        boxes.Shown.Should().Be(work.After.LevelCount > 0);
        entries.Take(boxes, work);
        if (!boxes.Shown) FillFirst(boxes, scene, entries, new(60, 1.7f, 0));
        entries.Hold(boxes, scene, "after the jump");
    }

    [Fact]
    public void A_Mesh_That_Goes_And_One_That_Comes_Have_The_Regions_About_Them_Filled_Again_Where_They_Stand()
    {
        var before = Street();
        var scene = new VoxelScene(before);
        var (boxes, entries, eye) = (new VoxelBoxes(Shape), new Entries(), new Vector3(0, 1.7f, 0));
        FillFirst(boxes, scene, entries, eye);
        for (int frame = 0; frame < 5; frame++) boxes.Next(scene, eye).Should().BeNull("a store about an eye at rest stands as it is");
        List<VoxelScene.Copy> after = [.. before.Skip(1).Where((_, i) => i != 40), before[0], Cube(new(1, 6, 1), new(1))];
        var changed = VoxelScene.Between(before, after);
        changed.Should().HaveCount(2, "one mesh goes and one comes, whatever order the others stand in");
        VoxelScene.Between(before, [.. before.Skip(1), before[0]]).Should().BeEmpty("the order alone changes nothing");
        var (now, filled) = (new VoxelScene(after, scene), entries.Filled);
        now.KeepsMeshes.Should().BeTrue("the meshes' corners have not changed");
        boxes.Change(now, changed);
        boxes.Changes.Should().BeTrue("the regions wait for their turn");
        for (int frame = 0; frame < 30; frame++)
            if (boxes.Next(now, eye) is { } work)
            {
                work.Clears.Should().BeFalse("the rest of the store stands");
                entries.Take(boxes, work);
            }
        boxes.Uncovered.Should().Be(0);
        boxes.Changes.Should().BeFalse("each was filled again");
        entries.Hold(boxes, now, "after the change");
        (entries.Filled - filled).Should().BeInRange(1, 60, "only the regions about the two are filled again");
        output.WriteLine($"{entries.Filled - filled} regions filled again");
    }

    [Fact]
    public void A_Region_A_Batch_Had_No_Room_For_Is_Asked_For_Again_And_One_The_Store_Has_None_For_Is_Given_Up()
    {
        var scene = new VoxelScene(Street());
        var (boxes, entries, eye) = (new VoxelBoxes(Shape), new Entries(), new Vector3(0, 1.7f, 0));
        var first = boxes.Next(scene, eye)!;
        entries.Take(boxes, first);
        while (!boxes.Shown) entries.Take(boxes, boxes.Next(scene, eye)!);
        boxes.Refuse(first, [(0, VoxelRefusal.Pieces), (1, VoxelRefusal.Bricks)], scene).Should().Be(1, "the bricks have no room for one");
        boxes.Uncovered.Should().Be(1, "the other waits");
        var again = Enumerable.Range(0, 200).Select(_ => boxes.Next(scene, eye)).OfType<VoxelWork>().SelectMany(work => work.Regions).ToList();
        again.Select(one => one.Region.Place).Distinct().Should().Equal(first.Regions[0].Region.Place);
        boxes.Uncovered.Should().Be(0);
    }
}

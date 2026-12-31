using System.Numerics;
using FluentAssertions;
using RadianceCascades;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The lamps' light in the voxel store.
public sealed partial class VoxelLightTests
{
    // A block that sends out light of its own and sends none back.
    private static Model Emitter(float brightness)
    {
        var lamp = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        lamp.Materials[0] = new ModelMaterial(Color.Black) { Emissive = Color.White, EmissiveIntensity = brightness };
        return lamp;
    }

    // The light of the point in the middle of the window.
    private static float Middle() => Rows() is var rows ? rows[rows.Length / 2][rows[0].Length / 2] : 0;

    [NeedsVulkanFact]
    public void A_Small_Emitter_Lights_The_Floor_By_What_Is_Seen_Of_It_And_None_Of_It_Past_A_Slab()
    {
        const float Side = 0.2f, High = 2, Bright = 100;
        var (block, lamp, slab) = (Open(voxels: true, sky: 0), Emitter(Bright), false);
        void Draw() => Frame(new(0, 3, 4), new(0, 0, 0), () =>
        {
            Block(block, new(-20, -1, -20), new(20, 0, 20));
            DrawModelEx(lamp, new(0, High, 0), Vector3.UnitY, 0, new(Side, Side, Side), Color.White);
            if (slab) Block(block, new(-0.8f, 0.9f, -0.8f), new(0.8f, 1.1f, 0.8f));
        });
        float Rested(int frames)
        {
            for (int frame = 0; frame < frames; frame++) Draw();
            return Middle();
        }
        UntilShown(Draw);
        // A quarter of the block's surface is seen of it from afar as a mean over the ways to it.
        var expected = Bright * (6 * Side * Side / 4) / (MathF.PI * High * High);
        var open = Rested(100);
        lamp.Materials[0].EmissiveIntensity = 0;
        var off = Rested(4);
        lamp.Materials[0].EmissiveIntensity = Bright;
        var on = Rested(20);
        slab = true;
        var under = Rested(150);
        output.WriteLine($"expected {expected:F3} under the lamp {open:F3} off {off:F4} on again {on:F3} under the slab {under:F4}");
        open.Should().BeApproximately(expected, 0.1f * expected);
        off.Should().BeLessThan(0.01f * expected, "a lamp that goes out leaves none of its light");
        on.Should().BeApproximately(open, 0.05f * expected);
        under.Should().BeLessThan(0.03f * expected, "the slab hides the lamp");
        Renderer.Rays.Should().BeNull("no ray is traced through the meshes for a lamp");
    }

    [NeedsVulkanFact]
    public void A_Point_Light_Gives_The_Gathered_Light_Only_What_It_Lights_Sends_On()
    {
        var (block, wall) = (Open(voxels: true, sky: 0), false);
        CreatePointLight(new(0, 2, 1), Color.White, 4);
        void Draw() => Frame(new(0, 3, 4), new(0, 0, 0), () =>
        {
            Block(block, new(-20, -1, -20), new(20, 0, 20));
            if (wall) Block(block, new(-4, 0, -1), new(4, 4, -0.8f));
        });
        float Rested()
        {
            for (int frame = 0; frame < 150; frame++) Draw();
            return Middle();
        }
        UntilShown(Draw);
        var alone = Rested();
        wall = true;
        var beside = Rested();
        output.WriteLine($"the floor alone {alone:F4} beside a wall {beside:F4}");
        alone.Should().BeInRange(0, 0.005f, "the model pass gives the floor the lamp's own light");
        beside.Should().BeGreaterThan(0.03f, "the wall sends on what the lamp gives it");
    }

    [Fact]
    public void Each_Lamp_Keeps_Its_Place_While_Others_Come_Go_And_Move()
    {
        var lamps = new VoxelLamps();
        void Take(params (float X, bool Drawn)[] named)
        {
            lamps.Clear();
            foreach (var (x, drawn) in named) lamps.Add(new(x, 0, 0), Vector3.One, 0, drawn);
            lamps.Keep();
        }
        float?[] Places() => [.. lamps.Held.Take(5).Select(lamp => lamp?.Place.X)];
        Take((0, false), (1, false), (2, false), (2, true));
        Places().Should().Equal(0, 1, 2, 2, null);
        lamps.Drawn[0].Should().Be(0b1000);
        Take((2, true), (2, false), (0, false));
        Places().Should().Equal([0, null, 2, 2, null], "a lamp that goes leaves its place to no neighbor that stands still");
        Take((2.5f, true), (0, false), (2, false), (9, true));
        Places().Should().Equal([0, 9, 2, 2.5f, null], "one that moves is known by its kind, and one that comes takes the first free place");
        lamps.Drawn[0].Should().Be(0b1010);
        Take([.. Enumerable.Range(0, VoxelLightShape.Lamps + 10).Select(i => (10f * i, false))]);
        lamps.Held.Should().NotContainNulls("the table is full");
        lamps.Held.Max(lamp => lamp!.Value.Place.X).Should().Be(10f * (VoxelLightShape.Lamps - 1), "and the last named are let go");
    }
}

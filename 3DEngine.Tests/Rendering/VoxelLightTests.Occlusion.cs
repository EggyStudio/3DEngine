using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The screen's occlusion over the light the voxel store gives.
public sealed partial class VoxelLightTests
{
    // The light gathered at a place of the picture, given in pixels from its upper left corner.
    private static float GatheredAt(Vector2 at) => Rows() is var rows ? rows[rows.Length - 1 - (int)at.Y / 2][(int)at.X / 2] : 0;

    [NeedsVulkanFact]
    public void The_Occlusion_Darkens_The_Light_From_All_Around_Once_And_Leaves_The_Lamps_Own()
    {
        // A floor before a wall, both so dark that they send on next to nothing, read near the
        // wall's foot, under the sky alone and then under a lamp alone.
        var (block, lamp, dark) = (Open(voxels: true, sky: 0), Emitter(0), new Color(20, 20, 20));
        var view = new Camera3D(new(0, 1.5f, 3), new(0, 0, -1), Vector3.UnitY, 60);
        void Draw() => Frame(view.Position, view.Target, () =>
        {
            DrawModelEx(block, new(0, -0.5f, 0), Vector3.UnitY, 0, new(40, 1, 40), dark);
            DrawModelEx(block, new(0, 2, -1.5f), Vector3.UnitY, 0, new(40, 4, 1), dark);
            DrawModelEx(lamp, new(0, 2, 1), Vector3.UnitY, 0, new(0.2f, 0.2f, 0.2f), Color.White);
        });
        var at = GetWorldToScreenEx(new(0, 0, -0.85f), view, 96, 64);
        // The light the point near the wall's foot gathers, and what the picture shows of it.
        (float Gathered, float Shown) Read(float sky, float bright, float occlusion)
        {
            SetAmbientLight(Color.White, sky);
            lamp.Materials[0].EmissiveIntensity = bright;
            SetAmbientOcclusion(occlusion, 1);
            for (int frame = 0; frame < 100; frame++) Draw();
            return (GatheredAt(at), LightTermsTests.Gathered((int)at.X, (int)at.Y, Draw));
        }
        UntilShown(Draw);
        var (sky, skyClosed) = (Read(100, 0, 0), Read(100, 0, 1));
        var (own, ownClosed) = (Read(0, 10_000, 0), Read(0, 10_000, 1));
        var read = $"the sky {sky} and {skyClosed}, the lamp {own} and {ownClosed}";
        output.WriteLine(read);
        skyClosed.Shown.Should().BeLessThan(0.9f * sky.Shown, $"the occlusion darkens the sky's light, {read}");
        (skyClosed.Shown / sky.Shown).Should().BeApproximately(skyClosed.Gathered / sky.Gathered, 0.03f, $"the gather holds it and the picture darkens it no second time, {read}");
        own.Shown.Should().BeGreaterThan(0.01f, $"the lamp lights the floor, {read}");
        ownClosed.Shown.Should().BeApproximately(own.Shown, 0.02f * own.Shown, $"the rays to the lamp have met what stands near, {read}");
    }

    [NeedsVulkanFact]
    public void The_Occlusion_Leaves_The_Light_Of_A_Card_Cut_By_Its_Alpha_And_Darkens_A_Solid_One()
    {
        // The card stands on a floor before a wall under a sky, read at its foot, where the floor
        // closes it off.
        var (block, card, holed) = (Open(voxels: true, sky: 1), LoadModelFromMesh(GenMeshPlane(2, 2, 1, 1)), LightTermsTests.Holed());
        var view = new Camera3D(new(0, 0.8f, 2.6f), new(0, 0.4f, 0), Vector3.UnitY, 60);
        void Draw() => Frame(view.Position, view.Target, () =>
        {
            Block(block, new(-4, -1, -4), new(4, 0, 4));
            Block(block, new(-4, 0, -2), new(4, 3, -1));
            DrawModelEx(card, new(0, 1, 0), Vector3.UnitX, 90, Vector3.One, Color.White);
        });
        var at = GetWorldToScreenEx(new(0, 0.1f, 0), view, 96, 64);
        float Read(MaterialAlphaMode mode, float occlusion)
        {
            card.Materials[0] = new ModelMaterial(Color.White, holed) { Roughness = 1, AlphaMode = mode, AlphaCutoff = 0.5f, DoubleSided = true };
            SetAmbientOcclusion(occlusion, 0.5f);
            for (int frame = 0; frame < 100; frame++) Draw();
            return GatheredAt(at);
        }
        UntilShown(Draw);
        var (solid, solidClosed) = (Read(MaterialAlphaMode.Opaque, 0), Read(MaterialAlphaMode.Opaque, 1));
        var (cut, cutClosed) = (Read(MaterialAlphaMode.Mask, 0), Read(MaterialAlphaMode.Mask, 1));
        var read = $"solid {solid:F4} and {solidClosed:F4}, cut {cut:F4} and {cutClosed:F4}";
        output.WriteLine(read);
        solid.Should().BeGreaterThan(0.05f, $"the card's foot takes the sky's light, {read}");
        solidClosed.Should().BeLessThan(0.95f * solid, $"the occlusion darkens a solid card's foot, {read}");
        cutClosed.Should().BeApproximately(cut, 0.02f * cut, $"a cut card's foot takes its light whole, {read}");
    }
}

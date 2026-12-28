using System.Numerics;
using FluentAssertions;
using Xunit;

namespace Engine.Tests.Rendering;

// The light the field's cells hold of an emitter they lend the light of, handed by the range the
// light held of late.
[Trait("Category", "Unit")]
public sealed class HeldLightsTests
{
    // A frame's seconds.
    private const float Frame = 1 / 60f;

    // A screen's light at a frame, which loses up to a share of it, another part of the share at
    // each of ten frames.
    private static Vector3 Flickered(int frame, float share) => new Vector3(3) * (1 - share * (frame * 7 % 10) / 9f);

    // The light the field is handed of an emitter at each of its frames.
    private static Vector3[] Handed(Func<int, Vector3> light, int frames, bool carried = false)
    {
        var held = new HeldLights((_, _) => carried);
        var vertices = new ModelVertex[3];
        var handed = new Vector3[frames];
        var drawn = new List<(SceneFieldPlan.Instance, bool)>();
        for (int frame = 0; frame < frames; frame++)
        {
            drawn.Clear();
            drawn.Add((new SceneFieldPlan.Instance(1, vertices, Matrix4x4.Identity, false, Vector3.One, light(frame)), false));
            held.Hold(drawn, Frame, 0.25f);
            handed[frame] = drawn[0].Item1.Emission;
        }
        return handed;
    }

    // The frames after the first at which the light handed differs from the frame before's.
    private static int[] Changes(Vector3[] handed, int from = 1) =>
        [.. Enumerable.Range(from, handed.Length - from).Where(frame => handed[frame] != handed[frame - 1])];

    [Fact]
    public void A_Light_That_Stands_Is_Handed_As_It_Is()
    {
        Handed(_ => new Vector3(3, 2, 1), 120).Should().OnlyContain(light => light == new Vector3(3, 2, 1));
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.6f)]
    public void A_Flicker_Is_Handed_The_Middle_Of_Its_Range_Once_Its_Swings_Show_It(float share)
    {
        // A flicker that takes each part of its share in ten frames shows its range in ten, and the
        // middle handed stands from there on, where the frame's light handed builds the cells about
        // the emitter at every frame.
        var handed = Handed(frame => Flickered(frame, share), 300);
        Changes(handed).Should().NotBeEmpty().And.OnlyContain(frame => frame < 10);
        handed[^1].X.Should().BeApproximately(3 * (1 - share / 2), 1e-5f);
    }

    [Fact]
    public void A_Flicker_That_Stops_Is_Handed_The_Light_It_Stands_At_Once()
    {
        var handed = Handed(frame => frame < 120 ? Flickered(frame, 0.3f) : new Vector3(3), 300);
        Changes(handed, 121).Should().ContainSingle();
        handed[^1].Should().Be(new Vector3(3));
    }

    [Fact]
    public void A_Light_That_Goes_Out_And_Comes_On_Is_Handed_As_It_Is_At_Once()
    {
        var handed = Handed(frame => frame < 40 ? Flickered(frame, 0.3f) : frame < 60 ? Vector3.Zero : new Vector3(2), 61);
        handed[40].Should().Be(Vector3.Zero);
        handed[60].Should().Be(new Vector3(2));
    }

    [Fact]
    public void A_Light_Carried_As_A_Glow_Light_Is_Handed_As_It_Is()
    {
        Handed(frame => Flickered(frame, 0.3f), 60, carried: true).Should().Equal(Enumerable.Range(0, 60).Select(frame => Flickered(frame, 0.3f)));
    }
}

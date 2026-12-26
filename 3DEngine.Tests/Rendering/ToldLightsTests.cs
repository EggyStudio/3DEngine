using System.Numerics;
using System.Runtime.InteropServices;
using FluentAssertions;
using Xunit;

namespace Engine.Tests.Rendering;

/// <summary>
/// Which changes of the lights are told to the split cascades' store, whose probes at rest send no
/// ray that would find one.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ToldLightsTests
{
    private const int LampAt = 16, GlowAt = (GlowLights.Offset + GlowLights.Head) / 4;

    // A sun, a sky, a lamp of a range of five a part of the way from the origin and a glow light of
    // a reach of three ten units along, each scaled.
    private static byte[] Lights(float sun = 1, float sky = 1, float lamp = 1, float glow = 1, float along = 0)
    {
        var bytes = new byte[GpuGiLights.LightsBytes];
        var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        (floats[1], floats[3]) = (1, 1);
        (floats[4], floats[5], floats[6]) = (3 * sun, 2.5f * sun, 2 * sun);
        (floats[8], floats[9], floats[10]) = (0.2f * sky, 0.3f * sky, 0.5f * sky);
        floats[14] = 1;
        if (lamp > 0)
        {
            floats[12] = 1;
            (floats[LampAt], floats[LampAt + 3], floats[LampAt + 7]) = (along, (float)LightKind.Point, 5);
            (floats[LampAt + 8], floats[LampAt + 9], floats[LampAt + 10]) = (4 * lamp, 3 * lamp, 2 * lamp);
        }
        if (glow > 0)
        {
            floats[GlowLights.Offset / 4] = 1;
            (floats[GlowAt], floats[GlowAt + 3]) = (10, 3);
            (floats[GlowAt + 4], floats[GlowAt + 9], floats[GlowAt + 14]) = (0.05f, 0.05f, 0.05f);
            (floats[GlowAt + 16], floats[GlowAt + 17], floats[GlowAt + 18], floats[GlowAt + 19]) = (8 * glow, 6 * glow, 4 * glow, 1);
        }
        return bytes;
    }

    private static (bool Whole, List<SceneFieldPlan.Box> Boxes) Tell(ToldLights told, byte[] lights, EnvironmentMap? sky = null,
        GlobalIlluminationSettings.AtHits hits = default, float seconds = 1 / 60f)
    {
        var boxes = new List<SceneFieldPlan.Box>();
        return (told.Tell(lights, sky, hits, seconds, boxes), boxes);
    }

    // The frames, counted from the one after the first, at which a light of the given brightness
    // at each frame is told.
    private static List<int> Tellings(string which, int frames, Func<int, float> light, float seconds = 1 / 60f)
    {
        byte[] Of(float bright) => which switch
        {
            "sun" => Lights(sun: bright),
            "sky" => Lights(sky: bright),
            "lamp" => Lights(lamp: bright),
            _ => Lights(glow: bright),
        };
        var told = new ToldLights();
        Tell(told, Of(light(0)));
        return [.. Enumerable.Range(1, frames).Where(frame => Tell(told, Of(light(frame)), seconds: seconds) is (true, _) or (_, { Count: > 0 }))];
    }

    // The brightness of a light that loses up to a share of itself, another part of it a frame.
    private static float Flicker(float share, int frame) => 1 - share * (frame * 7 % 10) / 9f;

    // The brightness at a time in seconds of a flame that loses up to a share of itself, drawn
    // smoothly from one chance value to the next, two of them to each of its swings a second, and
    // none of them repeating.
    private static float Flame(float share, float rate, float time)
    {
        static float Chance(int at)
        {
            var bits = (uint)at * 2654435761u + 12345;
            bits = (bits ^ bits >> 15) * 2246822519u;
            bits = (bits ^ bits >> 13) * 3266489917u;
            return (bits ^ bits >> 16) / (float)uint.MaxValue;
        }
        var (whole, part) = ((int)MathF.Floor(2 * rate * time), 2 * rate * time % 1);
        return 1 - share * float.Lerp(Chance(whole), Chance(whole + 1), part * part * (3 - 2 * part));
    }

    // The sky's map an hour of a day draws, its sun turned by an angle in degrees and scaled.
    private static EnvironmentMap Air(float degrees = 0, float sun = 1, float night = 1)
    {
        var (sin, cos) = MathF.SinCos(float.DegreesToRadians(40 + degrees));
        return EnvironmentMap.FromAir(new AirSky(Atmosphere.Air.Earth, new Vector3(cos, sin, 0), new Vector3(3, 2.8f, 2.6f) * sun, new Vector3(0.002f, 0.002f, 0.003f) * night));
    }

    private static EnvironmentMap Picture() => EnvironmentMap.FromLinear([.. Enumerable.Repeat(Vector3.One, 32)], 8, 4);

    [Theory]
    [InlineData("sun", 60)]
    [InlineData("sky", 60)]
    [InlineData("lamp", 45)]
    [InlineData("glow", 45)]
    public void A_Light_That_Dims_By_A_Thousandth_A_Frame_Is_Told_On_The_Way(string which, int least)
    {
        // Seven hundred frames halve the light, seventy times a hundredth of itself. The sun and
        // the sky are told at the first frame past each hundredth, the eleventh after the one
        // before, and a lamp a few frames later, since the range of its last frames is as wide as
        // it dimmed over them.
        Tellings(which, 700, frame => MathF.Pow(0.999f, frame)).Count.Should().BeInRange(least, 70);
    }

    [Theory]
    [InlineData("lamp")]
    [InlineData("glow")]
    public void A_Light_That_Fades_Out_Is_Told_At_Few_Of_Its_Frames(string which)
    {
        // Each telling lets the light around the lamp go and start again from a few rays. The light
        // goes on past the range of its last frames by a share of that range before it is told.
        const int Out = 120;
        var tellings = Tellings(which, 200, frame => MathF.Max(0, 1 - frame / (float)Out));
        tellings.Count.Should().BeLessThan(Out / 4);
        tellings.Last().Should().Be(Out, "a light that goes out is told at once");
    }

    [Theory]
    [InlineData("lamp", 0.05f)]
    [InlineData("lamp", 0.3f)]
    [InlineData("lamp", 0.9f)]
    [InlineData("glow", 0.05f)]
    [InlineData("glow", 0.3f)]
    [InlineData("glow", 0.9f)]
    public void A_Light_That_Flickers_Is_Told_By_Its_First_Swings_Alone(string which, float share)
    {
        // The probes' rays take the flicker's mean from there on.
        var tellings = Tellings(which, 1000, frame => Flicker(share, frame));
        tellings.Should().NotBeEmpty("its first swing is a change as any other");
        tellings.Should().OnlyContain(frame => frame <= 10, "each swing after the first ten lies among those before it");
    }

    [Theory]
    [InlineData("lamp", 200)]
    [InlineData("lamp", 201)]
    [InlineData("glow", 200)]
    [InlineData("glow", 201)]
    public void A_Flicker_That_Stops_Is_Told_Once_Its_Light_Has_Stood(string which, int stops)
    {
        // It stops at its brightest or at the light it was last told with, and in both the light
        // the probes hold is the flicker's mean, which its last light is not.
        var tellings = Tellings(which, 600, frame => Flicker(0.3f, Math.Min(frame, stops)));
        tellings.Where(frame => frame > 10).Should().ContainSingle().Which.Should().BeInRange(stops + 1, stops + LightOfLate.SpanFrames + 10);
    }

    [Theory]
    [InlineData("lamp", 0.3f, 2, 60)]
    [InlineData("lamp", 0.3f, 2, 144)]
    [InlineData("lamp", 0.3f, 4, 60)]
    [InlineData("lamp", 0.3f, 4, 144)]
    [InlineData("glow", 0.3f, 2, 144)]
    public void A_Flame_That_Never_Repeats_Is_Told_Once_A_Second_At_Most(string which, float share, float rate, int fps)
    {
        // The span a light's range is kept over is held to its seconds too, since at a high frame
        // rate its frames alone pass within one swing.
        const int Settling = 3, Seconds = 60;
        var tellings = Tellings(which, (Settling + Seconds) * fps, frame => Flame(share, rate, frame / (float)fps), 1f / fps);
        tellings.Count(frame => frame > Settling * fps).Should().BeLessThanOrEqualTo(Seconds);
    }

    [Theory]
    [InlineData("lamp", 3)]
    [InlineData("lamp", 30)]
    [InlineData("lamp", 60)]
    [InlineData("glow", 3)]
    [InlineData("glow", 30)]
    [InlineData("glow", 60)]
    public void A_Lamp_That_Blinks_Is_Told_At_Each_Switch_And_Once(string which, int frames)
    {
        // Lit for so many frames and dark for as many. A lamp that comes on or goes out is no
        // swing of a flicker however soon it does, or a flash would stay in the room after it.
        Tellings(which, frames * 10, frame => frame / frames % 2 == 0 ? 1 : 0).Should().Equal(Enumerable.Range(1, 10).Select(blink => blink * frames));
    }

    [Fact]
    public void A_Lamp_That_Takes_Anothers_Place_In_The_List_Keeps_None_Of_Its_Range()
    {
        // The first lamp swings between a half and the whole of its light, and the one that takes
        // its place stands elsewhere and then changes within those.
        var told = new ToldLights();
        Tell(told, Lights());
        for (int frame = 1; frame <= 20; frame++) Tell(told, Lights(lamp: Flicker(0.5f, frame)));
        Tell(told, Lights(lamp: 0.75f)).Boxes.Should().BeEmpty("it lies within the lamp's swings");
        Tell(told, Lights(lamp: 0.75f, along: 3)).Boxes.Should().HaveCount(2, "another lamp stands there");
        Tell(told, Lights(lamp: 0.65f, along: 3)).Boxes.Should().ContainSingle("the lamp had no such swing");
    }

    [Fact]
    public void A_Sun_That_Sets_Beside_A_Lamp_That_Is_Carried_Is_Told()
    {
        // The lamp moves by a tenth of a unit at every frame and is told each time, by its box
        // before and after, and the sun, a thousandth dimmer a frame, is told once it has dimmed by
        // a hundredth all the same.
        var told = new ToldLights();
        Tell(told, Lights());
        var first = 0;
        for (int frame = 1; frame <= 20 && first == 0; frame++)
        {
            var (whole, boxes) = Tell(told, Lights(sun: MathF.Pow(0.999f, frame), lamp: Flicker(0.3f, frame), along: frame * 0.1f));
            if (whole) first = frame;
            else boxes.Should().HaveCount(2, "the lamp is told at every frame, as it was and as it is");
        }
        first.Should().BeInRange(10, 12, "the sun is a hundredth dimmer by then");
    }

    [Fact]
    public void A_Glow_Light_That_Goes_Out_Tells_The_Box_Of_Its_Reach()
    {
        var told = new ToldLights();
        Tell(told, Lights());
        var (whole, boxes) = Tell(told, Lights(glow: 0));
        whole.Should().BeFalse("a glow light reaches no further than its reach");
        boxes.Should().Equal(new SceneFieldPlan.Box(new Vector3(7, -3, -3), new Vector3(13, 3, 3)));
        Tell(told, Lights()).Boxes.Should().Equal(boxes, "it lights the same box as it comes on again");
        Tell(told, Lights()).Boxes.Should().BeEmpty("it stands as it was told");
    }

    [Theory]
    [InlineData("sky")]
    [InlineData("lamp")]
    [InlineData("glow")]
    public void A_Faint_Light_That_Goes_Out_Is_Told_As_A_Bright_One_Is(string which)
    {
        // Every value of the light under a hundredth of a unit, which a scene shown at a long
        // exposure is lit by.
        const float faint = 0.001f;
        byte[] Of(float light) => which switch { "sky" => Lights(sky: light), "lamp" => Lights(lamp: light), _ => Lights(glow: light) };
        ToldLights.Differ(Of(faint), Of(0)).Should().BeTrue("the light goes out");
        ToldLights.Differ(Of(faint), Of(faint * 1.005f)).Should().BeFalse("a two hundredth brighter it is the same light");
    }

    [Fact]
    public void A_Lamp_That_Fades_Out_Is_Told_As_It_Goes_And_Never_After()
    {
        // A tenth of the light goes at each frame, so the lamp falls under the least light a
        // surface keeps at the hundred and sixth, where it is told as one that goes out.
        Tellings("lamp", 400, frame => MathF.Pow(0.9f, frame)).Last().Should().Be(106);
    }

    [Fact]
    public void A_Channel_A_Lamp_Hardly_Has_Is_Not_Told_Apart()
    {
        byte[] Of(float green)
        {
            var bytes = Lights();
            var floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
            (floats[LampAt + 8], floats[LampAt + 9], floats[LampAt + 10]) = (10, green, 0);
            return bytes;
        }
        ToldLights.Differ(Of(0.001f), Of(0.002f)).Should().BeFalse("twice next to nothing adds nothing beside the red");
        ToldLights.Differ(Of(0.001f), Of(0.2f)).Should().BeTrue("a fiftieth of the red is seen");
    }

    [Fact]
    public void A_Sky_Drawn_Again_From_The_Same_Air_Is_Not_Told_And_One_The_Sun_Moved_In_Is()
    {
        var told = new ToldLights();
        Tell(told, Lights(), Air()).Whole.Should().BeFalse("no probe holds light before the first frame");
        Tell(told, Lights(), Air()).Whole.Should().BeFalse("a new map of the same air lights nothing anew");
        Tell(told, Lights(), Air(degrees: 0.3f)).Whole.Should().BeFalse("the sun moved by half of what is told");
        Tell(told, Lights(), Air(degrees: 0.7f)).Whole.Should().BeTrue("the sun moved past it since the map last told");
        Tell(told, Lights(), Air(degrees: 0.7f, sun: 0.98f)).Whole.Should().BeTrue("the sun's light went by a fiftieth");
        Tell(told, Lights(), Air(degrees: 0.7f, sun: 0.98f, night: 1.05f)).Whole.Should().BeTrue("the night's glow rose by a twentieth");
    }

    [Fact]
    public void Another_Picture_Of_A_Sky_Is_Told_As_Is_A_Change_Of_Its_Kind()
    {
        var (told, picture) = (new ToldLights(), Picture());
        Tell(told, Lights(), picture);
        Tell(told, Lights(), picture).Whole.Should().BeFalse("the map stands");
        Tell(told, Lights(), Picture()).Whole.Should().BeTrue("it is another map");
        Tell(told, Lights(), Air()).Whole.Should().BeTrue("the air's sky took the picture's place");
        Tell(told, Lights(), Picture()).Whole.Should().BeTrue("a picture took the air's place");
        Tell(told, Lights()).Whole.Should().BeTrue("the map went");
        Tell(told, Lights()).Whole.Should().BeFalse("none stands");
    }

    [Theory]
    [InlineData(nameof(GlobalIlluminationSettings.AtHits.Meshes))]
    [InlineData(nameof(GlobalIlluminationSettings.AtHits.GlowMarched))]
    [InlineData(nameof(GlobalIlluminationSettings.AtHits.PointsOff))]
    public void A_Setting_A_Hit_Reads_Is_Told_Once_As_It_Changes(string which)
    {
        var settings = new GlobalIlluminationSettings();
        var told = new ToldLights();
        Tell(told, Lights(), hits: settings.HitsRead(meshes: false));
        if (which == nameof(settings.GlowMarched)) settings.GlowMarched = !settings.GlowMarched;
        if (which == nameof(settings.PointsOff)) settings.PointsOff = !settings.PointsOff;
        var hits = settings.HitsRead(meshes: which == nameof(GlobalIlluminationSettings.AtHits.Meshes));
        Tell(told, Lights(), hits: hits).Whole.Should().BeTrue("what a hit gives back changed on every surface");
        Tell(told, Lights(), hits: hits).Whole.Should().BeFalse("it was told");
    }

    [Fact]
    public void Every_Setting_A_Hit_Reads_Has_Its_Row() =>
        typeof(GlobalIlluminationSettings.AtHits).GetProperties().Select(property => property.Name)
            .Should().BeEquivalentTo(nameof(GlobalIlluminationSettings.AtHits.Meshes), nameof(GlobalIlluminationSettings.AtHits.GlowMarched), nameof(GlobalIlluminationSettings.AtHits.PointsOff));

    [Fact]
    public void A_World_Moved_By_A_Whole_Step_Tells_No_Change()
    {
        var told = new ToldLights();
        Tell(told, Lights());
        told.Move(new WorldStep(64, 0, -128));
        var moved = Lights();
        var floats = MemoryMarshal.Cast<byte, float>(moved.AsSpan());
        (floats[LampAt], floats[LampAt + 2]) = (64, -128);
        (floats[GlowAt], floats[GlowAt + 2]) = (74, -128);
        var (whole, boxes) = Tell(told, moved);
        whole.Should().BeFalse("the sun and the sky stand");
        boxes.Should().BeEmpty("the lights moved with the world");
    }

    [Fact]
    public void Lights_That_Stand_Are_Compared_Without_Allocating()
    {
        var (told, boxes, lights, sky) = (new ToldLights(), new List<SceneFieldPlan.Box>(), Lights(), Air());
        for (int i = 0; i < 32; i++) told.Tell(lights, sky, default, 1 / 60f, boxes);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++) told.Tell(lights, sky, default, 1 / 60f, boxes);
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0, "the values are kept from frame to frame");
    }
}

using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The night of a day sky with air as the Atmosphere module models it, the moon at its place and
/// phase by the sky's clock, the bright stars at theirs, and the sky drawing them by their
/// luminance.
/// </summary>
[Collection("E3D")]
public sealed class DaySkyNightTests : IDisposable
{
    private static readonly Atmosphere.Air Earth = Atmosphere.Air.Earth;

    // Waits for an air's tables, made on a worker, so a test's frames draw its sky.
    private static void Made(Atmosphere.Air air) => AirTables.For(air).Wait();

    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_Moon_Lags_The_Sun_By_The_Clocks_Elongation_Rising_Later_Each_Day()
    {
        for (int day = 0; day < 30; day += 3)
        {
            var elongation = DaySky.ClockAt(22, day).MoonPhase * 360;
            var (toMoon, phaseAngle) = DaySky.MoonAt(22, 0, day);
            // On a day without tilt, where the sun stood as many hours before as the moon lags it,
            // at 15 degrees an hour.
            (toMoon - DaySky.SunToward(22 - elongation / 15, 0)).Length().Should().BeLessThan(1e-5f);
            phaseAngle.Should().BeApproximately(180 - MathF.Min(elongation, 360 - elongation), 1e-3f);
        }
        // A day later the moon stands where it stood some 49 minutes earlier the day before.
        var lag = (DaySky.ClockAt(22, 1).MoonPhase - DaySky.ClockAt(22, 0).MoonPhase) * 360 / 15 * 60;
        lag.Should().BeApproximately(24 * 60 / Atmosphere.SkyClock.SynodicMonth, 0.5f);
    }

    // The hour of the sky's time between two others at which the clock's moon passes from the first
    // half of its month into the second, or from the second into the first of the next.
    private static float HourTheMoonTurns(float from, float to)
    {
        bool Late(float hours) => DaySky.ClockAt(hours % 24, (int)(hours / 24)).MoonPhase >= 0.5f;
        var before = Late(from);
        Late(to).Should().Be(!before, "the moon turns between the two hours");
        for (int halving = 0; halving < 40; halving++)
        {
            var middle = (from + to) / 2;
            if (Late(middle) == before) from = middle;
            else to = middle;
        }
        return to;
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(35)]
    [InlineData(-40)]
    public void The_Full_Moon_Stands_Opposite_The_Sun_And_The_New_One_With_It(float tilt)
    {
        var full = HourTheMoonTurns(20 * 24, 28 * 24);
        var (toMoon, phaseAngle) = DaySky.MoonAt(full % 24, tilt, (int)(full / 24));
        (toMoon + DaySky.SunToward(full % 24, tilt)).Length().Should().BeLessThan(1e-3f, "the full moon's way is the sun's turned about");
        phaseAngle.Should().BeLessThan(0.1f, "its light is a full moon's");

        var fresh = HourTheMoonTurns(6 * 24, 14 * 24);
        (toMoon, phaseAngle) = DaySky.MoonAt(fresh % 24, tilt, (int)(fresh / 24));
        (toMoon - DaySky.SunToward(fresh % 24, tilt)).Length().Should().BeLessThan(1e-3f, "the new moon stands with the sun");
        phaseAngle.Should().BeGreaterThan(179.9f, "it gives no light");
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(35)]
    [InlineData(-40)]
    public void The_Moons_Light_Is_That_Of_The_Face_It_Shows_All_Month(float tilt)
    {
        // The share of the face the sun lights as the eye sees it, by the angle between the ways to
        // the two bodies, against the share the module gives for the phase angle the light takes.
        for (int day = 0; day < 30; day++)
        {
            var (toMoon, phaseAngle) = DaySky.MoonAt(1, tilt, day);
            toMoon.Length().Should().BeApproximately(1, 1e-5f);
            var shown = (1 - Vector3.Dot(toMoon, DaySky.SunToward(1, tilt))) / 2;
            Atmosphere.Moon.LitShare(phaseAngle).Should().BeApproximately(shown, 1e-4f, $"on day {day}");
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void The_Ways_Toward_The_Sun_And_The_Moon_Are_Those_The_Sky_Draws()
    {
        UseApp(new App(Config.Default with { Headless = true }).AddPlugin(new DefaultPlugins()));
        GetSkySunDirection().Should().Be(Vector3.Zero, "no day sky runs until one is set");
        GetSkyMoonDirection().Should().Be(Vector3.Zero, "no day sky runs until one is set");
        SetSkyDay(new SkyDay { Minutes = 0, Tilt = 35 });
        SetSkyTime(24 * 20 + 21);
        GetSkySunDirection().Should().Be(DaySky.SunToward(21, 35));
        GetSkyMoonDirection().Should().Be(-DaySky.SunToward(21, 35), "a sky without air draws the moon opposite the sun every night");
        SetSkyDay(new SkyDay { Minutes = 0, Tilt = 35, Atmosphere = Earth });
        GetSkySunDirection().Should().Be(DaySky.SunToward(21, 35));
        GetSkyMoonDirection().Should().Be(DaySky.MoonAt(21, 35, 20).Toward, "through the air it stands by its month");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_Stars_Stand_Where_The_Modules_Clock_Puts_Them()
    {
        foreach (var star in Atmosphere.Stars.Catalog.Take(200))
            foreach (var hour in new[] { 0f, 7.5f, 21f })
            {
                var clock = DaySky.ClockAt(hour, 3);
                var drawn = DaySky.TowardStars(star.RightAscension, star.Declination, DaySky.SiderealTurn(hour, 3));
                (drawn - clock.TowardSky(star.RightAscension, star.Declination)).Length().Should().BeLessThan(1e-4f);
            }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_Stars_Grid_Holds_Each_Star_In_Its_Cell_With_Its_Light()
    {
        var grid = DaySky.StarGrid();
        var cells = 6 * DaySky.StarCells * DaySky.StarCells;
        var head = (cells + 1 + 3) / 4 * 4;
        var count = Atmosphere.Stars.Catalog.Count;
        grid[cells].Should().Be((uint)count);
        grid.Length.Should().Be(head + count * 8);
        float Float(int i) => BitConverter.UInt32BitsToSingle(grid[i]);
        var lux = 0.0;
        for (int cell = 0; cell < cells; cell++)
        {
            grid[cell].Should().BeLessThanOrEqualTo(grid[cell + 1]);
            for (var k = grid[cell]; k < grid[cell + 1]; k++)
            {
                var at = head + (int)k * 8;
                DaySky.CellOf(new Vector3(Float(at), Float(at + 1), Float(at + 2))).Should().Be(cell);
                lux += Float(at + 3);
            }
        }
        lux.Should().BeApproximately(Atmosphere.Stars.Catalog.Sum(star => (double)Atmosphere.Stars.Illuminance(star.Magnitude)), 1e-9);
    }

    // A window drawing the day sky with air at an hour of the sky's time looking along a way, held
    // at a camera's night exposure, EV 0, or at the one of a shutter and an aperture given, its
    // frame in linear light times what a luminance is multiplied by.
    private static float[] Night(float hours, Vector3 toward, float fovy, int width, int height, out float preExposure, float tilt = 0, float shutter = 1, float aperture = 1)
    {
        DrawNight(hours, toward, fovy, width, height, tilt, shutter: shutter, aperture: aperture);
        preExposure = GetApp().World.Resource<PhysicalUnits>().PreExposure;
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        return ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.SceneLight!.ColorView.Image);
    }

    // Eight frames of the window drawing the night, the last of them left on the device.
    private static void DrawNight(float hours, Vector3 toward, float fovy, int width, int height, float tilt = 0, bool air = true, float shutter = 1, float aperture = 1)
    {
        var config = Config.Default.WithWindow("night", width, height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSkyDay(new SkyDay { Minutes = 0, Tilt = tilt, Atmosphere = air ? Earth : null });
        Made(Earth);
        SetSkyTime(hours);
        SetCameraExposure(100, shutter, aperture);
        // A bloom whose threshold nothing reaches, so the scene is copied for its light to be read.
        SetBloom(1, 1e9f);
        var camera = new Camera3D(Vector3.Zero, toward, Math.Abs(toward.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY, fovy);
        for (int frame = 0; frame < 8; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawSkybox();
            EndMode3D();
            EndDrawing();
        }
    }

    private static float Luminance(float[] light, int width, int x, int y) =>
        0.2126f * light[(y * width + x) * 4] + 0.7152f * light[(y * width + x) * 4 + 1] + 0.0722f * light[(y * width + x) * 4 + 2];

    [NeedsVulkanFact]
    [Trait("Category", "Render")]
    public void Sirius_Lands_On_The_Frame_With_The_Illuminance_Its_Magnitude_Gives_Through_The_Air()
    {
        // At 21:00 of the first day, Sirius stands some 56 degrees up. Looked at straight on, the
        // light the frame holds about it over the sky behind, times each pixel's solid angle, is
        // its illuminance through the air along its way. It stands on the corner of the four middle
        // pixels, each holding a sixth of it as a Gaussian of 0.8 of a pixel gives it.
        var sirius = Atmosphere.Stars.Catalog.MinBy(star => star.Magnitude);
        var toward = DaySky.TowardStars(sirius.RightAscension, sirius.Declination, DaySky.SiderealTurn(21, 0));
        toward.Y.Should().BeGreaterThan(0.7f, "Sirius is high");
        const int Width = 64, Height = 64;
        const float Fovy = 4;
        var light = Night(21, toward, Fovy, Width, Height, out var preExposure);
        var pixel = MathF.Pow(2 * MathF.Tan(float.DegreesToRadians(Fovy) / 2) / Height, 2);
        var background = Luminance(light, Width, 4, 4);
        double sum = 0;
        for (int y = Height / 2 - 6; y < Height / 2 + 6; y++)
            for (int x = Width / 2 - 6; x < Width / 2 + 6; x++)
                sum += Luminance(light, Width, x, y) - background;
        // Through the air each channel keeps its share at the zenith to the power of the air's
        // depth along the way, one over the sine of the star's height, as the drawn sky takes it.
        var zenith = Earth.Transmittance(0, 1);
        var through = new Vector3(MathF.Pow(zenith.X, 1 / toward.Y), MathF.Pow(zenith.Y, 1 / toward.Y), MathF.Pow(zenith.Z, 1 / toward.Y));
        var expected = Atmosphere.Stars.Illuminance(sirius.Magnitude) * Atmosphere.Colorimetry.Luminance(Atmosphere.Stars.Color(sirius.ColorIndex) * through);
        ((float)(sum * pixel / preExposure)).Should().BeApproximately(expected, expected * 0.01f, "the star's light through the air, held to a hundredth");
        var corner = (Luminance(light, Width, Width / 2, Height / 2) - background) / sum;
        corner.Should().BeApproximately(0.168, 0.025, "the star is a point, its light on the few pixels about it");
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(2f)]
    [InlineData(5f)]
    [InlineData(12f)]
    public void The_Full_Moon_Is_Drawn_Half_A_Degree_Across_With_The_Mean_Of_Its_Sunlit_Luminance(float fovy)
    {
        // At a midnight whose moon is full, the light of the disc summed over the frame against
        // that of a plain disc of the moon's angle at the module's sunlit luminance through the
        // air along its way. In 200 pixels the disc is some 52 across at 2 degrees high, 21 at 5
        // and 9 at 12, each drawn from smaller levels of the picture.
        var (toMoon, phaseAngle) = DaySky.MoonAt(0, 0, FullMidnight);
        Atmosphere.Moon.LitShare(phaseAngle).Should().BeGreaterThan(0.9995f, "the whole face is lit");
        const int Size = 200;
        var light = Night(24 * FullMidnight, toMoon, fovy, Size, Size, out var preExposure);
        var lit = Atmosphere.Moon.LitLuminance(phaseAngle) * Atmosphere.Colorimetry.Luminance(Earth.Transmittance(0, toMoon.Y)) * preExposure;
        var background = Luminance(light, Size, 2, 2);
        var sum = Enumerable.Range(0, Size * Size).Sum(i => (double)(Luminance(light, Size, i % Size, i / Size) - background));
        var across = MathF.Tan(float.DegreesToRadians(Atmosphere.Moon.AngularDiameter / 2)) / MathF.Tan(float.DegreesToRadians(fovy / 2)) * Size;
        (sum / (Math.PI / 4 * across * across) / lit).Should().BeApproximately(1, 0.01, "the picture of its face moves the disc's mean by nothing");
        Enumerable.Range(0, Size).Count(x => Luminance(light, Size, x, Size / 2) > lit * 0.2f)
            .Should().BeInRange((int)(across * 0.9f), (int)(across * 1.1f) + 1, "the disc spans the moon's half degree");
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(2f)]
    [InlineData(5f)]
    [InlineData(12f)]
    public void The_Sun_Is_Drawn_With_The_Light_Of_A_Plain_Disc_Of_Its_Angle(float fovy)
    {
        // At noon, the light of the disc summed over the pixels within one and a half of its radii
        // against that of a plain disc of the sun's angle at the luminance the draw is given. The
        // exposure is a bright day's, which leaves the disc under the most the frame is held to.
        // In 200 pixels the disc is some 53 across at 2 degrees high, 21 at 5 and 9 at 12.
        var (toSun, _) = DaySky.DiscAt(Earth, Atmosphere.Sun.Outside, 12, 0, 1)!.Value;
        const int Size = 200;
        var light = Night(12, toSun, fovy, Size, Size, out _, shutter: 1 / 256f, aperture: 16);
        var disc = Atmosphere.Colorimetry.Luminance(GetApp().World.Resource<DaySky>().SunDisc!.Value.Light);
        disc.Should().BeInRange(1000, 50000, "the frame holds the disc's light whole");
        var across = MathF.Tan(float.DegreesToRadians(Atmosphere.Sun.AngularDiameter / 2)) / MathF.Tan(float.DegreesToRadians(fovy / 2)) * Size;
        var background = Luminance(light, Size, (int)(Size / 2 - across), Size / 2);
        double sum = 0;
        for (int i = 0; i < Size * Size; i++)
            if (new Vector2(i % Size + 0.5f - Size / 2, i / Size + 0.5f - Size / 2).Length() < 0.75f * across)
                sum += Luminance(light, Size, i % Size, i / Size) - background;
        (sum / (Math.PI / 4 * across * across) / disc).Should().BeApproximately(1, 0.01, "the disc's edge neither adds light nor loses any");
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Disc_On_One_Horizon_Leaves_None_On_The_Other(bool sun)
    {
        // The sun or the moon a tenth of a degree up, less than the disc's radius, so the way
        // opposite it lies as far below the far horizon and part of a disc there would stand above
        // it. Looked at from the other side, no pixel is brighter than the sky beside it.
        var (hours, toward) = Enumerable.Range(0, 30 * 24 * 60).Select(minute => minute / 60f)
            .Select(hour => (Hour: hour, Sun: DaySky.DiscAt(Earth, Vector3.One, hour % 24, 0, 1)?.Toward ?? -Vector3.UnitY, Moon: DaySky.MoonAt(hour % 24, 0, (int)(hour / 24)).Toward))
            .Where(at => sun || at.Sun.Y < 0).Select(at => (at.Hour, Toward: sun ? at.Sun : at.Moon))
            .MinBy(at => MathF.Abs(at.Toward.Y - MathF.Sin(float.DegreesToRadians(0.1f))));
        const int Width = 200, Height = 100;
        var light = Night(hours, Vector3.Normalize(new Vector3(-toward.X, 0.004f, -toward.Z)), 1, Width, Height, out _, shutter: sun ? 1 / 64f : 1, aperture: sun ? 8 : 1);
        for (int y = 0; y < Height; y++)
        {
            var row = Enumerable.Range(0, Width).Select(x => Luminance(light, Width, x, y)).ToArray();
            row.Max().Should().BeLessThan(row[2] * 1.5f + 1e-6f, $"row {y} holds the sky alone");
        }
    }

    // The day of the sky's first year whose midnight is the nearest to a full moon.
    private static int FullMidnight => Enumerable.Range(0, 365).MinBy(day => DaySky.MoonAt(0, 0, day).PhaseAngle);

    [Fact]
    [Trait("Category", "Unit")]
    public void The_Moons_Picture_Holds_Its_Mean_Over_The_Disc()
    {
        var picture = LoadImageFromMemory(".png", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "source", "shaders", "moon", "near_side.png")));
        picture.Width.Should().Be(picture.Height);
        var disc = Enumerable.Range(0, picture.Width * picture.Height)
            .Where(i => new Vector2(i % picture.Width + 0.5f, i / picture.Width + 0.5f) is var at && Vector2.Distance(at, new Vector2(picture.Width / 2f)) < picture.Width / 2f)
            .Average(i => picture.Data[i * 4] / 255.0);
        (disc / DaySky.MoonMapMean).Should().BeApproximately(1, 0.002);
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(0f, 0f)]
    [InlineData(-4f, 0f)]
    [InlineData(4f, 35f)]
    public void The_Moons_Seas_Stand_At_Their_Places_Whatever_The_Hour(float hour, float tilt)
    {
        // About the full moon high at midnight, low in the east four hours before and in the west
        // four after, places of the near side by their longitude, east above 0, and latitude, each
        // the mean of 9 pixels in shares of the disc's. The west of the sky is the way the moon
        // moves, to which the moon's own east lies.
        var hours = 24 * FullMidnight + hour;
        Vector3 Toward(float at) => DaySky.MoonAt(at % 24, tilt, (int)(at / 24)).Toward;
        var toMoon = Toward(hours);
        const int Size = 200;
        const float Fovy = 0.6f;
        var light = Night(hours, toMoon, Fovy, Size, Size, out var preExposure, tilt);
        var lit = Atmosphere.Moon.LitLuminance(DaySky.MoonAt(hours % 24, tilt, (int)(hours / 24)).PhaseAngle)
            * Atmosphere.Colorimetry.Luminance(Earth.Transmittance(0, toMoon.Y)) * preExposure;
        var west = Vector3.Normalize(Toward(hours + 0.05f) - Toward(hours - 0.05f));
        var north = Vector3.Normalize(-Vector3.UnitZ - toMoon * Vector3.Dot(-Vector3.UnitZ, toMoon));
        var right = Vector3.Normalize(Vector3.Cross(toMoon, Math.Abs(toMoon.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY));
        var up = Vector3.Cross(right, toMoon);
        float Share(float longitude, float latitude)
        {
            var (sinLongitude, _) = MathF.SinCos(float.DegreesToRadians(longitude));
            var (sinLatitude, cosLatitude) = MathF.SinCos(float.DegreesToRadians(latitude));
            var way = (west * (cosLatitude * sinLongitude) + north * sinLatitude) * MathF.Tan(float.DegreesToRadians(Atmosphere.Moon.AngularDiameter / 2));
            var scale = Size / 2f / MathF.Tan(float.DegreesToRadians(Fovy / 2));
            var (x, y) = ((int)(Size / 2f + Vector3.Dot(way, right) * scale), (int)(Size / 2f - Vector3.Dot(way, up) * scale));
            return Enumerable.Range(0, 9).Average(i => Luminance(light, Size, x + i % 3 - 1, y + i / 3 - 1)) / lit;
        }
        foreach (var (sea, longitude, latitude) in new[] { ("Crisium", 59f, 17f), ("Serenitatis", 18f, 27f), ("Imbrium", -16f, 35f), ("Nubium", -16f, -20f), ("Humorum", -39f, -24f) })
            Share(longitude, latitude).Should().BeLessThan(0.85f, $"Mare {sea} is dark");
        foreach (var (land, longitude, latitude) in new[] { ("the highlands by Albategnius", 5f, -14f), ("the southern highlands", 16f, -38f), ("Tycho's rim", -11f, -45f) })
            Share(longitude, latitude).Should().BeGreaterThan(1.1f, $"{land} are bright");
    }

    [NeedsVulkanTheory]
    [Trait("Category", "Render")]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Only_A_Sky_With_Air_Loads_The_Moons_Picture(bool air, int pictures)
    {
        DrawNight(24 * FullMidnight, Vector3.UnitY, 60, 32, 32, air: air);
        var textures = GetApp().World.Resource<TextureStore>();
        var held = Enumerable.Range(1, 64).Where(id => textures.SizeOf(id) is (512, 512)).ToList();
        held.Should().HaveCount(pictures);
        held.All(id => textures.HasMipmaps(id)).Should().BeTrue("a small disc is drawn from the picture's smaller levels");
    }

    [NeedsVulkanFact]
    [Trait("Category", "Render")]
    public void A_Tilted_Days_Moon_Near_Full_Is_Drawn_With_Its_Whole_Face_Lit()
    {
        // At midnight of the 25th day of a day tilted by 35 degrees, the drawn disc's sunlit pixels
        // against those of a whole disc, beside the share the light's phase angle gives.
        var (toMoon, phaseAngle) = DaySky.MoonAt(0, 35, 24);
        const int Width = 200, Height = 200;
        const float Fovy = 2;
        var light = Night(24 * 24, toMoon, Fovy, Width, Height, out var preExposure, 35);
        var lit = Atmosphere.Moon.LitLuminance(phaseAngle) * Atmosphere.Colorimetry.Luminance(Earth.Transmittance(0, toMoon.Y)) * preExposure;
        var sunlit = Enumerable.Range(0, Width * Height).Count(i => Luminance(light, Width, i % Width, i / Width) > lit * 0.2f);
        var across = Atmosphere.Moon.AngularDiameter / Fovy * Height;
        var share = sunlit / (MathF.PI / 4 * across * across);
        share.Should().BeApproximately(Atmosphere.Moon.LitShare(phaseAngle), 0.04f, "the face is lit as its light is");
        share.Should().BeGreaterThan(0.95f, "a day from full the whole face is lit");
    }

    [NeedsVulkanFact]
    [Trait("Category", "Render")]
    public void The_Window_Closed_Under_The_Night_Sky_Frees_Its_Stars_Once_The_Last_Frame_Has_Finished()
    {
        // The stars are a buffer the sky's draw reads, which closing the window freed with the
        // buffers a program loads while the frame that drew them was still on the device.
        var before = GraphicsDevice.ValidationErrors.Count;
        DrawNight(21, Vector3.Normalize(new Vector3(0, 1, -1)), 60, 32, 32);
        CloseWindow();
        GraphicsDevice.ValidationErrors.Skip(before).Should().BeEmpty("the window waits for the frame drawing the stars before it frees their buffer");
    }
}

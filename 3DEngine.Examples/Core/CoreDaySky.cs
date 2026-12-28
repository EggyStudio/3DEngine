using System.Numerics;
using static Engine.E3D;

namespace Engine.Examples;

public static class CoreDaySky
{
    // The camera's exposure value by the sun's height in degrees, from the one for a sunlit field
    // to the one for a field under a full moon.
    private static readonly (float Height, float Ev)[] Exposures =
        [(-18, -2), (-12, -1), (-6, 4.5f), (0, 10.5f), (3, 12.3f), (15, 13.6f), (90, 14)];

    // The exposure value for the moon's own sunlit face, which the night's shows as plain white.
    private const float MoonEv = 12.5f;

    public static void Run()
    {
        InitWindow(800, 450, "[core] day sky");

        // A day of two minutes from a quarter past six, its sun's path leaning 35 degrees to the
        // south, so the sun at noon and the moon at midnight stand in view. Its light comes through
        // the earth's air, which draws the sun, the moon and the stars as they are seen, and it
        // starts on the sky's 25th day, whose moon rises as the sun sets.
        SetSkyDay(new SkyDay { Minutes = 2, Tilt = 35, Atmosphere = Atmosphere.Air.Earth });
        SetSkyTime(24 * 24 + 6.25f);
        SetShadowDistance(60);

        var ground = LoadModelFromMesh(GenMeshPlane(400, 400, 1, 1));
        ground.Materials[0] = new ModelMaterial(new Color(105, 135, 80)) { Roughness = 0.9f };
        var stone = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        stone.Materials[0] = new ModelMaterial(new Color(170, 165, 155)) { Roughness = 0.8f };
        // A ring of standing stones about the eye, whose shadows turn with the sun, set half a step
        // round so the sun rises between two of them.
        var stones = Enumerable.Range(0, 12)
            .Select(i => (At: new Vector3(MathF.Cos((i + 0.5f) * MathF.Tau / 12), 0, MathF.Sin((i + 0.5f) * MathF.Tau / 12)) * 16, Height: 2.5f + i % 3))
            .ToArray();

        var close = false;

        SetTargetFPS(60);

        while (!WindowShouldClose())
        {
            if (IsKeyPressed(Key.Right)) SetSkyTime(GetSkyTime() + 1);
            if (IsKeyPressed(Key.Left)) SetSkyTime(MathF.Max(0, GetSkyTime() - 1));
            if (IsKeyPressed(Key.Space)) SetSkyDay(GetSkyDay() with { Minutes = GetSkyDay().Minutes > 0 ? 0 : 2 });
            if (IsKeyPressed(Key.Z)) close = !close;

            var toSun = ToSun(GetSkyTime(), GetSkyDay().Tilt);
            var day = toSun.Y > -0.05f;
            var toward = day ? toSun : ToMoon(GetSkyTime(), GetSkyDay().Tilt);
            var camera = close ? Close(toward) : Facing(toward);
            // Aperture 4 at ISO 100, the shutter open for as long as the exposure value asks.
            SetCameraExposure(100, 16 / MathF.Pow(2, close && !day ? MoonEv : ExposureUnder(toSun)), 4);

            BeginDrawing();
            ClearBackground(Color.Black);

            BeginMode3D(camera);
            DrawSkybox();
            DrawModel(ground, Vector3.Zero, 1, Color.White);
            foreach (var (at, height) in stones)
                DrawModelEx(stone, at + new Vector3(0, height / 2, 0), Vector3.UnitY, 0, new Vector3(1.2f, height, 0.8f), Color.White);
            EndMode3D();

            var hours = GetSkyTime();
            var (hour, minute) = ((int)(hours % 24), (int)(hours * 60 % 60));
            DrawText($"{hour:00}:{minute:00} of day {(int)(hours / 24) + 1}", 10, 10, 20, Color.White);
            DrawText(GetSkyDay().Minutes > 0 ? "Left and Right move an hour, Space stops the day, Z looks close" : "Left and Right move an hour, Space starts the day, Z looks close",
                10, 420, 20, Color.White);

            EndDrawing();
        }

        UnloadModel(ground);
        UnloadModel(stone);
        CloseWindow();
    }

    // The way toward the sun. It rises at +X at 6, the sky turning 15 degrees an hour about its
    // axis from north to south, and its path leans the day's tilt toward +Z, the south.
    private static Vector3 ToSun(float hours, float tilt) => OnPath((hours - 6) * 15, tilt);

    // The way toward the moon, on the sun's path and behind the sun by the share of the month
    // gone, the sky's first day being the 79th of the year.
    private static Vector3 ToMoon(float hours, float tilt)
    {
        var clock = new Atmosphere.SkyClock { Hour = hours % 24, DayOfYear = (79 + (int)(hours / 24)) % 365, Latitude = 0 };
        return OnPath((hours - 6) * 15 - clock.MoonPhase * 360, tilt);
    }

    private static Vector3 OnPath(float degrees, float tilt)
    {
        var (lean, turn) = (float.DegreesToRadians(tilt), float.DegreesToRadians(degrees % 360));
        return new Vector3(MathF.Cos(lean) * MathF.Cos(turn), MathF.Cos(lean) * MathF.Sin(turn), MathF.Sin(lean));
    }

    // The exposure value for the light the sun's height leaves, as a photographer sets it, since
    // a night under the moon is some sixteen stops darker than noon.
    private static float ExposureUnder(Vector3 toSun)
    {
        var height = Math.Clamp(float.RadiansToDegrees(MathF.Asin(toSun.Y)), Exposures[0].Height, Exposures[^1].Height);
        var next = Math.Max(1, Array.FindIndex(Exposures, e => e.Height >= height));
        var (from, to) = (Exposures[next - 1], Exposures[next]);
        return float.Lerp(from.Ev, to.Ev, (height - from.Height) / (to.Height - from.Height));
    }

    // The eye turned to the sun or the moon itself through a narrow lens, in which either, half a
    // degree across, fills a fifth of the picture's height.
    private static Camera3D Close(Vector3 toward)
    {
        var eye = new Vector3(0, 1.7f, 0);
        return new Camera3D(eye, eye + toward, Vector3.UnitY, 2.5f);
    }

    // The eye among the stones, looking along the ground toward a way in the sky, tipped up 25
    // degrees.
    private static Camera3D Facing(Vector3 toward)
    {
        var level = Vector3.Normalize(new Vector3(toward.X, 0, toward.Z));
        var eye = new Vector3(0, 1.7f, 0);
        return new Camera3D(eye, eye + level + Vector3.UnitY * MathF.Tan(float.DegreesToRadians(25)), Vector3.UnitY, 70);
    }
}

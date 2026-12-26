using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine;

/// <summary>
/// The lights the split cascades' store was last told of, by which each frame's are compared and
/// the boxes of the world whose light changed are given.
/// </summary>
/// <remarks>
/// A probe at rest sends no ray that would find a change, so its light stands until a change is
/// told. Each light is kept as it was when it was last told, and the frame's is compared with that
/// and not with the frame before's, so a light that changes by less than is told in any one frame,
/// as a sun that sets over minutes, is told once it has changed by as much. Each is kept apart from
/// the others, so one that changes at every frame does not take the slow change of another as told.
/// The light of a lamp and of a glow light is compared with the range it held
/// (<see cref="LightOfLate"/>), so a flicker is told by its first swings and as it ends.
/// </remarks>
internal sealed class ToldLights
{
    // The sun's way and light and the sky's, four values each, and the gain.
    private const int Head = 13;

    // A lamp's values, as LightUboEntry lays them out.
    private const int LampValues = 16;

    // A glow light's values, as GlowLights.Write lays them out.
    private const int GlowValues = GlowLights.Bytes / 4;

    // Where a lamp's light and a glow light's lie among its values.
    private const int LampLight = 8, GlowLight = 16;

    private const int Glows = Head + LightingUboPacker.MaxLights * LampValues;
    private const int Values = Glows + GlowLights.Most * GlowValues;

    // The part of itself by which a light, or of a unit by which a place, differs and is told.
    internal const float Part = 0.01f;

    // The least normal half float, which the field's cells keep their light in, below which a
    // lamp's light on a surface is not counted in its reach and a light is none.
    private const float LeastKeptLight = 1f / 16384;

    private readonly float[] _told = new float[Values];
    private readonly float[] _now = new float[Values];
    private readonly LightOfLate[] _late = new LightOfLate[LightingUboPacker.MaxLights + GlowLights.Most];
    private EnvironmentMap? _sky;
    private GlobalIlluminationSettings.AtHits _hits;
    private bool _any;

    /// <summary>
    /// Compares a frame's lights, in <c>gi.slang</c>'s <c>GiLights</c> and in world numbers, with
    /// those last told, adds the boxes of the lamps and the glow lights that changed to
    /// <paramref name="boxes"/>, one's before and its box after where it moved, and keeps those as
    /// told.
    /// Gives whether the sun, the sky, the gain or what a hit takes of the lights changed, which
    /// changes the light everywhere and takes every light as told.
    /// </summary>
    /// <param name="lights">The frame's lights.</param>
    /// <param name="sky">The map the sky's cube the rays read was drawn from, or null.</param>
    /// <param name="hits">The settings a ray's hit reads.</param>
    /// <param name="seconds">The seconds the frame took.</param>
    /// <param name="boxes">The boxes, which those of the frame are added to.</param>
    public bool Tell(ReadOnlySpan<byte> lights, EnvironmentMap? sky, GlobalIlluminationSettings.AtHits hits, float seconds, List<SceneFieldPlan.Box> boxes)
    {
        Read(lights, _now);
        var first = !_any;
        _any = true;
        var whole = first || hits != _hits || SkyDiffers(_sky, sky) || HeadDiffers(_told, _now);
        if (whole)
        {
            _now.AsSpan(0, Head).CopyTo(_told);
            (_sky, _hits) = (sky, hits);
        }
        for (int at = Head, n = 0; at < Values; at += at < Glows ? LampValues : GlowValues, n++)
        {
            var lamp = at < Glows;
            var told = _told.AsSpan(at, lamp ? LampValues : GlowValues);
            var now = _now.AsSpan(at, lamp ? LampValues : GlowValues);
            var light = Three(now, lamp ? LampLight : GlowLight);
            ref var late = ref _late[n];
            if (first) late = LightOfLate.At(light);
            // A light that is none has no place, so it goes out where it was last told.
            var moved = now[3] != 0 && (lamp ? LampMoved(told, now) : GlowMoved(told, now));
            var (held, holds) = (late.Brightest, Brightest(light));
            if (!late.Take(light, seconds, moved) && !whole) continue;
            if (!whole && BoxOf(told, lamp, moved ? held : MathF.Max(held, holds)) is { } before) boxes.Add(before);
            if (!whole && moved && BoxOf(now, lamp, holds) is { } after) boxes.Add(after);
            if (now[3] != 0) now.CopyTo(told);
            late.Tell(light);
        }
        return whole && !first;
    }

    /// <summary>
    /// Moves the lights last told by a whole step a program moved its world by, so the step is no
    /// change of them.
    /// </summary>
    public void Move(WorldStep step)
    {
        for (int at = Head; at < Values; at += at < Glows ? LampValues : GlowValues)
            if (_told[at + 3] != 0)
            {
                _told[at] = (float)(_told[at] + step.X);
                _told[at + 1] = (float)(_told[at + 1] + step.Y);
                _told[at + 2] = (float)(_told[at + 2] + step.Z);
            }
    }

    /// <summary>
    /// Whether the lights of <paramref name="after"/> differ from those of
    /// <paramref name="before"/> by as much as is told.
    /// </summary>
    internal static bool Differ(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        var (told, boxes) = (new ToldLights(), new List<SceneFieldPlan.Box>());
        told.Tell(before, null, default, 0, boxes);
        return told.Tell(after, null, default, 0, boxes) || boxes.Count > 0;
    }

    // The values of a frame's lights that change the light, each light that is none left at zero, a
    // place that holds none of them or one too faint to be kept, so one that fades out is told as
    // it goes and one that is dark is not told as it moves. The frame's number and the sun's map,
    // which move with the frames and the camera, are left out, as is what is found from the glow
    // lights, their count, the box about them and which are kept.
    private static void Read(ReadOnlySpan<byte> lights, float[] values)
    {
        var floats = MemoryMarshal.Cast<byte, float>(lights);
        Array.Clear(values);
        floats[..12].CopyTo(values);
        values[12] = floats[14];
        floats.Slice(16, Math.Clamp((int)floats[12], 0, LightingUboPacker.MaxLights) * LampValues).CopyTo(values.AsSpan(Head));
        var glows = floats[(GlowLights.Offset / 4)..];
        glows.Slice(GlowLights.Head / 4, Math.Clamp((int)glows[0], 0, GlowLights.Most) * GlowValues).CopyTo(values.AsSpan(Glows));
        if (Faint(values, 4)) Array.Clear(values, 0, 8);
        // Where a map stands in for the sky its color is what the map is multiplied by.
        if (values[11] == 0 && Faint(values, 8)) Array.Clear(values, 8, 3);
        for (int at = Head; at < Glows; at += LampValues)
            if (Faint(values, at + LampLight)) Array.Clear(values, at, LampValues);
        for (int at = Glows; at < Values; at += GlowValues)
            if (Faint(values, at + GlowLight)) Array.Clear(values, at, GlowValues);
    }

    /// <summary>A color's brightest channel.</summary>
    internal static float Brightest(Vector3 color) => MathF.Max(color.X, MathF.Max(color.Y, color.Z));

    private static bool Faint(ReadOnlySpan<float> values, int at) => Brightest(Three(values, at)) < LeastKeptLight;

    // Whether the sky's map is another, a map of an image by itself and an air's by what it is
    // drawn from, since a running day draws a new one from nearly the same air every little while.
    private static bool SkyDiffers(EnvironmentMap? was, EnvironmentMap? now)
    {
        if (ReferenceEquals(was, now)) return false;
        if (was?.Air is not { } before || now?.Air is not { } after) return true;
        return !before.SameAir(after) || Turned(before.SunToward, after.SunToward) || Shaded(before.Light, after.Light) || Shaded(before.Night, after.Night);
    }

    private static bool HeadDiffers(ReadOnlySpan<float> was, ReadOnlySpan<float> now) =>
        Turned(was, now, 0) || Apart(was[3], now[3]) || Shaded(was, now, 4) || Shaded(was, now, 8) || Apart(was[11], now[11]) || Apart(was[12], now[12]);

    // A lamp's place, its kind, its way, its range, whether it casts shadows and its cone.
    private static bool LampMoved(ReadOnlySpan<float> was, ReadOnlySpan<float> now) =>
        Moved(was, now) || Apart(was[3], now[3]) || Turned(was, now, 4) || Apart(was[7], now[7]) || Apart(was[11], now[11])
        || Apart(was[12], now[12]) || Apart(was[13], now[13]);

    // A glow light's middle, its reach, its half sides, and its surface's share with the faces that
    // emit, which lie two apart from one another.
    private static bool GlowMoved(ReadOnlySpan<float> was, ReadOnlySpan<float> now) =>
        Moved(was, now) || Apart(was[3], now[3]) || Turned(was, now, 4) || Turned(was, now, 8) || Turned(was, now, 12)
        || MathF.Abs(was[19] - now[19]) > Part;

    // Whether a light's place moved, told in parts of a unit, since a place far from the world's
    // origin is large and a hundredth of it spans rooms.
    private static bool Moved(ReadOnlySpan<float> was, ReadOnlySpan<float> now) =>
        MathF.Abs(was[0] - now[0]) > Part || MathF.Abs(was[1] - now[1]) > Part || MathF.Abs(was[2] - now[2]) > Part;

    // Whether a way or a side lies apart by a part of the longer of the two.
    private static bool Turned(ReadOnlySpan<float> was, ReadOnlySpan<float> now, int at) => Turned(Three(was, at), Three(now, at));

    private static bool Turned(Vector3 was, Vector3 now) => Vector3.DistanceSquared(was, now) > Part * Part * MathF.Max(was.LengthSquared(), now.LengthSquared());

    // Whether a color differs by a part of its brightest channel, so a faint light is told as a
    // bright one is and a channel a light hardly has is not told apart.
    private static bool Shaded(ReadOnlySpan<float> was, ReadOnlySpan<float> now, int at) => Shaded(Three(was, at), Three(now, at));

    /// <summary>Whether a color differs from another by a part of the brightest channel.</summary>
    internal static bool Shaded(Vector3 was, Vector3 now) => Brightest(Vector3.Abs(was - now)) > Part * Brightest(Vector3.Max(was, now));

    private static Vector3 Three(ReadOnlySpan<float> values, int at) => new(values[at], values[at + 1], values[at + 2]);

    private static bool Apart(float was, float now) => MathF.Abs(was - now) > Part * MathF.Max(1, MathF.Max(MathF.Abs(was), MathF.Abs(now)));

    // The box a light reaches, its place grown along each axis by its reach, or null where the
    // place holds none or its brightest channel is none. A glow light's reach is its own and a
    // lamp's its range where it has one, and else the distance past which its light on a surface,
    // that channel over the distance squared, falls below what the field's cells keep.
    private static SceneFieldPlan.Box? BoxOf(ReadOnlySpan<float> light, bool lamp, float brightest)
    {
        if (light[3] == 0 || brightest <= 0) return null;
        var reach = !lamp ? light[3] : light[7] > 0 ? light[7] : MathF.Sqrt(brightest / LeastKeptLight);
        var place = Three(light, 0);
        return new SceneFieldPlan.Box(place, place).Grown(reach);
    }
}

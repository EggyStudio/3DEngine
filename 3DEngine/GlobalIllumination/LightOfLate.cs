using System.Numerics;

namespace Engine;

/// <summary>
/// The light a lamp held of late, by which a change of it is told apart from a flicker.
/// </summary>
/// <remarks>
/// A probe that takes a flickering lamp's light ray by ray holds the flicker's mean, and one that
/// lets its light go at every swing holds a few rays of it, which is seen as grain. A lamp's light
/// is therefore told once it leaves the range it held when it was last told. That range is the
/// least and the most of its last frames and not of the last alone, so a flicker is told by its
/// first swings and stays within it from there on. A light that stands again is told once more
/// where it was seen to change since, so what was taken of the flicker is let go. A lamp that comes
/// on, goes out or moves is told at once and its range starts over, since none of these is a swing
/// of the flicker it had.
/// </remarks>
internal struct LightOfLate
{
    /// <summary>
    /// The frames and the seconds, both of which a light stands for before it is taken to stand,
    /// and which each of the two spans its range is kept over takes to fill, the older let go as
    /// the younger does. The seconds hold the swings of a slow flame where frames are short.
    /// </summary>
    public const int SpanFrames = 32;

    /// <inheritdoc cref="SpanFrames" />
    public const float SpanSeconds = 0.5f;

    // The share of the range of its last frames by which a light leaves the range it was told
    // with, so a swing a little past the ones before it is part of the same flicker.
    private const float Past = 0.25f;

    private Bounds _told, _since, _older, _younger, _stands;
    private Age _filled, _stood;

    /// <summary>The light's brightest channel in the range it was told with or since.</summary>
    public readonly float Brightest => MathF.Max(ToldLights.Brightest(_told.Most), ToldLights.Brightest(_since.Most));

    /// <summary>
    /// The middle of the range the light held over its last two spans, or of the light it stands at
    /// once it stood for a span, which the field's cells hold of an emitter.
    /// </summary>
    public readonly Vector3 Middle
    {
        get
        {
            var range = _stood.Full ? _stands : _older.With(_younger);
            return (range.Least + range.Most) / 2;
        }
    }

    /// <summary>Starts at a light that is told, with no frame before it.</summary>
    public static LightOfLate At(Vector3 light)
    {
        var bounds = new Bounds(light, light);
        return new LightOfLate { _told = bounds, _since = bounds, _older = bounds, _younger = bounds, _stands = bounds };
    }

    /// <summary>
    /// Takes a frame's light and gives whether it is to be told, which <see cref="Tell"/> then
    /// notes.
    /// </summary>
    /// <param name="light">The light, zero where the lamp is out.</param>
    /// <param name="seconds">The seconds the frame took.</param>
    /// <param name="moved">Whether the lamp moved, or another stands in its place.</param>
    public bool Take(Vector3 light, float seconds, bool moved)
    {
        // The light stood at is none or some, never both, so it says whether the lamp was lit.
        if (moved || ToldLights.Brightest(light) > 0 != ToldLights.Brightest(_stands.Most) > 0)
        {
            this = At(light);
            return true;
        }
        _filled = _filled.After(seconds);
        if (_filled.Full) (_older, _younger, _filled) = (_younger, new Bounds(light, light), default);
        _younger = _younger.With(light);
        _since = _since.With(light);
        _stands = _stands.With(light);
        _stood = _stood.After(seconds);
        if (_stands.Wide) (_stands, _stood) = (new Bounds(light, light), default);
        if (_stood.Full)
        {
            if (_since.Wide) return true;
            _told = _since;
        }
        var past = Vector3.Max(_told.Least - light, light - _told.Most);
        var brightest = MathF.Max(ToldLights.Brightest(_told.Most), ToldLights.Brightest(light));
        return ToldLights.Brightest(past) > MathF.Max(ToldLights.Part * brightest, Past * _older.With(_younger).Width);
    }

    /// <summary>Notes that the light taken last was told.</summary>
    public void Tell(Vector3 light)
    {
        _since = new Bounds(light, light);
        _told = _stood.Full ? _since : _older.With(_younger);
    }

    // The frames and the seconds since a span began, which are counted until it is full.
    private readonly record struct Age(int Frames, float Seconds)
    {
        public bool Full => Frames >= SpanFrames && Seconds >= SpanSeconds;

        public Age After(float seconds) => Full ? this : new(Frames + 1, Seconds + seconds);
    }

    // The least and the most of each channel of a light over some frames.
    private readonly record struct Bounds(Vector3 Least, Vector3 Most)
    {
        public float Width => ToldLights.Brightest(Most - Least);

        // Whether the light changed over the frames by as much as is told.
        public bool Wide => ToldLights.Shaded(Least, Most);

        public Bounds With(Vector3 light) => new(Vector3.Min(Least, light), Vector3.Max(Most, light));

        public Bounds With(Bounds other) => new(Vector3.Min(Least, other.Least), Vector3.Max(Most, other.Most));
    }
}

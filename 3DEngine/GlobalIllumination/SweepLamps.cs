using System.Numerics;

namespace Engine;

/// <summary>
/// The lamps each cascade of the swept light was last lit by. In its turn a cascade's cells are
/// worked again where a lamp of the frame is none of those, or one of those is none of the frame's,
/// and where a lamp reaches a box the field was built again in since.
/// </summary>
internal sealed class SweepLamps
{
    /// <summary>The numbers of a lamp, its place and its reach the first four.</summary>
    public const int Lamp = GlowLights.Bytes / 4;

    /// <summary>
    /// The places a turn names, past which every cell of the cascade is worked. A lamp that moved
    /// names two, where it was and where it is, so eight moving lamps fill them.
    /// </summary>
    public const int Most = 16;

    /// <summary>
    /// The cells a change of the field is named wider than it is on every side, since a point
    /// within one and a half cells of a cascade's side, or of the cells that wait in it, is read in
    /// the next cascade out (<c>fieldCascade</c>), so a move changes the reads there too.
    /// </summary>
    public const int Beside = 2;

    private readonly float[]?[] _lit = new float[]?[SweepTurns.Round];
    private readonly List<(Vector3 Low, Vector3 High)>[] _built = [[], [], [], []];

    /// <summary>
    /// Names a box the field was built again in, which every cascade reads in its next turn.
    /// </summary>
    public void Built(Vector3 low, Vector3 high)
    {
        foreach (var boxes in _built) boxes.Add((low, high));
    }

    /// <summary>
    /// Lets go of what the cascades were lit by, so each works every cell in its next turn.
    /// </summary>
    public void Forget()
    {
        Array.Clear(_lit);
        foreach (var boxes in _built) boxes.Clear();
    }

    /// <summary>
    /// Begins a cascade's turn with the frame's lamps, in the numbers of the world, and says how
    /// many places its cells are worked again within, or -1 for every cell.
    /// </summary>
    public int Turn(int cascade, ReadOnlySpan<float> lamps, Span<Vector4> places)
    {
        var (lit, boxes) = (_lit[cascade], _built[cascade]);
        var first = lit is null;
        lit ??= [];
        Span<bool> stayed = stackalloc bool[lit.Length / Lamp];
        int count = 0;
        for (int i = 0; i < lamps.Length; i += Lamp)
        {
            var lamp = lamps.Slice(i, Lamp);
            int was = 0;
            while (was < stayed.Length && (stayed[was] || !lamp.SequenceEqual(lit.AsSpan(was * Lamp, Lamp)))) was++;
            bool same = was < stayed.Length;
            if (same) stayed[was] = true;
            if (!same || Reaches(lamp, boxes)) Add(lamp, places, ref count);
        }
        for (int was = 0; was < stayed.Length; was++)
            if (!stayed[was]) Add(lit.AsSpan(was * Lamp, Lamp), places, ref count);
        if (first || lit.Length != lamps.Length) _lit[cascade] = lit = new float[lamps.Length];
        lamps.CopyTo(lit);
        boxes.Clear();
        return first || count > Most ? -1 : count;
    }

    private static void Add(ReadOnlySpan<float> lamp, Span<Vector4> places, ref int count)
    {
        if (count < Most) places[count] = new(lamp[0], lamp[1], lamp[2], lamp[3]);
        count++;
    }

    private static bool Reaches(ReadOnlySpan<float> lamp, List<(Vector3 Low, Vector3 High)> boxes)
    {
        var place = new Vector3(lamp[0], lamp[1], lamp[2]);
        foreach (var (low, high) in boxes)
            if (Vector3.Distance(Vector3.Clamp(place, low, high), place) < lamp[3]) return true;
        return false;
    }
}

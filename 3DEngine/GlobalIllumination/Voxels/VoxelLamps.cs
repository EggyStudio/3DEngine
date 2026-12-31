using System.Numerics;
using RadianceCascades;

namespace Engine;

/// <summary>
/// The lamps the light in the voxel store is kept of, each at one place of the module's table
/// from frame to frame, since another lamp at a place counts as one that moved.
/// </summary>
internal sealed class VoxelLamps
{
    // How far a lamp moves in a frame and is still taken as the one that stood there.
    private const float SameLamp = 2;

    private readonly VoxelLamp?[] _held = new VoxelLamp?[VoxelLightShape.Lamps];
    private readonly uint[] _drawn = new uint[(VoxelLightShape.Lamps + 31) / 32];
    private readonly List<(VoxelLamp Lamp, bool Drawn)> _found = new(VoxelLightShape.Lamps);

    /// <summary>The lamps by the place each is kept at, null where none stands.</summary>
    public IReadOnlyList<VoxelLamp?> Held => _held;

    /// <summary>
    /// The places whose lamp the model pass lights the pixels by itself, a bit a place, so the
    /// cells give a pixel none of its light but what it sent about.
    /// </summary>
    public ReadOnlySpan<uint> Drawn => _drawn;

    /// <summary>Begins a frame's lamps, those of the frame before keeping their places.</summary>
    public void Clear() => _found.Clear();

    /// <summary>Names a lamp of the frame, let go where the table is full.</summary>
    /// <param name="place">Its place in the world.</param>
    /// <param name="light">What a face of one unit's area a unit off takes that faces it.</param>
    /// <param name="size">How far about its place the faces in the store are its own.</param>
    /// <param name="drawn">Whether the model pass lights the pixels by it itself.</param>
    public void Add(Vector3 place, Vector3 light, float size, bool drawn)
    {
        if (_found.Count < _held.Length) _found.Add((new VoxelLamp(place, light, size), drawn));
    }

    /// <summary>
    /// Puts the lamps named into their places, each where it stood in the frame before, or where
    /// the nearest one of its kind did, and those that come where none stands.
    /// </summary>
    public void Keep()
    {
        Span<bool> kept = stackalloc bool[_held.Length], taken = stackalloc bool[_held.Length];
        // Those that stand still first, so a lamp that goes out leaves its place to none of its
        // neighbors.
        for (int l = 0; l < _held.Length; l++) Match(l, 0, kept, taken);
        for (int l = 0; l < _held.Length; l++) Match(l, SameLamp, kept, taken);
        for (int l = 0; l < _held.Length; l++)
            if (!kept[l]) _held[l] = null;
        for (int l = 0, i = 0; l < _held.Length; l++)
        {
            if (_held[l] is not null) continue;
            while (i < _found.Count && taken[i]) i++;
            if (i == _found.Count) break;
            Put(l, i++);
        }
    }

    // Keeps the lamp at a place where one named and not yet taken stands within a distance of it.
    private void Match(int place, float within, Span<bool> kept, Span<bool> taken)
    {
        if (kept[place] || _held[place] is not { } was) return;
        var (drawn, nearest, least) = (IsDrawn(place), -1, within);
        for (int i = 0; i < _found.Count; i++)
            if (!taken[i] && _found[i].Drawn == drawn && Vector3.Distance(_found[i].Lamp.Place, was.Place) is var far && far <= least)
            {
                (nearest, least) = (i, far);
                if (far == 0) break;
            }
        if (nearest < 0) return;
        (kept[place], taken[nearest]) = (true, true);
        Put(place, nearest);
    }

    private bool IsDrawn(int place) => (_drawn[place >> 5] >> (place & 31) & 1) != 0;

    private void Put(int place, int found)
    {
        _held[place] = _found[found].Lamp;
        var bit = 1u << (place & 31);
        _drawn[place >> 5] = _found[found].Drawn ? _drawn[place >> 5] | bit : _drawn[place >> 5] & ~bit;
    }
}

using System.Numerics;
using System.Runtime.InteropServices;
using RadianceCascades;

namespace Engine;

/// <summary>
/// The buffers the light in the voxel store is kept in (<c>gi_voxel_light.slang</c>), of the
/// sizes the module gives for its shape (<see cref="VoxelLightShape"/>).
/// </summary>
internal sealed class GpuVoxelLight : IDisposable
{
    private static readonly string[] Names = ["cells", "links", "light", "table", "lists"];

    private GpuVoxelLight(IBuffer[] held, IBuffer numbers, IBuffer copies) => (Held, Numbers, Copies) = (held, numbers, copies);

    /// <summary>
    /// The light's cells, their links, what they send, the table they are found in and its lists,
    /// all nought before the first frame and kept from frame to frame.
    /// </summary>
    public IReadOnlyList<IBuffer> Held { get; }

    /// <summary>The frame's numbers (<see cref="VoxelLightFrames.Write"/>).</summary>
    public IBuffer Numbers { get; }

    /// <summary>What moves in the store and where it stands (<see cref="VoxelMovers"/>).</summary>
    public IBuffer Copies { get; }

    /// <summary>
    /// Whether no frame has worked it out yet, so the first clears what its memory held.
    /// </summary>
    public bool Anew { get; set; } = true;

    /// <summary>The bytes of GPU memory it takes.</summary>
    public ulong Bytes => Held.Aggregate(Numbers.Description.Size + Copies.Description.Size, (sum, buffer) => sum + buffer.Description.Size);

    /// <summary>Makes the buffers for a shape, what they hold not yet written.</summary>
    public static GpuVoxelLight Create(GraphicsDevice device, VoxelLightShape shape)
    {
        var held = Names.Select(name =>
        {
            var made = device.CreateBuffer(new BufferDesc((ulong)shape.Bytes[name], BufferUsage.Storage | BufferUsage.TransferDst));
            device.Name(made, $"Voxel light's {name}");
            return made;
        }).ToArray();
        var numbers = device.CreateBuffer(new BufferDesc(4 * VoxelLightFrames.Floats, BufferUsage.Uniform | BufferUsage.TransferDst));
        device.Name(numbers, "Voxel light's numbers");
        var copies = device.CreateBuffer(new BufferDesc(4 * (ulong)VoxelMovers.Shape.Uints, BufferUsage.Storage | BufferUsage.TransferDst));
        device.Name(copies, "Voxel light's copies");
        return new GpuVoxelLight(held, numbers, copies);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Numbers.Dispose();
        Copies.Dispose();
        foreach (var buffer in Held) buffer.Dispose();
    }
}

/// <summary>
/// The frames of the light in the voxel store, the lamps it keeps by their places, what changed
/// since the frame before and the dispatches of each.
/// </summary>
internal sealed class VoxelLightFrames(VoxelStoreShape store, int? viewCells = null)
{
    /// <summary>
    /// The floats of a frame's numbers, as <c>gi_voxel_light.slang</c> lays them out.
    /// </summary>
    public const int Floats = 180;

    /// <summary>
    /// The shape of the light, the module's defaults but for the cells of the points seen where
    /// their number is given.
    /// </summary>
    public VoxelLightShape Shape { get; } = viewCells is { } cells ? new() { ViewCells = cells } : new();

    // Up to 4,096 rays a frame find the light beside what moves again, since with fewer the light
    // on a mesh that stops takes more frames to come to rest.
    private static readonly VoxelLightSettings Settings = new() { MovingRays = 4_096 };

    // Where the numbers lie, in floats.
    private const int StoreAt = 28, EyeAt = 32, CornerAt = 36, RightAt = 40, DownAt = 44, AheadAt = 48, SizeAt = 52, ShapeAt = 56, AsksAt = 60, WidthsAt = 64,
        TurnAt = 68, BoxesAt = 72, LampsAt = 136, SunAt = 168, CopiesAt = 176;

    // Where the frame's lights lie among the floats of theirs (gi.slang), the sun's way and its
    // color, the sky's color with whether an environment map colors it, their count and the first
    // lamp with the floats of each.
    private const int GivenSun = 0, GivenSunColor = 4, GivenSky = 8, GivenCount = 12, GivenLamps = 16, LampFloats = 16, MostGiven = 16;

    // The height of a window whose pixels the light's cells are measured by, the one the module
    // gives their width for (VoxelLightSettings.CellPixels), so a larger window takes no more.
    private const float PixelsHigh = 720;

    // How far a lamp moves in a frame and is still taken as the one that stood there.
    private const float SameLamp = 2;

    // The part of its size a light changes by before every surface is asked for its light again.
    private const float Told = 0.01f;

    private readonly VoxelLightChanges _changes = new(store);
    private readonly List<VoxelLightStep> _steps = [];
    private readonly Vector3?[] _lamps = new Vector3?[VoxelLightShape.Lamps];
    private readonly Vector3[] _sent = new Vector3[VoxelLightShape.Lamps];
    private readonly float[] _now = new float[ToldFloats], _told = new float[ToldFloats];
    private object? _toldSky;
    private bool _changed = true;
    private uint _frame;

    // The sun's way and light, the sky's color and each lamp's place and light.
    private const int ToldFloats = 12 + 8 * VoxelLightShape.Lamps;

    /// <summary>The dispatches of the frame last written.</summary>
    public IReadOnlyList<VoxelLightStep> Steps => _steps;

    /// <summary>The lamps it holds light of, by the place each is kept at.</summary>
    public IReadOnlyList<Vector3?> Lamps => _lamps;

    /// <summary>Names a box in which the store changed for the next frame.</summary>
    public void Change(SceneFieldPlan.Box box)
    {
        _changes.Add(box.Min, box.Max);
        _changed = true;
    }

    /// <summary>
    /// Takes the lamps the light is kept of, the point lights that send the most about the eye,
    /// each in the place it had the frame before.
    /// </summary>
    /// <param name="given">The frame's lights in the world's own numbers.</param>
    /// <param name="eye">The eye in the world.</param>
    public void TakeLamps(ReadOnlySpan<float> given, Vector3 eye)
    {
        var found = new List<(float Much, Vector3 At, Vector3 Sent)>();
        for (int i = 0; i < Math.Min((int)given[GivenCount], MostGiven); i++)
        {
            var lamp = given.Slice(GivenLamps + LampFloats * i, LampFloats);
            // A spot light sends its light in a cone, which the light kept of a lamp knows
            // nothing of.
            if ((LightKind)(int)lamp[3] != LightKind.Point) continue;
            var (at, sent) = (new Vector3(lamp[0], lamp[1], lamp[2]), new Vector3(lamp[8], lamp[9], lamp[10]));
            var much = Math.Max(sent.X, Math.Max(sent.Y, sent.Z)) / Math.Max(1, Vector3.DistanceSquared(at, eye));
            if (much > 0) found.Add((much, at, sent));
        }
        List<(float Much, Vector3 At, Vector3 Sent)> taken = [.. found.OrderByDescending(lamp => lamp.Much).Take(_lamps.Length)];
        for (int l = 0; l < _lamps.Length; l++)
        {
            var kept = -1;
            if (_lamps[l] is { } was)
                for (int i = 0; i < taken.Count; i++)
                    if (Vector3.Distance(taken[i].At, was) is var far && far <= SameLamp && (kept < 0 || far < Vector3.Distance(taken[kept].At, was))) kept = i;
            _lamps[l] = kept < 0 ? null : taken[kept].At;
            if (kept < 0) continue;
            _sent[l] = taken[kept].Sent;
            taken.RemoveAt(kept);
        }
        for (int l = 0; l < _lamps.Length && taken.Count > 0; l++)
            if (_lamps[l] is null)
            {
                (_lamps[l], _sent[l]) = (taken[0].At, taken[0].Sent);
                taken.RemoveAt(0);
            }
    }

    /// <summary>
    /// Writes a frame's numbers for the pixels of a depth and lays out its dispatches.
    /// </summary>
    /// <param name="to">The numbers, <see cref="Floats"/> of them.</param>
    /// <param name="corners">The corner of each level's box in the world.</param>
    /// <param name="given">The frame's lights in the world's own numbers.</param>
    /// <param name="fromEye">Clip space back to the way from the eye.</param>
    /// <param name="eye">The eye in the world.</param>
    /// <param name="size">The depth's texels.</param>
    /// <param name="sky">The environment map the light from all around is read from.</param>
    /// <param name="movers">What moves in the store, where anything did.</param>
    public void Write(Span<float> to, IReadOnlyList<Vector3> corners, ReadOnlySpan<float> given, Matrix4x4 fromEye, Vector3 eye, Extent2D size, object? sky,
        VoxelMovers? movers = null)
    {
        to.Clear();
        TakeLamps(given, eye);
        var uints = MemoryMarshal.Cast<float, uint>(to);
        for (int l = 0; l < corners.Count; l++) Put(to, 4 * l, corners[l], store.CellOf(l));

        Vector3 Way(float x, float y)
        {
            var way = Vector4.Transform(new Vector4(x, y, 0.5f, 1), fromEye);
            return new Vector3(way.X, way.Y, way.Z) / way.W;
        }
        var ahead = Vector3.Normalize(Way(0, 0));
        // The way through a place of the picture to the plane a length of 1 ahead.
        Vector3 Flat(float x, float y) => Way(x, y) is var way ? way / Vector3.Dot(way, ahead) : default;
        var corner = Flat(-1, -1);
        Put(to, EyeAt, eye, (Flat(0, 1) - Flat(0, -1)).Length() / PixelsHigh);
        Put(to, CornerAt, corner, Settings.Band);
        Put(to, RightAt, (Flat(1, -1) - corner) / size.Width, Settings.Kept);
        Put(to, DownAt, (Flat(-1, 1) - corner) / size.Height, Settings.Noises);
        Put(to, AheadAt, ahead, 0);

        var sunned = given[GivenSun + 3] > 0.5f;
        var way = new Vector3(given[GivenSun], given[GivenSun + 1], given[GivenSun + 2]);
        Put(to, SunAt, way, sunned ? 1 : 0);
        Put(to, SunAt + 4, new Vector3(given[GivenSunColor], given[GivenSunColor + 1], given[GivenSunColor + 2]), 0);
        // A lamp's light is held over pi there, and the engine's is not.
        for (int l = 0; l < _lamps.Length; l++)
        {
            if (_lamps[l] is not { } place) continue;
            Put(to, LampsAt + 4 * l, place, 1);
            Put(to, LampsAt + 4 * (_lamps.Length + l), _sent[l] * MathF.PI, 0);
        }

        movers?.Copies.Tell(_changes);
        var turn = _changes.Next(corners, sunned ? way : null, _lamps);
        if (turn is { } moves)
        {
            (uints[TurnAt], uints[TurnAt + 1], uints[TurnAt + 2], uints[TurnAt + 3]) = ((uint)moves.Part, (uint)moves.Boxes.Count, moves.Lights, moves.Back);
            for (int b = 0; b < moves.Boxes.Count; b++)
            {
                Put(to, BoxesAt + 8 * b, moves.Boxes[b].Low, moves.Boxes[b].Margin);
                Put(to, BoxesAt + 8 * b + 4, moves.Boxes[b].High, 0);
                uints[BoxesAt + 8 * b + 7] = moves.Boxes[b].Copy;
            }
        }
        (uints[StoreAt], uints[StoreAt + 1], uints[StoreAt + 2], uints[StoreAt + 3]) =
            ((uint)store.Levels, (uint)store.Side, (uint)store.LevelRegions, turn is { Opens: true } ? 1u : 0u);
        (uints[SizeAt], uints[SizeAt + 1], uints[SizeAt + 2], uints[SizeAt + 3]) = (size.Width, size.Height, _frame++, Anew(to, given, sky) ? 1u : 0u);
        (uints[ShapeAt], uints[ShapeAt + 1], uints[ShapeAt + 2], uints[ShapeAt + 3]) =
            ((uint)Shape.ViewCells, (uint)Shape.EndCells, (uint)Shape.TableSlots - 1, (uint)Shape.Rays);
        (uints[AsksAt], uints[AsksAt + 1], uints[AsksAt + 2], uints[AsksAt + 3]) = ((uint)Shape.Asks, (uint)Settings.JumpAsks, (uint)Settings.JumpFrames, turn is { Moves: true } ? 1u : 0u);
        var copies = VoxelMovers.Shape;
        (uints[CopiesAt], uints[CopiesAt + 1], uints[CopiesAt + 2], uints[CopiesAt + 3]) =
            ((uint)copies.Copies, (uint)copies.Things, (uint)copies.Entries, (uint)Settings.MovingRays);
        (to[WidthsAt], to[WidthsAt + 1]) = (Settings.CellPixels, Settings.EndPixels);
        Shape.Steps(_steps, (int)size.Width, (int)size.Height, turn);
    }

    // Whether the sun, a lamp, the sky or the store changed since the light was last told, a
    // light by a part of its size.
    private bool Anew(ReadOnlySpan<float> numbers, ReadOnlySpan<float> given, object? sky)
    {
        numbers.Slice(SunAt, 8).CopyTo(_now);
        given.Slice(GivenSky, 4).CopyTo(_now.AsSpan(8));
        numbers.Slice(LampsAt, 8 * _lamps.Length).CopyTo(_now.AsSpan(12));
        var anew = _changed || !ReferenceEquals(sky, _toldSky);
        for (int i = 0; i < _now.Length && !anew; i++) anew = MathF.Abs(_now[i] - _told[i]) > Told * MathF.Max(MathF.Abs(_now[i]), MathF.Abs(_told[i]));
        if (anew) _now.CopyTo(_told, 0);
        (_toldSky, _changed) = (sky, false);
        return anew;
    }

    private static void Put(Span<float> to, int at, Vector3 value, float w) => (to[at], to[at + 1], to[at + 2], to[at + 3]) = (value.X, value.Y, value.Z, w);
}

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

    // How many asks the lists held before and after each of a frame's views, kept to be read once
    // the frame is done, and how many views each of the frames in flight counted.
    private readonly IBuffer[] _down;
    private readonly (long Frame, int Views)[] _counted;

    private GpuVoxelLight(IBuffer[] held, IBuffer numbers, IBuffer copies, IBuffer[] down)
    {
        (Held, Numbers, Copies, _down) = (held, numbers, copies, down);
        _counted = new (long, int)[down.Length];
    }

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
    /// The light's lists, whose first uint is the asks of the frame so far, two for each cell a
    /// point did not find.
    /// </summary>
    public IBuffer Lists => Held[^1];

    /// <summary>
    /// The most views of a frame whose asks are counted, the faces of a probe.
    /// </summary>
    public const int MostCounted = 6;

    /// <summary>
    /// The buffer the asks before and after a view are copied to in <paramref name="frame"/> and
    /// where in it, or none where the frame counts as many views as it can already.
    /// </summary>
    public (IBuffer To, ulong At)? CountIn(long frame)
    {
        ref var counted = ref _counted[frame % _counted.Length];
        if (counted.Frame != frame) counted = (frame, 0);
        return counted.Views == MostCounted ? null : (_down[frame % _down.Length], (ulong)(8 * counted.Views++));
    }

    /// <summary>
    /// How many views the frame counted whose buffers <paramref name="frame"/> takes, and the
    /// cells they asked for together, asked before <paramref name="frame"/> counts a view of its
    /// own.
    /// </summary>
    public (int Views, long Cells) CountedBy(GraphicsDevice device, long frame)
    {
        var slot = frame % _counted.Length;
        var (by, views) = _counted[slot];
        if (views == 0 || by != frame - _counted.Length) return default;
        var sum = 0L;
        var asks = MemoryMarshal.Cast<byte, uint>(device.Read(_down[slot]));
        for (int i = 0; i < views; i++) sum += (asks[2 * i + 1] - asks[2 * i]) / 2;
        device.Unmap(_down[slot]);
        return (views, sum);
    }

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
            var made = device.CreateBuffer(new BufferDesc((ulong)shape.Bytes[name], BufferUsage.Storage | BufferUsage.TransferDst | BufferUsage.TransferSrc));
            device.Name(made, $"Voxel light's {name}");
            return made;
        }).ToArray();
        var numbers = device.CreateBuffer(new BufferDesc(4 * VoxelLightFrames.Floats, BufferUsage.Uniform | BufferUsage.TransferDst));
        device.Name(numbers, "Voxel light's numbers");
        var copies = device.CreateBuffer(new BufferDesc(4 * (ulong)VoxelMovers.Shape.Uints, BufferUsage.Storage | BufferUsage.TransferDst));
        device.Name(copies, "Voxel light's copies");
        var down = new IBuffer[GpuTextures.RetireFrames];
        for (int i = 0; i < down.Length; i++)
        {
            down[i] = device.CreateBuffer(new BufferDesc(8 * MostCounted, BufferUsage.TransferDst, CpuAccessMode.Read));
            device.Name(down[i], "Voxel light's asks read");
        }
        return new GpuVoxelLight(held, numbers, copies, down);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Numbers.Dispose();
        Copies.Dispose();
        foreach (var buffer in Held) buffer.Dispose();
        foreach (var buffer in _down) buffer.Dispose();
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
    public const int Floats = LampsAt + VoxelLightShape.LampBytes / 4;

    /// <summary>
    /// The shape of the light, the module's defaults but for the cells of the points seen where
    /// their number is given.
    /// </summary>
    public VoxelLightShape Shape { get; } = viewCells is { } cells ? new() { ViewCells = cells } : new();

    // The module's own settings, whose rays for what moves the frame's numbers carry.
    private static readonly VoxelLightSettings Settings = new();

    // Where the numbers lie, in floats.
    private const int StoreAt = 28, EyeAt = 32, CornerAt = 36, RightAt = 40, DownAt = 44, AheadAt = 48, SizeAt = 52, ShapeAt = 56, AsksAt = 60, WidthsAt = 64,
        TurnAt = 68, BoxesAt = 72, AboutAt = 136, SunAt = 144, CopiesAt = 152, DrawnAt = 156, LampsAt = 164;

    /// <summary>
    /// Where the numbers of the view whose points are read lie in the frame's, in floats, and how
    /// many they are, which a view drawn beside the window has of its own (<see
    /// cref="WriteView"/>).
    /// </summary>
    public const int ViewAt = EyeAt, ViewFloats = SizeAt + 2 - EyeAt;

    // Where the frame's lights lie among the floats of theirs (gi.slang), the sun's way and its
    // color, the sky's color with whether an environment map colors it, their count and the first
    // lamp with the floats of each.
    private const int GivenSun = 0, GivenSunColor = 4, GivenSky = 8, GivenCount = 12, GivenLamps = 16, LampFloats = 16, MostGiven = 16;

    // The height of a window whose pixels the light's cells are measured by, the one the module
    // gives their width for (VoxelLightSettings.CellPixels), so a larger window takes no more.
    private const float PixelsHigh = 720;

    // The part of its size a light changes by before every surface is asked for its light again.
    private const float Told = 0.01f;

    private readonly VoxelLightChanges _changes = new(store);
    private readonly List<VoxelLightStep> _steps = [];
    private readonly VoxelLamps _lamps = new();
    private readonly float[] _now = new float[ToldFloats], _told = new float[ToldFloats];
    private object? _toldSky;
    private bool _changed = true;
    private uint _frame;

    // The sun's way and light, the sky's color and each lamp's place and light.
    private const int ToldFloats = 12 + 8 * VoxelLightShape.Lamps;

    /// <summary>The dispatches of the frame last written.</summary>
    public IReadOnlyList<VoxelLightStep> Steps => _steps;

    /// <summary>The lamps it holds light of, by the place each is kept at.</summary>
    public IReadOnlyList<VoxelLamp?> Lamps => _lamps.Held;

    /// <summary>Names a box in which the store changed for the next frame.</summary>
    public void Change(SceneFieldPlan.Box box)
    {
        _changes.Add(box.Min, box.Max);
        _changed = true;
    }

    /// <summary>
    /// Takes the frame's lamps, the point lights, whose light the model pass gives the pixels
    /// itself, and the small emitters, those that send the most about the eye first.
    /// </summary>
    /// <param name="given">The frame's lights in the world's own numbers.</param>
    /// <param name="glows">The small emitters in the order of what they send about the eye.</param>
    private void TakeLamps(ReadOnlySpan<float> given, IReadOnlyList<GlowLights.Light> glows)
    {
        _lamps.Clear();
        for (int i = 0; i < Math.Min((int)given[GivenCount], MostGiven); i++)
        {
            var lamp = given.Slice(GivenLamps + LampFloats * i, LampFloats);
            // A spot light sends its light in a cone, which the light kept of a lamp knows
            // nothing of. A lamp's light is held over pi there, and the engine's is not.
            if ((LightKind)(int)lamp[3] == LightKind.Point)
                _lamps.Add(new Vector3(lamp[0], lamp[1], lamp[2]), new Vector3(lamp[8], lamp[9], lamp[10]) * MathF.PI, 0, drawn: true);
        }
        // Seen from all around an emitter shows its mean face, and the cells its box reaches into
        // hold its own faces.
        foreach (var glow in glows)
            _lamps.Add(glow.Key, glow.Glow * glow.MeanFace, glow.Radius + store.Finest, drawn: false);
        _lamps.Keep();
    }

    /// <summary>
    /// Writes a frame's numbers for the pixels of a depth and lays out its dispatches.
    /// </summary>
    /// <param name="to">The numbers, <see cref="Floats"/> of them.</param>
    /// <param name="corners">The corner of each level's box in the world.</param>
    /// <param name="given">The frame's lights in the world's own numbers.</param>
    /// <param name="glows">The small emitters in the order of what they send about the eye.</param>
    /// <param name="fromEye">Clip space back to the way from the eye.</param>
    /// <param name="eye">The eye in the world.</param>
    /// <param name="size">The depth's texels.</param>
    /// <param name="sky">The environment map the light from all around is read from.</param>
    /// <param name="occluded">Whether the screen's occlusion darkens the bounced light.</param>
    /// <param name="movers">What moves in the store, where anything did.</param>
    public void Write(Span<float> to, IReadOnlyList<Vector3> corners, ReadOnlySpan<float> given, IReadOnlyList<GlowLights.Light> glows, Matrix4x4 fromEye,
        Vector3 eye, Extent2D size, object? sky, bool occluded, VoxelMovers? movers = null)
    {
        to.Clear();
        TakeLamps(given, glows);
        var uints = MemoryMarshal.Cast<float, uint>(to);
        for (int l = 0; l < corners.Count; l++) Put(to, 4 * l, corners[l], store.CellOf(l));

        WriteEye(to.Slice(ViewAt, ViewFloats), fromEye, eye, size, occluded, PixelsHigh);

        var sunned = given[GivenSun + 3] > 0.5f;
        var way = new Vector3(given[GivenSun], given[GivenSun + 1], given[GivenSun + 2]);
        Put(to, SunAt, way, sunned ? 1 : 0);
        Put(to, SunAt + 4, new Vector3(given[GivenSunColor], given[GivenSunColor + 1], given[GivenSunColor + 2]), 0);

        movers?.Copies.Tell(_changes);
        var turn = _changes.Next(corners, sunned ? way : null, _lamps.Held);
        _changes.WriteLamps(MemoryMarshal.AsBytes(to[LampsAt..]));
        _lamps.Drawn.CopyTo(uints[DrawnAt..]);
        if (turn is { } moves)
        {
            var lights = (moves.Sun ? 1u : 0) | (moves.SunBack ? 2u : 0) | (moves.Lamps ? 4u : 0);
            (uints[TurnAt], uints[TurnAt + 1], uints[TurnAt + 2]) = ((uint)moves.Part, (uint)moves.Boxes.Count, lights);
            for (int b = 0; b < moves.Boxes.Count; b++) PutBox(to, BoxesAt + 8 * b, moves.Boxes[b]);
            PutBox(to, AboutAt, moves.About);
        }
        uints[TurnAt + 3] = (uint)_changes.LampCount;
        (uints[StoreAt], uints[StoreAt + 1], uints[StoreAt + 2], uints[StoreAt + 3]) =
            ((uint)store.Levels, (uint)store.Side, (uint)store.LevelRegions, turn is { Opens: true } ? 1u : 0u);
        (uints[SizeAt + 2], uints[SizeAt + 3]) = (_frame++, Anew(to, given, sky) ? 1u : 0u);
        (uints[ShapeAt], uints[ShapeAt + 1], uints[ShapeAt + 2], uints[ShapeAt + 3]) =
            ((uint)Shape.ViewCells, (uint)Shape.EndCells, (uint)Shape.TableSlots - 1, (uint)Shape.Rays);
        (uints[AsksAt], uints[AsksAt + 1], uints[AsksAt + 2], uints[AsksAt + 3]) = ((uint)Shape.Asks, (uint)Settings.JumpAsks, (uint)Settings.JumpFrames, turn is { Moves: true } ? 1u : 0u);
        var copies = VoxelMovers.Shape;
        (uints[CopiesAt], uints[CopiesAt + 1], uints[CopiesAt + 2], uints[CopiesAt + 3]) =
            ((uint)copies.Copies, (uint)copies.Things, (uint)copies.Entries, (uint)Settings.MovingRays);
        (to[WidthsAt], to[WidthsAt + 1]) = (Settings.CellPixels, Settings.EndPixels);
        Shape.Steps(_steps, (int)size.Width, (int)size.Height, turn, movers is { Copies.Swaps: true });
    }

    /// <summary>
    /// Writes the numbers of a view, its eye, the ways through its depth's texels and their
    /// count.
    /// </summary>
    /// <param name="to">The numbers, <see cref="ViewFloats"/> of them.</param>
    /// <param name="fromEye">Clip space back to the way from the eye.</param>
    /// <param name="eye">The eye in the world.</param>
    /// <param name="size">The depth's texels.</param>
    /// <param name="occluded">Whether the screen's occlusion darkens the bounced light.</param>
    /// <param name="high">
    /// The height of the picture whose pixels the width of the cells is measured by.
    /// </param>
    private static void WriteEye(Span<float> to, Matrix4x4 fromEye, Vector3 eye, Extent2D size, bool occluded, float high)
    {
        // The way from the eye through a place of the picture, of any length. It is left
        // undivided, since half of a depth whose near plane leans may lie behind the eye, where
        // the fourth number is negative and the other three point ahead all the same.
        Vector3 Way(float x, float y)
        {
            var way = Vector4.Transform(new Vector4(x, y, 0.5f, 1), fromEye);
            return new Vector3(way.X, way.Y, way.Z);
        }
        var ahead = Vector3.Normalize(Way(0, 0));
        // The way through a place of the picture to the plane a length of 1 ahead.
        Vector3 Flat(float x, float y) => Way(x, y) is var way ? way / Vector3.Dot(way, ahead) : default;
        var corner = Flat(-1, -1);
        Put(to, EyeAt - ViewAt, eye, (Flat(0, 1) - Flat(0, -1)).Length() / high);
        Put(to, CornerAt - ViewAt, corner, Settings.Band);
        Put(to, RightAt - ViewAt, (Flat(1, -1) - corner) / size.Width, Settings.Kept);
        Put(to, DownAt - ViewAt, (Flat(-1, 1) - corner) / size.Height, Settings.Noises);
        Put(to, AheadAt - ViewAt, ahead, occluded ? 1 : 0);
        var uints = MemoryMarshal.Cast<float, uint>(to);
        (uints[SizeAt - ViewAt], uints[SizeAt + 1 - ViewAt]) = (size.Width, size.Height);
    }

    /// <summary>
    /// Writes the numbers of a view drawn beside the window, whose cells are as wide as the
    /// window's would be there, or as a texel of its depth where that is wider.
    /// </summary>
    /// <param name="to">The numbers, <see cref="ViewFloats"/> of them.</param>
    /// <param name="fromEye">Clip space back to the way from the eye.</param>
    /// <param name="eye">The eye in the world.</param>
    /// <param name="size">The depth's texels.</param>
    /// <param name="occluded">Whether the screen's occlusion darkens the bounced light.</param>
    public static void WriteView(Span<float> to, Matrix4x4 fromEye, Vector3 eye, Extent2D size, bool occluded) =>
        WriteEye(to, fromEye, eye, size, occluded, MathF.Min(PixelsHigh, Settings.CellPixels * size.Height));

    // Whether the sun, a lamp, the sky or the store changed since the light was last told, a
    // light by a part of its size.
    private bool Anew(ReadOnlySpan<float> numbers, ReadOnlySpan<float> given, object? sky)
    {
        numbers.Slice(SunAt, 8).CopyTo(_now);
        given.Slice(GivenSky, 4).CopyTo(_now.AsSpan(8));
        for (int l = 0; l < VoxelLightShape.Lamps; l++)
        {
            var lamp = _lamps.Held[l] ?? new VoxelLamp(default, default);
            Put(_now, 12 + 8 * l, lamp.Place, 0);
            Put(_now, 16 + 8 * l, lamp.Light, 0);
        }
        var anew = _changed || !ReferenceEquals(sky, _toldSky);
        for (int i = 0; i < _now.Length && !anew; i++) anew = MathF.Abs(_now[i] - _told[i]) > Told * MathF.Max(MathF.Abs(_now[i]), MathF.Abs(_told[i]));
        if (anew) _now.CopyTo(_told, 0);
        (_toldSky, _changed) = (sky, false);
        return anew;
    }

    // A box as the shader reads it, its margin beside its low corner and the copy it is about
    // beside its high one.
    private static void PutBox(Span<float> to, int at, in VoxelLightBox box)
    {
        Put(to, at, box.Low, box.Margin);
        Put(to, at + 4, box.High, BitConverter.UInt32BitsToSingle(box.Copy));
    }

    private static void Put(Span<float> to, int at, Vector3 value, float w) => (to[at], to[at + 1], to[at + 2], to[at + 3]) = (value.X, value.Y, value.Z, w);
}

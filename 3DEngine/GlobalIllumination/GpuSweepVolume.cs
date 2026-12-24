using RadianceCascades;

namespace Engine;

/// <summary>
/// The buffers the light swept through the field's cells is held in (<c>gi_sweep.slang</c>), of
/// the sizes the module gives for its shape (<see cref="SweepShape"/>), with the light the lamps
/// bring straight to each cell beside them.
/// </summary>
internal sealed class GpuSweepVolume : IDisposable
{
    private GpuSweepVolume(SweepShape shape, IBuffer[] held, IBuffer frame) => (Shape, Held, Frame) = (shape, held, frame);

    private const int LampSumsAt = 5;

    /// <summary>
    /// The buffers that hold what the turns worked out, all nought before the first.
    /// </summary>
    public IReadOnlyList<IBuffer> Held { get; }

    /// <summary>The steps from each cell that a surface stops.</summary>
    public IBuffer Stops => Held[0];

    /// <summary>The light each cell's surfaces send, one of each set of the ways.</summary>
    public IBuffer Sent => Held[1];

    /// <summary>The light blocks of cells pass on.</summary>
    public IBuffer Passed => Held[2];

    /// <summary>The light each cell took, by the sets of the ways.</summary>
    public IBuffer Taken => Held[3];

    /// <summary>The light each cell took toward each of the six axes, the lamps' with it.</summary>
    public IBuffer Total => Held[4];

    /// <summary>
    /// The light the lamps bring straight to each cell toward each of the six axes, and after those
    /// of every cell the light they bring to the surface beside it.
    /// </summary>
    public IBuffer LampSums => Held[LampSumsAt];

    /// <summary>The turn in which each cascade's light last moved.</summary>
    public IBuffer Moved => Held[6];

    /// <summary>The frame's numbers (<see cref="SweepTurns.Write"/>).</summary>
    public IBuffer Frame { get; }

    /// <summary>The shape the buffers were made for.</summary>
    public SweepShape Shape { get; }

    /// <summary>Makes the buffers for a shape, what they hold not yet written.</summary>
    public static GpuSweepVolume Create(GraphicsDevice device, SweepShape shape)
    {
        (int Uints, string Name)[] held = [(shape.Cells, "Swept light's stops"), (shape.Sent, "Swept light's sent light"), (shape.Passed, "Swept light's passed light"),
            (shape.Taken, "Swept light's taken light"), (shape.Total, "Swept light's sums"), (shape.Total + shape.Cells, "Swept light's lamps' sums"),
            (shape.Cascades, "Swept light's turns")];
        var buffers = held.Select((buffer, i) =>
        {
            // The lamps' sums are read back where a test compares two ways of working them.
            var read = i == LampSumsAt ? BufferUsage.TransferSrc : 0;
            var made = device.CreateBuffer(new BufferDesc(4UL * (ulong)buffer.Uints, BufferUsage.Storage | BufferUsage.TransferDst | read));
            device.Name(made, buffer.Name);
            return made;
        }).ToArray();
        var frame = device.CreateBuffer(new BufferDesc(SweepTurns.FrameBytes, BufferUsage.Uniform | BufferUsage.TransferDst));
        device.Name(frame, "Swept light's frame");
        return new GpuSweepVolume(shape, buffers, frame);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Frame.Dispose();
        foreach (var buffer in Held) buffer.Dispose();
    }
}

using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine;

// The light swept through the field's cells as the frames take it, one cascade a frame
// (SweepTurns), in place of the split cascades' store.
internal sealed partial class GlobalIlluminationRenderer
{
    // The numbers of the sun, the sky and the point and spot lights, those the glow lights lie
    // past.
    private const int LitFloats = GlowLights.Offset / 4;

    // Which of them counts the frames, which is no light's.
    private const int LitFrame = 13;

    private GpuSweepVolume? _sweep;
    private SweepTurns _turns = new();
    private readonly SweepLamps _sweepLamps = new();
    // The lamps' numbers of the frame in the world's own, and the sun, the sky and the point and
    // spot lights with those each cascade was last lit by.
    private readonly float[] _lampsNow = new float[GlowLights.Most * SweepLamps.Lamp];
    private int _lampsCount;
    private readonly float[] _litNow = new float[LitFloats];
    private readonly float[][] _litBy = [new float[LitFloats], new float[LitFloats], new float[LitFloats], new float[LitFloats]];
    private IImageView? _litSky;
    // Where the field had each cascade as the lamps' boxes were last named.
    private readonly Vector3?[] _fieldLay = new Vector3?[SweepTurns.Round];

    /// <summary>
    /// The swept light's buffers, or null where the light is not swept or not yet.
    /// </summary>
    internal GpuSweepVolume? Sweep => _sweep;

    /// <summary>The swept light's turns.</summary>
    internal SweepTurns Turns => _turns;

    // Whether the light is swept through the field's cells in place of the split cascades, where
    // the program asks for it and the device made its kernels.
    private static bool Sweeps(RenderWorld renderWorld, GraphicsDevice device) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is { SweptLight: true } && Illumination.BouncesIn(renderWorld)
        && GlobalIlluminationStages.Of(device).SweepsLight;

    /// <inheritdoc />
    public int? SweptSnap(RenderWorld renderWorld, IGraphicsDevice device) =>
        device is GraphicsDevice made && Sweeps(renderWorld, made) ? SweepTurns.SnapCells : null;

    // Notes the lights before they are placed against the frame's origin, and the boxes the frame
    // built the field again in.
    private void NoteSwept(ReadOnlySpan<byte> lights, SceneFieldPlan? plan)
    {
        var floats = MemoryMarshal.Cast<byte, float>(lights);
        floats[..LitFloats].CopyTo(_litNow);
        _litNow[LitFrame] = 0;
        _lampsCount = _glowCount;
        floats.Slice((GlowLights.Offset + GlowLights.Head) / 4, _lampsCount * SweepLamps.Lamp).CopyTo(_lampsNow);
        if (plan is null || _sweep is null) return;
        for (int c = 0; c < _turns.Shape.Cascades; c++)
        {
            if (plan.BuiltOrigin(c) is not { } now) continue;
            // Where a cascade moved, the part it took in and the part it let go.
            if (_fieldLay[c] is { } was && was != now)
            {
                NotePast(now, was, plan.CellOf(c));
                NotePast(was, now, plan.CellOf(c));
            }
            _fieldLay[c] = now;
            // The bricks stamped in it, as one box around them all.
            var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var brick in plan.Bricks)
                if (brick.Cascade == c)
                    (low, high) = (Vector3.Min(low, new(brick.X, brick.Y, brick.Z)), Vector3.Max(high, new(brick.X + 1, brick.Y + 1, brick.Z + 1)));
            var wide = SceneFieldPlan.BrickCells * plan.CellOf(c);
            if (low.X <= high.X) NoteBuilt(now + low * wide, now + high * wide, plan.CellOf(c));
        }
        const int top = SceneFieldPlan.Resolution - 1;
        foreach (var build in plan.Builds)
            if (build.Last)
            {
                var cells = build.Cells ?? new SceneFieldPlan.CellBox(0, 0, 0, top, top, top);
                NoteBuilt(build.Origin + new Vector3(cells.X0, cells.Y0, cells.Z0) * build.Cell,
                    build.Origin + new Vector3(cells.X1 + 1, cells.Y1 + 1, cells.Z1 + 1) * build.Cell, build.Cell);
            }
    }

    // Names the part of a cascade's window past the sides it has at another corner, a box an axis.
    private void NotePast(Vector3 window, Vector3 other, float cell)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            var by = window[axis] - other[axis];
            if (by == 0) continue;
            var (low, high) = (window, window + new Vector3(SceneFieldPlan.Resolution * cell));
            if (by > 0) low[axis] = MathF.Max(low[axis], high[axis] - by);
            else high[axis] = MathF.Min(high[axis], low[axis] - by);
            NoteBuilt(low, high, cell);
        }
    }

    private void NoteBuilt(Vector3 low, Vector3 high, float cell) =>
        _sweepLamps.Built(low - new Vector3(SweepLamps.Beside * cell), high + new Vector3(SweepLamps.Beside * cell));

    /// <summary>
    /// Lets go of the lamps the swept light's cascades were lit by, so each works their light at
    /// every cell in its next turn.
    /// </summary>
    internal void ForgetLamps()
    {
        _sweepLamps.Forget();
        Array.Clear(_fieldLay);
    }

    // Records the frame's turn of the swept light, once the field was whole.
    private void RunSweep(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, GpuSceneField field, IImageView environment,
        ISampler environmentSampler)
    {
        if (renderWorld.TryGet<SceneFieldRenderer>()?.Plan is not { } plan) return;
        var cascades = Math.Min(plan.Counted, SweepTurns.Round);
        if (_turns.Shape.Cascades != cascades)
        {
            RetireSweep(plan);
            _turns = new SweepTurns(cascades);
        }
        var moved = renderWorld.TryGet<WorldMoved>()?.Total ?? default;
        if (!_turns.Ready(plan, moved)) return;
        _sweep ??= GpuSweepVolume.Create(device, _turns.Shape);
        _turns.Take(plan, moved);
        if (_turns.Begins) ForgetLamps();
        Span<Vector4> places = stackalloc Vector4[SweepLamps.Most];
        var count = 0;
        if (_turns.Works)
        {
            count = _sweepLamps.Turn(_turns.Cascade, _lampsNow.AsSpan(0, _lampsCount * SweepLamps.Lamp), places);
            if (count != 0 || LitAnew(_litBy[_turns.Cascade]) || !ReferenceEquals(environment, _litSky)) _turns.Change();
            _litSky = environment;
            if (_turns.Lights) _litNow.CopyTo(_litBy[_turns.Cascade], 0);
        }
        Span<byte> frame = stackalloc byte[SweepTurns.FrameBytes];
        frame.Clear();
        _turns.Write(frame, renderWorld.TryGet<RenderOrigin>(), moved, places[..Math.Max(count, 0)]);
        _retired.Add((_frame, GlobalIlluminationStages.Of(device).RecordSweep(renderContext.CommandBuffer, _sweep,
            new GlobalIlluminationStages.SweepScene(_lights!, field, environment, environmentSampler), _turns, frame, count)));
        _turns.End();
    }

    // Whether a light, the sun or the sky lies a hundredth past what a cascade was last lit by, a
    // color by its share and a place or a way by its own numbers.
    private bool LitAnew(float[] lit)
    {
        for (int i = 0; i < LitFloats; i++)
        {
            // The sun's and the sky's colors among the first four vectors, and each light's third.
            var color = i < 16 ? i is >= 4 and < 7 or >= 8 and < 11 : (i & 15) is >= 8 and < 11;
            var size = color ? MathF.Max(MathF.Abs(lit[i]), MathF.Abs(_litNow[i])) : 1;
            if (MathF.Abs(lit[i] - _litNow[i]) > 0.01f * size) return true;
        }
        return false;
    }

    // Lets the swept light go once no frame in flight reads it, and the field's cascades move as
    // the eye does.
    private void RetireSweep(SceneFieldPlan? plan)
    {
        if (_sweep is null) return;
        _turns.Forget(plan);
        ForgetLamps();
        _retired.Add((_frame, _sweep));
        (_sweep, _litSky) = (null, null);
    }
}

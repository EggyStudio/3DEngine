namespace Engine;

/// <summary>
/// The lights global illumination's passes light what their rays meet by, as <c>gi.slang</c>'s
/// <c>GiLights</c>, with each glow light place's faces as last decided, written each frame ahead of
/// every pass that reads them and kept apart from the probes that read them.
/// </summary>
internal sealed class GpuGiLights : IDisposable
{
    internal GpuGiLights(IBuffer lights, IBuffer glowFaces)
    {
        Lights = lights;
        GlowFaces = glowFaces;
    }

    /// <summary>The lights, as <c>gi.slang</c>'s <c>GiLights</c>.</summary>
    public IBuffer Lights { get; }

    /// <summary>
    /// Each glow light place's faces as last decided, as <c>glow_faces.slang</c> keeps them.
    /// </summary>
    public IBuffer GlowFaces { get; }

    /// <summary>
    /// The bytes of <see cref="Lights"/>: the sun, the sky and the counts, sixteen lights, four
    /// cascades' corners of the frame before, the glow lights (<see cref="GlowLights"/>), and the
    /// sun's shadow map's cascades the frame before (<see cref="SunMapOffset"/>).
    /// </summary>
    public const int LightsBytes = SunMapOffset + SunMapBytes;

    /// <summary>
    /// Where in <see cref="Lights"/> the sun's shadow map's cascades lie, four view-projections,
    /// each cascade's texel in world units, and how many cascades with the map's texel in uv.
    /// </summary>
    public const int SunMapOffset = GlowLights.Offset + GlowLights.Size;

    /// <summary>The bytes of the sun's shadow map's cascades in <see cref="Lights"/>.</summary>
    public const int SunMapBytes = 4 * 64 + 2 * 16;

    /// <inheritdoc />
    public void Dispose()
    {
        Lights.Dispose();
        GlowFaces.Dispose();
    }
}

namespace Engine;

/// <summary>
/// The lights global illumination's passes light what their rays meet by, as <c>gi.slang</c>'s
/// <c>GiLights</c>, with each glow light place's faces as last decided, written each frame ahead of
/// every pass that reads them and kept apart from the split cascades' store that reads them.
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
    /// The bytes of <see cref="Lights"/>: the sun, the sky and the counts, sixteen lights and the
    /// glow lights (<see cref="GlowLights"/>).
    /// </summary>
    public const int LightsBytes = GlowLights.Offset + GlowLights.Size;

    /// <inheritdoc />
    public void Dispose()
    {
        Lights.Dispose();
        GlowFaces.Dispose();
    }
}

namespace Engine;

/// <summary>
/// What the model pass reads the window's indirect light from this frame, the lights the split
/// cascades' rays lit what they met by, the field the glow lights are marched through, the
/// window's depth, which a pixel's gather is read about its edge by, how many glow lights of the
/// frame's lights each pixel marches to, none where the split's rays carry the emitters' light,
/// without which the model pass draws with its build that leaves the marches out, and the light the
/// split cascades gathered at the window's surfaces, or the light swept through the field's cells
/// that was read there.
/// </summary>
internal sealed record IlluminationBinding(GpuGiLights Lights, GpuSceneField Field, WindowDepth? Depth = null, int GlowLights = 0,
    GpuSurfaceGather? Surface = null);

/// <summary>
/// What the model pass reads each render target's indirect light from this frame, by the target's
/// texture id, the light the split cascades gathered at the points of the target's own depth, where
/// it draws meshes through a camera of its own.
/// </summary>
internal sealed class TargetIllumination
{
    /// <summary>
    /// Each target's binding, set as the target's gather is taken ahead of its pass.
    /// </summary>
    public Dictionary<int, IlluminationBinding> ByTarget { get; } = [];
}

using System.Numerics;

namespace Engine;

/// <summary>
/// What global illumination works out from its settings and the field alone, which the passes that
/// read its binding, the model pass, the lighting buffer, the occlusion, the bloom and the fog, take
/// with no part of the illumination's renderer: whether it runs this frame, the eye its split
/// cascades' store holds its probes about and the sun.
/// </summary>
internal static class Illumination
{
    /// <summary>
    /// Whether global illumination runs this frame, a quality asked for and the scene's distance
    /// field on for the split cascades' rays to march.
    /// </summary>
    internal static bool BouncesIn(RenderWorld renderWorld) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is { Quality: not GlobalIllumination.Off }
        && renderWorld.TryGet<SceneFieldSettings>() is { On: true };

    /// <summary>
    /// The eye the split cascades' store holds its probes about this frame, the window's, or where
    /// the window has no camera of its own the first render target's, as the frame's origin
    /// follows it, or none where no view draws through a camera.
    /// </summary>
    internal static Vector3? SplitEyeIn(RenderWorld renderWorld) =>
        renderWorld.TryGet<WindowView>() is { } window ? window.Eye
        : renderWorld.TryGet<ModelDrawList>() is { } draws && draws.Targets() is [var first, ..] && draws.ViewProjectionOf(first) is { } camera
            ? LightingUboPrepare.EyeOf(camera, draws) : null;

    /// <summary>
    /// The index among the render world's lights of the sun the split cascades' rays light what
    /// they meet by, the directional light the frame's shadow is drawn for or the first directional
    /// light, or -1 where there is none.
    /// </summary>
    internal static int SunOf(RenderWorld renderWorld)
    {
        var all = renderWorld.TryGet<RenderLights>()?.All ?? [];
        var shadowed = renderWorld.TryGet<FrameShadow>()?.Light ?? -1;
        return shadowed >= 0 && shadowed < all.Count && all[shadowed].Kind == LightKind.Directional
            ? shadowed : all.FindIndex(light => light.Kind == LightKind.Directional);
    }
}

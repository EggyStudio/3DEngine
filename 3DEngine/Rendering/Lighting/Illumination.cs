using System.Numerics;
using RadianceCascades;

namespace Engine;

/// <summary>
/// What global illumination works out from the quality and the field alone, which the passes that
/// read its binding, the model pass, the lighting buffer, the occlusion, the bloom and the fog, take
/// with no part of the illumination's renderer: the probes' spacing, each cascade's texels, the
/// reflection's steps and the cascades the field holds this frame.
/// </summary>
internal static class Illumination
{
    /// <summary>How many cells of their field cascade the probes lie apart.</summary>
    public const int ProbeSpacing = 8;

    /// <summary>The most cascades of probes, the four High traces and the far cascade's.</summary>
    public const int MostCascades = 5;

    /// <summary>
    /// The roughness from which a surface traces no reflection, the probes and the environment
    /// reflecting alone, its traced reflection fading out from half of it.
    /// </summary>
    public const float GlossyRoughness = 0.5f;

    /// <summary>Each cascade's octahedron's texels along each side at a quality, before the field's cascades cut them short.</summary>
    internal static int[] TexelsAt(GlobalIllumination quality) => quality switch
    {
        // Low's third cascade of 8 a side, so a surface past its second, 16 units across where the
        // first cascade's cells are 0.125 wide, takes probes rather than the sky over a ground from
        // beyond them, which would light a closed room's far half as though it stood outdoors.
        GlobalIllumination.Low => [8, 8, 8],
        GlobalIllumination.Medium => [8, 8, 16],
        // High's second cascade of 8 a side, four rays a texel, where 16 a side with four rays a
        // texel traces four times the rays.
        GlobalIllumination.High => [8, 8, 16, 16],
        _ => [],
    };

    /// <summary>The steps a reflection is traced through the window's depth in, and how far, at a quality.</summary>
    internal static (int Steps, float Reach) ReflectionStepsAt(GlobalIllumination quality) => quality switch
    {
        GlobalIllumination.Low => (12, 8),
        GlobalIllumination.Medium => (16, 12),
        _ => (24, 16),
    };

    /// <summary>
    /// Whether the window's pixels take the world's probes' light as the RadianceCascades module
    /// gathers a surface point this frame (<see cref="GlobalIlluminationSettings.SurfaceGather"/>),
    /// or the light of its split cascades (<see cref="GlobalIlluminationSettings.Layout"/>).
    /// </summary>
    internal static bool SurfaceGatherOn(RenderWorld renderWorld) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is { SurfaceGather: true } or { Layout: ProbeLayout.Split };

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
    /// How many cascades of probes global illumination traces for the window this frame, which the
    /// window's lighting buffer tells the model pass, 0 where global illumination is off.
    /// </summary>
    /// <remarks>
    /// The field's far cascade, where it has one, has a cascade of probes of its own after those the
    /// quality traces, which stand in the field's first cascades.
    /// </remarks>
    internal static int CascadesIn(RenderWorld renderWorld) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is { Quality: not GlobalIllumination.Off } settings
        && renderWorld.TryGet<SceneFieldSettings>() is { On: true } field
            ? Math.Min(TexelsAt(settings.Quality).Length, Math.Clamp(field.Cascades, 1, 8)) + (FarIn(renderWorld) ? 1 : 0)
            : 0;

    // Whether the field the probes stand in has a far cascade this frame.
    internal static bool FarIn(RenderWorld renderWorld) => renderWorld.TryGet<SceneFieldRenderer>()?.Plan is { HasFar: true };

    /// <summary>
    /// Each of <paramref name="cascades"/> cascades' octahedron's texels at a quality, the far
    /// cascade's, the last where <paramref name="far"/>, as many as the cascade before it.
    /// </summary>
    internal static int[] TexelsFor(GlobalIllumination quality, int cascades, bool far)
    {
        var texels = TexelsAt(quality);
        return far ? [.. texels[..(cascades - 1)], texels[cascades - 2 < 0 ? 0 : cascades - 2]] : texels[..cascades];
    }

    /// <summary>
    /// The index among the render world's lights of the sun the probes are lit by, the directional
    /// light the frame's shadow is drawn for or the first directional light, or -1 where there is none.
    /// </summary>
    internal static int SunOf(RenderWorld renderWorld)
    {
        var all = renderWorld.TryGet<RenderLights>()?.All ?? [];
        var shadowed = renderWorld.TryGet<FrameShadow>()?.Light ?? -1;
        return shadowed >= 0 && shadowed < all.Count && all[shadowed].Kind == LightKind.Directional
            ? shadowed : all.FindIndex(light => light.Kind == LightKind.Directional);
    }
}

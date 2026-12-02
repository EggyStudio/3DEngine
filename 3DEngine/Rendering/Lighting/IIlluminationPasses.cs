using System.Numerics;

namespace Engine;

/// <summary>
/// What the frame's passes ask of global illumination while it runs, set in the render world by its
/// renderer and found there by this type, so the HDR frame, the render targets and the lighting
/// buffer reach it without its renderer, and none where it does not run.
/// </summary>
internal interface IIlluminationPasses
{
    /// <summary>
    /// Whether the screen's probes stand for the glow lights alone this frame, as at
    /// <see cref="GlobalIllumination.Low"/> where they are put in, while some glow light is lit.
    /// </summary>
    bool GlowOnly(RenderWorld renderWorld);

    /// <summary>
    /// Moves what global illumination keeps by place by a whole step a program moved its world by,
    /// so the light it gathered holds through the move.
    /// </summary>
    void Move(WorldStep step);

    /// <summary>The window's camera the frame <see cref="KeepFrame"/> last kept the scene of, or null where none is kept.</summary>
    Matrix4x4? HistoryViewProjection { get; }

    /// <summary>
    /// The window's view of that frame, its eye and turn with it, which a reflection reads the kept
    /// scene through against this frame's origin (<see cref="WindowView.UnjitteredAgainst"/>).
    /// </summary>
    WindowView? HistoryView { get; }

    /// <summary>Whether the window's meshes are built for the device's ray tracing this frame.</summary>
    bool TracesRays { get; }

    /// <summary>
    /// How far from the window's eye along each axis the split cascades' store holds a point, in
    /// the world's units, or 0 where the views take no split gather, their probes not split or the
    /// device making no stage for them. While the store waits for the field to be whole it is the
    /// same, every view then taking no gather and the light from beyond the probes alone.
    /// </summary>
    float SplitReach(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>Keeps the window's scene the HDR frame drew this frame for the reflections of the frame after.</summary>
    void KeepFrame(RenderContext renderContext, RenderWorld renderWorld, IImageView scene, Extent2D extent);

    /// <summary>
    /// Traces and holds the screen's probes of render target <paramref name="id"/> ahead of its
    /// pass, and gathers its pixels from the split cascades' store where the window's frame of them
    /// ran (<see cref="GatherView"/>).
    /// </summary>
    void DrawTarget(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera);

    /// <summary>
    /// Whether the split cascades' store ran the window's frame of them, so a view drawn after it
    /// can be gathered from it.
    /// </summary>
    bool GathersViews { get; }

    /// <summary>
    /// The split cascades' store as the window's frame of them left it this frame, which the fog
    /// lights its air from, or none where that frame did not run (<see cref="GathersViews"/>).
    /// </summary>
    SplitStoreRead? StoreRead { get; }

    /// <summary>
    /// Keeps view <paramref name="id"/>, <paramref name="size"/> pixels drawn through
    /// <paramref name="camera"/> this frame over <paramref name="depth"/>, the depth drawn ahead
    /// of its pass with the normals beside it, for its points to ask for the split cascades'
    /// probes and trace their rays in the window's frame after, and where
    /// <paramref name="gather"/> asks gathers its pixels from their store, which the model pass
    /// reads from <see cref="TargetIllumination"/> by <paramref name="lights"/>, the key the view
    /// takes its lights by. Nothing is kept where the window's frame of them did not run
    /// (<see cref="GathersViews"/>).
    /// </summary>
    void GatherView(RenderContext renderContext, RenderWorld renderWorld, int id, int lights, WindowDepth depth, Extent2D size, Matrix4x4 camera, bool gather);
}

/// <summary>
/// The split cascades' store as a pass drawn after the window's frame of them reads it, its uints,
/// its probes' own light and their light merged from the cascades above, the most probes of its
/// finest cascade, that cascade's spacing and the count of its cascades, with the window's eye and
/// the frame's origin against the store's, both in the store's places.
/// </summary>
internal readonly record struct SplitStoreRead(IBuffer Uints, IBuffer Light, IBuffer Merged, int Slots, float Spacing, int Cascades, Vector3 Eye,
    Vector3 Origin);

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
    /// Moves what global illumination keeps by place by a whole step a program moved its world by,
    /// so the light it gathered holds through the move.
    /// </summary>
    void Move(WorldStep step);

    /// <summary>
    /// How far from the window's eye along each axis the split cascades' store holds a point, in
    /// the world's units, or 0 where the views take no split gather, the device making no stage for
    /// them. While the store waits for the field to be whole it is the
    /// same, every view then taking no gather and the light from beyond the probes alone.
    /// </summary>
    float SplitReach(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>
    /// How many of its cells a cascade of the scene's field moves by at least where the light is
    /// swept through them, the field then lying about the eye whatever share ahead a program asks
    /// for, or null where the split cascades give the light.
    /// </summary>
    int? SweptSnap(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>
    /// Gathers the pixels of render target <paramref name="id"/> ahead of its pass from the split
    /// cascades' store where the window's frame of them ran (<see cref="GatherView"/>).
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
/// its probes' own light below the cut, which holds the finest probes' own light, and the finest
/// probes' light merged from the cascades above, the most probes of its finest cascade, that
/// cascade's spacing and the count of its cascades, with the window's eye and the frame's origin
/// against the store's, both in the store's places.
/// </summary>
internal readonly record struct SplitStoreRead(IBuffer Uints, IBuffer Light, IBuffer Merged, int Slots, float Spacing, int Cascades, Vector3 Eye,
    Vector3 Origin);

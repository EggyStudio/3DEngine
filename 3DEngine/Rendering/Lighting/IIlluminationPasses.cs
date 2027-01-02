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
    /// How far from the window's eye along each axis the split cascades' store holds a point, or
    /// the voxel store where it lights the window in their place, in the world's units, or 0
    /// where the views take neither's gather, the device making no stage for them or the light
    /// swept through the field's cells in their place. While the store waits for the field to be
    /// whole it is the same, every view then taking no gather and the light from beyond the
    /// probes alone.
    /// </summary>
    float SplitReach(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>
    /// How many of its cells a cascade of the scene's field moves by at least where the light is
    /// swept through them, the field then lying about the eye whatever share ahead a program asks
    /// for, or null where the split cascades give the light.
    /// </summary>
    int? SweptSnap(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>
    /// Whether the frame's views read the light swept through the field's cells, as they do from
    /// the frame after its volume first holds any. Asked ahead of the frame's turn of the sweep,
    /// after which it answers for the frame to come.
    /// </summary>
    bool ReadsSwept(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>
    /// Whether the light gathered at the window's points holds the screen's occlusion already, as
    /// the voxel store's does, which darkens the bounced light by it and not the lamps' own.
    /// </summary>
    bool OccludesGathered(RenderWorld renderWorld, IGraphicsDevice device);

    /// <summary>
    /// Gathers the pixels of render target <paramref name="id"/>, or of the view mirrored in a
    /// program's plane by the key it takes its lights by, ahead of its pass from the split
    /// cascades' store or the swept light where the window's frame of them ran
    /// (<see cref="GatherView"/>).
    /// </summary>
    void DrawTarget(RenderContext renderContext, RenderWorld renderWorld, int id, Extent2D size, Matrix4x4 camera);

    /// <summary>
    /// Whether the split cascades' store ran the window's frame of them, or the swept light its
    /// turn, so a view drawn after it can be gathered from it.
    /// </summary>
    bool GathersViews { get; }

    /// <summary>
    /// Whether the light a view's points do not find is made for them in the frames after, as the
    /// voxel store makes its cells, so a view drawn once is shown ahead until its points find all
    /// they ask for (<see cref="AskedBefore"/>).
    /// </summary>
    bool MakesAsked { get; }

    /// <summary>
    /// How many faces of a probe were shown in the last frame the device is sure to have drawn,
    /// and how many cells of light their points asked for then that were not there. Asked before
    /// the frame shows a face of its own.
    /// </summary>
    (int Views, long Cells) AskedBefore(IGraphicsDevice device);

    /// <summary>
    /// The split cascades' store as the window's frame of them left it this frame, which the fog
    /// lights its air from, or none where that frame did not run (<see cref="GathersViews"/>).
    /// </summary>
    SplitStoreRead? StoreRead { get; }

    /// <summary>
    /// The light swept through the field's cells as the frame's turn left it, which the fog lights
    /// its air from in the store's place, or none where the frame's views do not read it.
    /// </summary>
    SweptLightRead? SweptRead { get; }

    /// <summary>
    /// Keeps view <paramref name="id"/>, <paramref name="size"/> pixels drawn through
    /// <paramref name="camera"/> this frame over <paramref name="depth"/>, the depth drawn ahead
    /// of its pass with the normals beside it, for its points to ask for the split cascades'
    /// probes and trace their rays in the window's frame after, and where
    /// <paramref name="gather"/> asks gathers its pixels from their store, which the model pass
    /// reads from <see cref="TargetIllumination"/> by <paramref name="lights"/>, the key the view
    /// takes its lights by. Nothing is kept where the window's frame of them did not run (<see
    /// cref="GathersViews"/>). The swept light asks a view for nothing ahead, and holds a texel
    /// for each of its depth's, as the voxels' light does, whose cells its points ask for in
    /// every frame it is given.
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

/// <summary>
/// The light swept through the field's cells as a pass drawn after the frame's turn of it reads it,
/// the six sums of each cell, the numbers that begin with where its cells lie
/// (<c>SweptCells</c> of <c>swept.slang</c>), the cells of a cascade along each axis and the count
/// of its cascades.
/// </summary>
internal readonly record struct SweptLightRead(IBuffer Total, IBuffer Cells, int Size, int Cascades)
{
    /// <summary>The bytes of where the cells lie, three vectors to each of four cascades.</summary>
    public const int CellsBytes = 3 * 4 * 16;
}

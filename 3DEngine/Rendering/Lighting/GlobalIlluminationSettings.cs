namespace Engine;

/// <summary>How much global illumination the program set, a world resource the renderer reads each frame.</summary>
internal sealed class GlobalIlluminationSettings
{
    private static readonly ILogger Logger = Log.Category("Engine.GlobalIllumination");
    private GlobalIllumination _quality;

    /// <summary>The quality, <see cref="GlobalIllumination.Off"/> for none.</summary>
    /// <remarks>
    /// A value the enum names none of is refused with an error naming it and the quality stays as it
    /// was, since the renderer has no cascades for it and would fail every frame on it.
    /// </remarks>
    public GlobalIllumination Quality
    {
        get => _quality;
        set
        {
            if (!Enum.IsDefined(value))
            {
                var names = Enum.GetNames<GlobalIllumination>();
                Logger.Error($"Global illumination's quality {(int)value} names none of {string.Join(", ", names[..^1])} and {names[^1]}, so it stays {_quality}.");
                return;
            }
            _quality = value;
        }
    }

    /// <summary>Whether High leaves the device's ray tracing alone, as <c>gi.rays off</c> sets it, so what it costs can be measured.</summary>
    public bool RaysOff { get; set; }

    /// <summary>
    /// Why High left the device's ray tracing off itself, the structures of the window's meshes not
    /// fitting the device's memory, or null where it did not, which <c>gi.rays on</c> clears.
    /// </summary>
    public string? RaysLeftOff { get; set; }

    /// <summary>
    /// How many corners of the meshes the device's rays meet the ray scene makes room for ahead,
    /// 0 unless <c>E3D.ReserveRayCorners</c> set it.
    /// </summary>
    public int ReservedRayCorners { get; set; }

    /// <summary>
    /// Whether the light is swept through the scene field's cells in place of the split cascades,
    /// on a device that makes its kernels, each view and the fog then reading it from the volume it
    /// is held in. No program reaches it.
    /// </summary>
    public bool SweptLight { get; set; }

    /// <summary>
    /// Whether the bounced light of the window, the render targets and the probes' faces is taken
    /// from the world kept as voxels in place of the split cascades, on a device that makes its
    /// kernels, the fog then taking the light from beyond the probes. No program reaches it.
    /// </summary>
    public bool VoxelLight { get; set; }

    /// <summary>
    /// How many cells of light the voxel store keeps for the points the window sees, read as its
    /// buffers are made, or null for the module's number, which a full window fits in. No program
    /// reaches it.
    /// </summary>
    public int? VoxelLightCells { get; set; }

    /// <summary>
    /// Whether the split cascades read each pixel's gather by its causes after gathering it
    /// (<see cref="GpuSurfaceGather.Causes"/>), which <c>gi.split_cause</c> sets for the frames it
    /// reads.
    /// </summary>
    public bool SplitCauseRead { get; set; }

    /// <summary>
    /// Whether the split cascades' store is emptied at the next frame and filled anew, which
    /// <c>gi.split_empty</c> sets and the frame that does it unsets.
    /// </summary>
    public bool SplitEmptied { get; set; }

    /// <summary>
    /// Whether the store is let go too at each frame that draws with kernels saved while the
    /// program runs, so the light shown is theirs alone, as <c>gi.split_empty on</c> sets it.
    /// </summary>
    public bool SplitEmptiesAtSaves { get; set; }

    /// <summary>
    /// Whether the split cascades' probes rest once their light has settled, as
    /// <c>gi.split_rest on</c> sets it, sending no rays until the renderer tells a change of the
    /// scene or of its light or a point comes into view.
    /// </summary>
    /// <remarks>
    /// Off unless set. A way at rest keeps the light it held as it came to rest, and a room lit
    /// through a narrow gap, whose light goes on rising for longer, comes to rest darker than it
    /// reads with its probes awake.
    /// </remarks>
    public bool SplitRest { get; set; }

    /// <summary>
    /// Whether the surfaces the rays meet take none of the indirect light that reached them the
    /// frame before, so light makes one bounce, as <c>gi.again off</c> sets it.
    /// </summary>
    public bool AgainOff { get; set; }

    /// <summary>What the indirect light reaching the surfaces the rays meet is taken times, 1 unless <c>E3D.SetBounceGain</c> set it.</summary>
    public float BounceGain { get; set; } = 1;

    /// <summary>
    /// Whether the small emissive surfaces global illumination carries as lights give none, their
    /// light lost to the rays all the same, as <c>gi.glow off</c> sets it, so what the glow
    /// lights give and cost can be read (<see cref="GlowLights"/>).
    /// </summary>
    public bool GlowOff { get; set; }

    /// <summary>
    /// Whether each pixel takes the glow lights by marching the scene's distance field to their
    /// faces and a ray of the split cascades takes their light at its hit in closed form, the rays
    /// leaving the carried emitters' own light out where they meet them, on unless
    /// <c>gi.march off</c> sets it off. Without it, where the split's rays meet the window's meshes
    /// through the device's rays, at High on a device that traces them, the rays take that light
    /// where they meet the emitters, as they take any surface's, and the probes carry it to the
    /// surfaces around (<see cref="GlowLights"/>). Where the rays march the scene field the glow
    /// lights are marched to either way.
    /// </summary>
    /// <remarks>
    /// A probe takes an emitter no wider than twice the finest probes' spacing along the few of
    /// its rays that meet it, so where the rays carry such an emitter's light the surfaces about
    /// it read apart from their reference and flicker as the rays move frame to frame, and the
    /// glow lights stay marched to until the module samples so small an emitter by more rays at a
    /// hit.
    /// </remarks>
    public bool GlowMarched { get; set; } = true;

    /// <summary>
    /// Whether the window draws every surface white, so the frame shows the light that reaches each
    /// surface alone and not its color, as <c>gi.albedo off</c> sets it, which a reading of how
    /// the light changes as the camera moves takes apart from the textures the camera moves over.
    /// </summary>
    public bool AlbedoOff { get; set; }

    /// <summary>
    /// Whether the window leaves out the surfaces' reflection of the indirect light, the
    /// environment's, a reflection probe's and the ambient lights', as <c>gi.specular off</c> sets
    /// it, so a reading
    /// takes the diffuse light apart from it against a reference traced without the first face's
    /// specular.
    /// </summary>
    public bool SpecularOff { get; set; }

    /// <summary>
    /// Whether the window lights every face by its own normal and leaves the materials' normal maps
    /// out, as <c>gi.normals off</c> sets it, with global illumination on or off, so a reading
    /// takes the faces' light apart from their maps against a reference that takes the faces' own
    /// normals.
    /// </summary>
    public bool NormalMapsOff { get; set; }

    /// <summary>
    /// Whether the profile times global illumination's passes apart, the ray scene, the glow
    /// lights' faces and each stage of the split cascades, as <c>gi.passes on</c> sets it, so where
    /// its time goes can be read, the rest staying <c>gpu.global_illumination</c>.
    /// </summary>
    public bool PassesTimed { get; set; }

    /// <summary>
    /// Whether a split ray's hit takes every glow light by its own form, as <c>gi.points
    /// off</c> sets it, where a light giving the hit under a 32nd of the largest before it is
    /// otherwise taken as one point, so the light of the full forms can be read beside it.
    /// </summary>
    public bool PointsOff { get; set; }

    /// <summary>
    /// The settings that change the light a ray's hit gives back, by which the split cascades'
    /// store is told that the light changed everywhere (<c>ToldLights</c>), whether the rays meet
    /// the window's meshes, <see cref="GlowMarched"/> and <see cref="PointsOff"/>. A probe at rest
    /// sends no ray that would find such a change, so a setting that changes what a hit gives
    /// belongs here. <see cref="AgainOff"/>, <see cref="BounceGain"/> and <see cref="GlowOff"/>
    /// change the lights the hits read and are told with them.
    /// </summary>
    internal readonly record struct AtHits(bool Meshes, bool GlowMarched, bool PointsOff);

    /// <summary>
    /// The settings a hit reads as they stand, <paramref name="meshes"/> saying whether the rays
    /// meet the window's meshes, which <see cref="Quality"/> and <see cref="RaysOff"/> decide with
    /// the device.
    /// </summary>
    internal AtHits HitsRead(bool meshes) => new(meshes, GlowMarched, PointsOff);

    /// <summary>
    /// The one term of the model pass's light drawn, numbered as modelpass.slang's termTaken lists
    /// them, or 0 for all, which light.terms sets in turn to read a pixel's light by its terms.
    /// </summary>
    public int Term { get; set; }

    /// <summary>What <c>BounceViewRenderer</c> draws over the window, as <c>gi.show</c> sets it.</summary>
    public BounceView Shown { get; set; }

    /// <summary>
    /// A reference's linear light, red, green and blue a pixel with rows from the top, its width and
    /// height, and how many times one has been given, which the difference view is drawn against.
    /// </summary>
    public (float[] Light, int Width, int Height, int Version)? Reference { get; set; }
}

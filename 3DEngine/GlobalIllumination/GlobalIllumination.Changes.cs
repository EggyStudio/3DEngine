using System.Numerics;

namespace Engine;

// Whether the window's lights changed since the frame before, and the boxes of the world whose
// surfaces or light changed, which the split cascades' store lets its light there go by.
internal sealed partial class GlobalIlluminationRenderer
{
    // The lights the split's store was last told of.
    private readonly ToldLights _toldLights = new();

    /// <summary>
    /// The seconds the frame took, by which a lamp that flickers is told from one that changed.
    /// </summary>
    internal float FrameSeconds { get; set; }

    // The boxes of the world whose surfaces or light changed since the split cascades last ran,
    // each build of the field's boxes of what came or went grown by its cell and each lamp's and
    // glow light's that changed grown by its reach, and whether the sun, the sky, the gain or what
    // a hit takes of the lights changed, which changes the light on every surface
    // (TakeSplitChanges). The store is kept over frames that draw no view, as under a menu, so a
    // change stays until the split takes it, the nearest joined past as many as the store takes in
    // a frame (ChangedBoxes).
    private readonly List<SceneFieldPlan.Box> _splitChanges = [];
    private bool _splitChangedWhole;

    // Notes which lights differ from those last told (ToldLights), and whether what every surface
    // gives back does, as with another sky or once a hit takes the lights another way. A probe at
    // rest finds none of it by a ray of its own.
    private void NoteLights(byte[] lights, EnvironmentMap? sky, GlobalIlluminationSettings.AtHits hits)
    {
        _splitChangedWhole |= _toldLights.Tell(lights, sky, hits, FrameSeconds, _splitChanges);
        if (_splitChangedWhole) _splitChanges.Clear();
        ChangedBoxes.Keep(_splitChanges, GpuSplitStore.MostChanges);
    }

    // The boxes of the changes since the split last ran, against the frame's origin, the coarsest
    // cascade of the field alone where the light changed everywhere, which the split cascades' ways
    // whose rays may cross one let their light go by (GpuSplitStore.Changes), and none kept after.
    private List<SceneFieldPlan.Box> TakeSplitChanges(RenderWorld renderWorld, RenderOrigin origin)
    {
        var boxes = new List<SceneFieldPlan.Box>();
        if (_splitChangedWhole && renderWorld.TryGet<SceneFieldRenderer>()?.Plan?.Extent is { } extent)
            boxes.Add(extent);
        else
            foreach (var box in _splitChanges)
                boxes.Add(box);
        for (int k = 0; k < boxes.Count; k++)
            boxes[k] = new SceneFieldPlan.Box(origin.Against(boxes[k].Min), origin.Against(boxes[k].Max));
        ForgetSplitChanges();
        return boxes;
    }

    private void ForgetSplitChanges()
    {
        _splitChanges.Clear();
        _splitChangedWhole = false;
    }
}

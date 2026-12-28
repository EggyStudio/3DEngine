using System.Numerics;

namespace Engine;

/// <summary>
/// The light the field's cells hold of each emitter they lend the light of, by which a flicker is
/// lit by its mean and builds no cells at its swings.
/// </summary>
/// <remarks>
/// The field takes a mesh whose emission differs from the frame before's as another mesh, so it
/// builds the cells about it again and lets the light about them go. An emitter too large to be
/// carried as a glow light would so have its cells built at every frame of a flicker, and the light
/// about it taken anew from a few rays, which is seen as grain. Its light is therefore kept by the
/// range it held of late (<see cref="LightOfLate"/>), and the field is handed the middle of that
/// range, anew where the light is told or the middle moves by as much as is told. A light that
/// stands is handed as it is.
/// </remarks>
/// <param name="carried">Whether a mesh is carried as a glow light given the first cascade's
/// cell, which the field lends none of the light of.</param>
internal sealed class HeldLights(Func<SceneFieldPlan.Instance, float, bool> carried)
{
    // Each emitter's light of late by its vertices and its matrix, with the light the field was
    // last handed of it, of this frame and of the frame before. One drawn in no frame is let go and
    // starts over where it is drawn again, as one that moved or came on does.
    private Dictionary<(ModelVertex[] Vertices, Matrix4x4 World), (LightOfLate Late, Vector3 Light)> _held = [], _before = [];

    /// <summary>
    /// Hands each emitter of <paramref name="drawn"/> that the field lends the light of the light
    /// its cells hold in place of the frame's.
    /// </summary>
    /// <param name="drawn">The frame's meshes, each with whether it is skinned.</param>
    /// <param name="seconds">The seconds the frame took.</param>
    /// <param name="firstCell">
    /// The first cascade's cell, by which a mesh is carried as a glow light.
    /// </param>
    public void Hold(List<(SceneFieldPlan.Instance, bool)> drawn, float seconds, float firstCell)
    {
        (_held, _before) = (_before, _held);
        _held.Clear();
        for (int i = 0; i < drawn.Count; i++)
        {
            var (instance, skinned) = drawn[i];
            var light = instance.Emission;
            if (light is { X: <= 0, Y: <= 0, Z: <= 0 } || carried(instance, firstCell)) continue;
            var key = (instance.Vertices, instance.World);
            if (!_held.TryGetValue(key, out var held))
            {
                if (!_before.Remove(key, out held)) held = (LightOfLate.At(light), light);
                else
                {
                    var told = held.Late.Take(light, seconds, moved: false);
                    var middle = held.Late.Middle;
                    if (told || ToldLights.Shaded(held.Light, middle))
                    {
                        held.Late.Tell(light);
                        held.Light = middle;
                    }
                }
                _held[key] = held;
            }
            if (held.Light != light) drawn[i] = (instance with { Emission = held.Light }, skinned);
        }
    }
}

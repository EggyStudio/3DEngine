using System.Runtime.CompilerServices;

namespace Engine;

// Which meshes the field takes as the same one from frame to frame.
internal sealed partial class SceneFieldPlan
{
    // Meshes told apart as their records are, but for light the field lends none of (SameLight),
    // and hashed by their vertices and where they stand alone, since a record's hash of every
    // field, the matrix's sixteen among them, is a call a field in a build that is not optimized,
    // and the plan hashes each mesh that moves a few times a frame.
    private sealed class Keys(Func<Instance, bool> carried) : IEqualityComparer<Instance>
    {
        public bool Equals(Instance a, Instance b) =>
            a.Equals(b) || a.Emission != b.Emission && a.Equals(b with { Emission = a.Emission }) && SameLight(in a, in b, carried);

        public int GetHashCode(Instance instance) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(instance.Vertices), instance.World.M41, instance.World.M42, instance.World.M43);
    }

    // Whether two meshes are drawn the same, through the same world matrix too where `placed` is
    // set, compared in place, where a record's equality copies each and calls a comparer a field.
    private bool Same(in Instance a, in Instance b, bool placed) =>
        a.Mesh == b.Mesh && ReferenceEquals(a.Vertices, b.Vertices) && (!placed || a.World == b.World) && a.DoubleSided == b.DoubleSided
        && a.Color == b.Color && ReferenceEquals(a.Parts, b.Parts) && a.Roughness == b.Roughness && a.Metallic == b.Metallic
        && a.LightThrough == b.LightThrough && SameLight(in a, in b, _carried);

    // Whether the field lends the same of the light two meshes emit. Its cells lend none of a mesh
    // that emits none, nor of one global illumination carries as a glow light, and nothing reads
    // there which of the two a mesh is or how bright. So a lamp that flickers, goes out or comes on
    // stays the still mesh it is, where one taken as another at each change would have the cells
    // about it built again and the light about it let go with every cascade's build.
    private static bool SameLight(in Instance a, in Instance b, Func<Instance, bool> carried) =>
        a.Emission == b.Emission || LendsNone(in a, carried) && LendsNone(in b, carried);

    private static bool LendsNone(in Instance instance, Func<Instance, bool> carried) =>
        instance.Emission is { X: <= 0, Y: <= 0, Z: <= 0 } || carried(instance);
}

using System.Runtime.CompilerServices;

namespace Engine;

// Which meshes the field takes as the same one from frame to frame.
internal sealed partial class SceneFieldPlan
{
    // Meshes told apart as their records are, but for the light of one global illumination carries
    // (SameLight), and hashed by their vertices and where they stand alone, since a record's hash
    // of every field, the matrix's sixteen among them, is a call a field in a build that is not
    // optimized, and the plan hashes each mesh that moves a few times a frame.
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

    // Whether the field holds the same of the light two meshes emit. Of one global illumination
    // carries as a glow light it holds that it is carried, and nothing reads how bright it is
    // there, so a lamp that flickers stays the still mesh it is, where one taken as another at
    // every swing would have the cells about it built again and the light about it let go each
    // frame.
    private static bool SameLight(in Instance a, in Instance b, Func<Instance, bool> carried) => a.Emission == b.Emission || carried(a) && carried(b);
}

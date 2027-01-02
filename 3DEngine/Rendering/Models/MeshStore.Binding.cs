using System.Numerics;

namespace Engine;

internal sealed partial class MeshStore
{
    /// <summary>
    /// How a model's skeleton holds one of its meshes. All meshes of a model have the array of the
    /// bones' parents in common, and the same mesh of two posed copies has the whole binding in
    /// common, so what is made from it once serves every copy.
    /// </summary>
    /// <param name="rest">The mesh's vertices at rest.</param>
    /// <param name="joints">Four joints a vertex.</param>
    /// <param name="weights">Four weights a vertex.</param>
    /// <param name="boneOfJoint">The bone each joint is.</param>
    /// <param name="fromRest">Each joint's matrix from the rest to the bone's own space.</param>
    /// <param name="parents">Each bone's parent, -1 for a root.</param>
    public sealed class Binding(ModelVertex[] rest, ushort[] joints, float[] weights, int[] boneOfJoint, Matrix4x4[] fromRest, int[] parents)
    {
        /// <summary>The mesh's vertices at rest.</summary>
        public ModelVertex[] Rest { get; } = rest;

        /// <summary>The bone each joint is.</summary>
        public int[] BoneOfJoint { get; } = boneOfJoint;

        /// <summary>Each joint's matrix from the rest to the bone's own space.</summary>
        public Matrix4x4[] FromRest { get; } = fromRest;

        /// <summary>Each bone's parent, -1 for a root.</summary>
        public int[] Parents { get; } = parents;

        /// <summary>The bone that holds each vertex the most.</summary>
        public int[] Holders()
        {
            var bones = new int[Rest.Length];
            for (int v = 0; v < bones.Length && 4 * v + 3 < joints.Length; v++)
            {
                var most = 0;
                for (int k = 1; k < 4; k++)
                    if (weights[4 * v + k] > weights[4 * v + most]) most = k;
                bones[v] = BoneOfJoint[Math.Min(joints[4 * v + most], BoneOfJoint.Length - 1)];
            }
            return bones;
        }
    }
}

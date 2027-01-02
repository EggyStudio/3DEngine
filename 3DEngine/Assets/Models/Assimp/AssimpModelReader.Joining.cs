using System.Numerics;
using A = Assimp;

namespace Engine;

internal sealed partial class AssimpModelReader
{
    // -- Vertices of a file with bones

    // How far apart two values of a vertex may lie and still be one, squared, as in Assimp's step.
    private const float Alike = 1e-10f;

    // Joins the vertices of a mesh that are alike in all they have, the bones that hold them and
    // their weights among it. Assimp's own step leaves the bones out of what it compares, so where
    // two parts of a figure touch, the corners of the one would go with the bone of the other.
    private static void JoinVertices(A.Mesh mesh)
    {
        var many = mesh.VertexCount;
        List<Vector3>[] values =
        [
            .. new[] { mesh.Vertices, mesh.Normals, mesh.Tangents, mesh.BiTangents }.Concat(mesh.TextureCoordinateChannels)
                .Concat(mesh.MeshAnimationAttachments.SelectMany(target => new[] { target.Vertices, target.Normals })).Where(list => list.Count == many)
        ];
        List<Vector4>[] colors = [.. mesh.VertexColorChannels.Where(list => list.Count == many)];
        var holds = new List<(int Bone, float Weight)>?[many];
        // A bone of no weight at a vertex does not hold it, though Assimp may name it there.
        for (int b = 0; b < mesh.BoneCount; b++)
            foreach (var held in mesh.Bones[b].VertexWeights.Where(weight => weight.Weight > 0))
                (holds[held.VertexID] ??= []).Add((b, held.Weight));

        bool Same(int a, int b)
        {
            foreach (var list in values)
                if (Vector3.DistanceSquared(list[a], list[b]) > Alike) return false;
            foreach (var list in colors)
                if (Vector4.DistanceSquared(list[a], list[b]) > Alike) return false;
            return holds[a] is { } one && holds[b] is { } other ? one.SequenceEqual(other) : holds[a] == holds[b];
        }

        // The vertices kept so far, by their place, each with the one before it at the same place.
        var (last, before, into, kept) = (new Dictionary<Vector3, int>(many), new int[many], new int[many], new List<int>());
        for (int v = 0; v < many; v++)
        {
            var at = last.TryGetValue(mesh.Vertices[v], out var first) ? first : -1;
            while (at >= 0 && !Same(kept[at], v)) at = before[at];
            if (at < 0)
            {
                (at, before[kept.Count], last[mesh.Vertices[v]]) = (kept.Count, last.TryGetValue(mesh.Vertices[v], out first) ? first : -1, kept.Count);
                kept.Add(v);
            }
            into[v] = at;
        }

        foreach (var bone in mesh.Bones)
        {
            var held = bone.VertexWeights.Where(weight => kept[into[weight.VertexID]] == weight.VertexID).Select(weight => new A.VertexWeight(into[weight.VertexID], weight.Weight)).ToArray();
            bone.VertexWeights.Clear();
            bone.VertexWeights.AddRange(held);
        }
        foreach (var face in mesh.Faces)
            for (int i = 0; i < face.IndexCount; i++) face.Indices[i] = into[face.Indices[i]];
        foreach (var list in values) Keep(list, kept);
        foreach (var list in colors) Keep(list, kept);
    }

    private static void Keep<T>(List<T> values, List<int> kept)
    {
        for (int i = 0; i < kept.Count; i++) values[i] = values[kept[i]];
        values.RemoveRange(kept.Count, values.Count - kept.Count);
    }
}

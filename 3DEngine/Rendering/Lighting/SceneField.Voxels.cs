using System.Numerics;

namespace Engine;

// The still meshes as the voxel store is filled from them.
internal sealed partial class SceneFieldRenderer
{
    /// <summary>
    /// A still mesh where it stands, its look and the part of its faces its texture leaves
    /// standing.
    /// </summary>
    internal readonly record struct StillMesh(int Mesh, ModelVertex[] Vertices, uint[] Indices, Matrix4x4 World, Vector3 Color, float Roughness,
        float Metallic, float Stands, bool Both);

    /// <summary>The still meshes drawn this frame whose triangles the CPU holds.</summary>
    internal IEnumerable<StillMesh> StillMeshes(TextureStore? textures) => _plan is { } plan ? Meshes(textures, place => plan.IsStill(Drawn[place].Instance)) : [];

    /// <summary>
    /// The meshes drawn this frame that move and do not bend, as they stand in it.
    /// </summary>
    internal IEnumerable<StillMesh> MovingMeshes(TextureStore? textures) =>
        _plan is { AnyMoves: true } plan ? Meshes(textures, plan.Moves) : [];

    private IEnumerable<StillMesh> Meshes(TextureStore? textures, Func<int, bool> taken)
    {
        for (int place = 0; place < _drawn.Count; place++)
            if (_drawn[place] is (var instance, false) && taken(place) && _indices.TryGetValue(instance.Vertices, out var indices) && indices.Length >= 3)
                yield return new StillMesh(instance.Mesh, instance.Vertices, indices, instance.World, instance.Color, instance.Roughness, instance.Metallic,
                    CoverOf(instance, textures), instance.DoubleSided);
    }

    /// <summary>
    /// Writes a mesh's corners, four uints each, its place, and in the last its vertex's color,
    /// three sRGB bytes, red lowest, white for a mesh with none, and above them a bit set where
    /// the edge from it to the triangle's next corner is open, no other triangle's.
    /// </summary>
    internal void PackCorners(int mesh, ModelVertex[] vertices, uint[] indices, Span<uint> to)
    {
        var open = OpenEdgesOf(vertices, indices);
        var colors = _store?.StreamsOf(mesh)?.Colors is { } given && given.Length == vertices.Length ? given : null;
        for (int i = 0; i < indices.Length / 3 * 3; i++)
        {
            var position = vertices[indices[i]].Position;
            (to[4 * i], to[4 * i + 1], to[4 * i + 2]) =
                (BitConverter.SingleToUInt32Bits(position.X), BitConverter.SingleToUInt32Bits(position.Y), BitConverter.SingleToUInt32Bits(position.Z));
            var color = colors?[indices[i]] ?? Color.White;
            to[4 * i + 3] = color.R | (uint)color.G << 8 | (uint)color.B << 16 | ((open[i >> 5] >> (i & 31) & 1u) << 24);
        }
    }
}

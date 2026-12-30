using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine;

// How much of a mesh stands that its texture's alpha cuts out.
internal sealed partial class SceneFieldRenderer
{
    // The places a mesh's faces are read at, laid evenly over their area.
    private const int CoverPlaces = 4096;

    // The parts found of a mesh, each by the texture, the cutoff and the alphas it was found by,
    // and how many a mesh keeps, past which they are found anew.
    private readonly record struct Cover(int Texture, float Cutoff, TextureAlphas Alphas, TextureWrap Wrap, float Part);
    private readonly ConditionalWeakTable<ModelVertex[], List<Cover>> _covers = [];
    private const int CoversKept = 8;

    /// <summary>
    /// The part of a copy's faces its texture's alpha leaves standing, by their area and over the
    /// part of the texture they show, from 0 to 1, and 1 for a copy nothing is cut out of or
    /// whose texture's pixels are not known.
    /// </summary>
    internal float CoverOf(in SceneFieldPlan.Instance instance, TextureStore? textures)
    {
        if (!(instance.Cutoff > 0)) return 1;
        if (textures?.AlphasOf(instance.Texture) is not var (alphas, wrap)) return instance.Cutoff > 1 ? 0 : 1;
        if (!_indices.TryGetValue(instance.Vertices, out var indices)) return 1;
        var covers = _covers.GetOrCreateValue(instance.Vertices);
        foreach (var cover in covers)
            if (cover.Texture == instance.Texture && cover.Cutoff == instance.Cutoff && cover.Alphas == alphas && cover.Wrap == wrap) return cover.Part;
        if (covers.Count == CoversKept) covers.Clear();
        var part = Standing(instance.Vertices, indices, alphas, wrap, instance.Cutoff);
        covers.Add(new Cover(instance.Texture, instance.Cutoff, alphas, wrap, part));
        return part;
    }

    // Each place stands for one share of the mesh's area, the places within a triangle dealt over
    // it by a sequence of two dimensions that leaves no wide gap.
    private static float Standing(ModelVertex[] vertices, uint[] indices, TextureAlphas alphas, TextureWrap wrap, float cutoff)
    {
        double AreaOf(int t)
        {
            var (a, b, c) = (vertices[indices[t]].Position, vertices[indices[t + 1]].Position, vertices[indices[t + 2]].Position);
            return Vector3.Cross(b - a, c - a).Length();
        }
        var (all, passed) = (0.0, 0.0);
        for (int t = 0; t + 2 < indices.Length; t += 3) all += AreaOf(t);
        if (!(all > 0)) return 1;
        var (place, held) = (0, 0);
        for (int t = 0; t + 2 < indices.Length && place < CoverPlaces; t += 3)
        {
            passed += AreaOf(t);
            for (; place < CoverPlaces && (place + 0.5) * all < passed * CoverPlaces; place++)
            {
                var (u, v) = ((float)((place + 1) * 0.7548776662466927 % 1), (float)((place + 1) * 0.5698402909980532 % 1));
                if (u + v > 1) (u, v) = (1 - u, 1 - v);
                var (a, b, c) = (vertices[indices[t]].Uv, vertices[indices[t + 1]].Uv, vertices[indices[t + 2]].Uv);
                if (alphas.At(a + (b - a) * u + (c - a) * v, wrap) >= cutoff) held++;
            }
        }
        return held / (float)Math.Max(1, place);
    }
}

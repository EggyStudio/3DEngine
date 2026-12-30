using System.Numerics;

namespace Engine;

/// <summary>
/// A texture's alphas at up to 128 pixels along each side, each in the middle of its share, by
/// which it is known how much of a mesh stands that the texture cuts out.
/// </summary>
internal sealed class TextureAlphas
{
    private const int Side = 128;

    private readonly byte[] _alphas;
    private readonly int _width, _height;

    private TextureAlphas(byte[] alphas, int width, int height) => (_alphas, _width, _height) = (alphas, width, height);

    /// <summary>
    /// The alphas of an image <paramref name="width"/> pixels wide, or null where every one is
    /// solid.
    /// </summary>
    internal static TextureAlphas? Of(byte[] rgba, int width)
    {
        var solid = true;
        for (int i = 3; i < rgba.Length && solid; i += 4) solid = rgba[i] == 255;
        if (solid) return null;
        var height = rgba.Length / 4 / width;
        var (across, down) = (Math.Min(width, Side), Math.Min(height, Side));
        var alphas = new byte[across * down];
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
                alphas[y * across + x] = rgba[((2 * y + 1) * height / (2 * down) * width + (2 * x + 1) * width / (2 * across)) * 4 + 3];
        return new TextureAlphas(alphas, across, down);
    }

    /// <summary>The alpha at texture coordinates, from 0 to 1.</summary>
    internal float At(Vector2 uv, TextureWrap wrap)
    {
        int Along(float at, int count) => Math.Clamp((int)(Wrapped(at, wrap) * count), 0, count - 1);
        return _alphas[Along(uv.Y, _height) * _width + Along(uv.X, _width)] / 255f;
    }

    private static float Wrapped(float at, TextureWrap wrap) => wrap switch
    {
        TextureWrap.Clamp => at,
        TextureWrap.MirrorClamp => Math.Abs(at),
        TextureWrap.MirrorRepeat => 1 - Math.Abs(at - 2 * MathF.Floor(at / 2) - 1),
        _ => at - MathF.Floor(at),
    };
}

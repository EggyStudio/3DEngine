using System.Numerics;
using Engine.Tests.Assets.Textures;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

public sealed partial class OffscreenRenderTests
{
    [NeedsVulkanFact]
    public void A_Masked_Cutouts_Edge_Shares_Its_Pixels_Between_Samples_Where_The_Frame_Has_Several()
    {
        // A disc cut from a blue quad by its texture's alpha, before a red wall. With one sample a
        // pixel shows the disc or the wall. With four, a pixel the cutout's edge crosses shows both
        // in the share of its samples the disc covers, as a pixel a triangle's edge crosses does.
        var disc = new byte[32 * 32 * 4];
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
        {
            var inside = (x - 15.5f) * (x - 15.5f) + (y - 15.5f) * (y - 15.5f) < 12 * 12;
            (disc[(y * 32 + x) * 4], disc[(y * 32 + x) * 4 + 1], disc[(y * 32 + x) * 4 + 2], disc[(y * 32 + x) * 4 + 3]) =
                (255, 255, 255, inside ? (byte)255 : (byte)0);
        }

        var single = Mixed(MaskedBeforeAWall(1, new Image(disc, 32, 32), "disc-1"));
        var four = Mixed(MaskedBeforeAWall(4, new Image(disc, 32, 32), "disc-4"));

        single.Should().Be(0, "with one sample a pixel is in the disc or not");
        four.Should().BeGreaterThan(60, $"with four a pixel the cutout's edge crosses is partly covered, {four} of them");
    }

    [NeedsVulkanFact]
    public void A_Masked_Edge_Shared_Between_Samples_Stays_A_Pixel_Wide_Where_Its_Texture_Is_Magnified()
    {
        // A texture of two texels, clear and solid, filtered across the quad, so its alpha climbs
        // from 0 to 1 over half the quad's width. Taken as the samples covered as it is, the cut
        // would fade over that half. Sharpened by how fast the alpha changes across the screen, it
        // is cut where the alpha crosses the cutoff, within a pixel or two.
        var image = MaskedBeforeAWall(4, new Image([255, 255, 255, 0, 255, 255, 255, 255], 2, 1), "ramp-4");

        var row = Mixed(image, 48);
        row.Should().BeLessThanOrEqualTo(2, $"the cut is sharp where the texture is magnified, {row} pixels of the row mixing the quad and the wall");
        Count(image, 0, 48, 96, 49, c => c.B > 40 && c.R < 10).Should().BeGreaterThan(10, "the solid half of the quad is drawn");
    }

    [NeedsVulkanTheory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_Far_Masked_Pattern_Finer_Than_A_Pixel_Is_Cut_Out_Rather_Than_Left_Out_Whole(int samples)
    {
        // A quad whose texture has about eight texels to a pixel, each patch of two by two solid
        // three times in ten. The level its color is read at holds near three tenths everywhere,
        // under the cutoff of a half, so a cut read there would leave nothing of the quad.
        var image = MaskedBeforeAWall(samples, Patches(512), "patches-" + samples, levels: true);

        var share = Count(image, 28, 28, 68, 68, c => c.B > 30) / 1600f;
        share.Should().BeInRange(0.15f, 0.6f, $"the quad's solid patches show, over {share} of its pixels");
    }

    [NeedsVulkanFact]
    public void A_Masked_Pattern_Finer_Than_The_Shadow_Maps_Texels_Casts_The_Shadow_Of_Its_Solid_Part()
    {
        // The same pattern on a unit square a unit in front of a wall, which the sun along -X and
        // -Z throws a unit to the left, beside the wall with no square before it.
        Open(64, 64);
        var camera = new Camera3D(new Vector3(0, 0, 4), Vector3.Zero, Vector3.UnitY, 45);
        var wall = LoadModelFromMesh(GenMeshPlane(4, 4, 1, 1));
        var square = LoadModelFromMesh(GenMeshPlane(1, 1, 1, 1));
        var texture = LoadTextureFromImage(Patches(1024));
        GenTextureMipmaps(ref texture);
        SetTextureFilter(texture, TextureFilter.Trilinear);
        square.Materials[0] = new ModelMaterial(Color.White, texture) { AlphaMode = MaterialAlphaMode.Mask };
        CreateDirectionalLight(Vector3.Normalize(new Vector3(-1, 0, -1)), Color.White, 1, castsShadows: true);
        float Lit(bool shaded)
        {
            var image = Capture(() =>
            {
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                DrawModelEx(wall, Vector3.Zero, Vector3.UnitX, 90, Vector3.One, Color.White);
                if (shaded) DrawModelEx(square, new Vector3(0.75f, 0, 1), Vector3.UnitX, 90, Vector3.One, Color.White);
                EndMode3D();
            }, shaded ? "patches shade" : "patches bare");
            var sum = 0f;
            for (int y = 27; y < 37; y++)
            for (int x = 22; x < 32; x++)
                sum += GetImageColor(image, x, y).R / 100f;
            return sum;
        }

        var (bare, shaded) = (Lit(false), Lit(true));
        shaded.Should().BeLessThan(0.96f * bare, $"the solid patches keep a part of the sun off the wall, {shaded} of {bare}");
        UnloadModel(square);
        UnloadModel(wall);
        UnloadTexture(texture);
    }

    [NeedsVulkanFact]
    public void A_Quarter_Of_A_Pixels_Steps_Across_A_Texture_Reads_It_Two_Levels_Finer()
    {
        // A texture whose level k has an alpha of k eighths, drawn at eight texels to a pixel, so a
        // plain read has level 3 and the steps by which a masked material's alpha is read level 1.
        // The read by a level bias and the read of level 1 by its number are written down beside
        // them, to tell which of the four a device takes from another level.
        Open(32, 32, samples: 1);
        var path = Path.Combine(_folder.Path, "levels.ktx2");
        File.WriteAllBytes(path, Ktx2Files.Solid(146, 256, level => Ktx2Files.Bc7(255, 255, 255, Math.Min(32 * level + 1, 255))));
        var texture = LoadTexture(path);
        var target = LoadRenderTexture(32, 32, PixelFormat.UncompressedR8G8B8A8);
        var shader = LoadShaderFromMemory("""
            import engine;

            [shader("fragment")]
            float4 fragmentMain(VertexOutput input) : SV_Target
            {
                float2 across = 0.25 * ddx(input.uv), down = 0.25 * ddy(input.uv);
                return float4(boundTexture.Sample(input.uv).a, boundTexture.SampleBias(input.uv, -2.0).a,
                    boundTexture.SampleGrad(input.uv, across, down).a, boundTexture.SampleLevel(input.uv, 1.0).a);
            }
            """, "levels.slang");
        Capture(() =>
        {
            BeginTextureMode(target);
            ClearBackground(Color.Blank);
            rlDisableColorBlend();
            BeginShaderMode(shader);
            DrawTexturePro(texture, new Rectangle(0, 0, 256, 256), new Rectangle(0, 0, 32, 32), Vector2.Zero, 0, Color.White);
            EndShaderMode();
            rlEnableColorBlend();
            EndTextureMode();
            ClearBackground(Color.Black);
        }, "levels");

        var read = GetImageColor(LoadImageFromTexture(target.Texture), 16, 16);
        static float Level(byte alpha) => (alpha - 1) / 32f;
        var said = $"a plain read has level {Level(read.R):0.00}, a bias of 2 levels finer {Level(read.G):0.00}, a quarter of the steps {Level(read.B):0.00} and level 1 by its number {Level(read.A):0.00}";
        Console.WriteLine($"[texture levels] {said}");
        Level(read.B).Should().BeInRange(0.75f, 1.25f, said);
        UnloadShader(shader);
        UnloadRenderTexture(target);
        UnloadTexture(texture);
    }

    // A white picture of the size given whose every patch of two by two texels is solid three
    // times in ten and clear else, the same on every run.
    private static Image Patches(int size)
    {
        var random = new Random(1);
        var pixels = new byte[size * size * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < size; y += 2)
        for (int x = 0; x < size; x += 2)
        {
            var alpha = random.NextDouble() < 0.3 ? (byte)255 : (byte)0;
            foreach (var at in new[] { y * size + x, y * size + x + 1, (y + 1) * size + x, (y + 1) * size + x + 1 })
                pixels[at * 4 + 3] = alpha;
        }
        return new Image(pixels, size, size);
    }

    // A quad of the texture given, masked and blue, before a red wall, drawn at the samples given,
    // the texture with its smaller levels where asked for.
    private Image MaskedBeforeAWall(int samples, Image pattern, string name, bool levels = false)
    {
        Open(96, 96, samples);
        var texture = LoadTextureFromImage(pattern);
        if (levels)
        {
            GenTextureMipmaps(ref texture);
            SetTextureFilter(texture, TextureFilter.Trilinear);
        }
        SetTextureWrap(texture, TextureWrap.Clamp);
        var camera = new Camera3D(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY, 45);
        var wall = LoadModelFromMesh(GenMeshCube(8, 8, 0.1f));
        var front = LoadModelFromMesh(GenMeshPlane(2.4f, 2.4f, 1, 1));
        front.Materials[0] = new ModelMaterial(new Color(0, 0, 255), texture) { AlphaMode = MaterialAlphaMode.Mask };
        var image = Capture(() =>
        {
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawModelEx(front, new Vector3(0, 0, 0.5f), Vector3.UnitX, 90, Vector3.One, Color.White);
            DrawModel(wall, new Vector3(0, 0, -1), 1, new Color(255, 0, 0));
            EndMode3D();
        }, name);
        UnloadModel(front);
        UnloadModel(wall);
        UnloadTexture(texture);
        CloseWindow();
        UseApp(null);
        return image;
    }

    // How many pixels of the image, or of its row given, show both the blue quad and the red wall.
    private static int Mixed(Image image, int row = -1) =>
        Count(image, 0, row < 0 ? 0 : row, image.Width, row < 0 ? image.Height : row + 1, c => c.R > 30 && c.B > 30);
}

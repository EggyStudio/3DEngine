using System.Numerics;
using System.Runtime.InteropServices;
using StbImageSharp;

namespace Engine;

/// <summary>
/// What a mesh is drawn with, which is a color multiplied with a texture when it has one, how
/// metallic and rough it is, a normal map, and a shader of the program's own.
/// </summary>
/// <remarks>
/// The surface follows glTF's metallic-roughness model, which every format Assimp reads is mapped
/// onto. It shows under light entities. A world with none draws the color and the texture unlit,
/// as raylib does, with the material's emission. The color and the texture are sRGB, as
/// raylib's colors are, and the model pass decodes them to light them in linear space. The maps
/// are linear.
/// </remarks>
public record struct ModelMaterial(Color Color, Texture2D Texture = default)
{
    /// <summary>
    /// The name the material has in its model's file, empty for one the program makes.
    /// </summary>
    /// <remarks>
    /// A file's materials keep their names and their places apart even where two hold the same
    /// values, so a program finds one and changes it alone, as
    /// <c>Array.FindIndex(house.Materials, material => material.Name == "door")</c> does.
    /// </remarks>
    public string Name { get; set; } = "";

    /// <summary>How metallic the surface is, from 0 (plastic, stone, wood) to 1 (bare metal), multiplied by the blue of <see cref="MetallicRoughnessMap"/>.</summary>
    public float Metallic { get; set; } = 0;

    /// <summary>How rough the surface is, from 0 (a mirror) to 1 (chalk), multiplied by the green of <see cref="MetallicRoughnessMap"/>.</summary>
    public float Roughness { get; set; } = 0.5f;

    /// <summary>A tangent-space normal map, with up toward the top of the image, as glTF has it. A default texture means none.</summary>
    public Texture2D NormalMap { get; set; }

    /// <summary>How strongly <see cref="NormalMap"/> bends the surface, 1 as authored.</summary>
    public float NormalScale { get; set; } = 1;

    /// <summary>A map with roughness in green and metallic in blue, as glTF packs them. A default texture means none.</summary>
    public Texture2D MetallicRoughnessMap { get; set; }

    /// <summary>
    /// How the color's and the texture's alpha are meant. Blend, the default, lets what is behind
    /// show through where alpha is below one, drawn after the opaque meshes. Mask cuts out what
    /// is below <see cref="AlphaCutoff"/> and keeps the rest solid. Opaque ignores alpha, as a
    /// glTF material that says so is drawn.
    /// </summary>
    public MaterialAlphaMode AlphaMode { get; set; } = MaterialAlphaMode.Blend;

    /// <summary>The alpha below which <see cref="MaterialAlphaMode.Mask"/> cuts the surface out.</summary>
    public float AlphaCutoff { get; set; } = 0.5f;

    /// <summary>
    /// Whether both sides of each face are drawn. Only a face's front is unless this is set, the
    /// side its corners go round counterclockwise, as raylib draws a face, so a maze's roof hides
    /// nothing from above. A leaf or a flag seen from behind sets it, and a glTF file says for each
    /// of its materials.
    /// </summary>
    public bool DoubleSided { get; set; }

    /// <summary>Whether the surface casts shadows, true unless set, false for an emissive mesh, a light's bulb or an effect that would darken what is under it.</summary>
    public bool CastsShadows { get; set; } = true;

    /// <summary>
    /// Whether the surface is drawn into the shadow maps alone, casting its shadow and seen nowhere,
    /// false unless set, as a game draws what its view leaves out between that view and a light.
    /// </summary>
    /// <remarks>
    /// A mesh a game leaves undrawn because its eye cannot see it is left out of the sun's shadow
    /// maps too, and the sun then reaches a cave's floor through the rock over it. Drawn through a
    /// material with this set, a mesh casts its shadow and is drawn into nothing else, not the
    /// view, a render texture or a probe's faces, nor the window's depth that occlusion and global
    /// illumination read. The scene's field holds it as any other, since rock blocks light whether
    /// it is drawn or not, so global illumination keeps the sky's light off the cave and the shadow
    /// maps keep the sun's off it. With <see cref="CastsShadows"/> false as well it draws nothing.
    /// </remarks>
    public bool ShadowOnly { get; set; }

    /// <summary>
    /// Whether global illumination holds the surface, true unless set, so it sends on the light
    /// that reaches it and stands in the way of the light behind it, false for a mesh that moves
    /// often and matters little to the light around it, as a game's animals and people.
    /// </summary>
    /// <remarks>
    /// The scene's field stamps a mesh again in each frame it moves, a cost to the CPU and the GPU
    /// paid for each piece of a walking animal. A mesh with this false casts its shadows and is lit
    /// as any other, and the field, the glow lights and the path-traced reference of global
    /// illumination leave it out, so it reflects no indirect light and holds none back. A surface
    /// that casts no shadow is left out of them already.
    /// </remarks>
    public bool BouncesLight { get; set; } = true;

    /// <summary>The color the surface emits whatever lights it, black for none.</summary>
    public Color Emissive { get; set; } = Color.Black;

    /// <summary>How bright <see cref="Emissive"/> is, 1 for the color as it is and more for a light that blooms past white.</summary>
    public float EmissiveIntensity { get; set; } = 1;

    /// <summary>
    /// The luminance <see cref="Emissive"/> is given off at in candelas a square meter, seen through
    /// the camera <c>E3D.SetCameraExposure</c> sets as a light given in physical units is and
    /// in place of <see cref="EmissiveIntensity"/>, or 0 for that plain intensity.
    /// </summary>
    /// <remarks>
    /// The frame holds 1.2 times 2 to the camera's EV100 candelas a square meter as 1, so a lamp's
    /// glass of 500 reads as an eightieth of that under a sunny day's EV 15 and as 13 under a lit
    /// street's EV 5 at night.
    /// </remarks>
    public float EmissiveLuminance { get; set; }

    /// <summary>An sRGB map multiplying <see cref="Emissive"/>, as a screen's picture or a sign's letters. A default texture means none.</summary>
    public Texture2D EmissiveMap { get; set; }

    /// <summary>A map whose red darkens the light from all around in the surface's creases, as glTF has it. A default texture means none.</summary>
    public Texture2D OcclusionMap { get; set; }

    /// <summary>How strongly <see cref="OcclusionMap"/> darkens, from 0 to 1.</summary>
    public float OcclusionStrength { get; set; } = 1;

    /// <summary>
    /// How far, in world units, light that enters the surface travels under it before it leaves,
    /// as it does in skin, wax, marble or a leaf, 0 for none, which is the default.
    /// </summary>
    /// <remarks>
    /// Light scattered under the surface softens the line between lit and shadowed and takes the
    /// colors that travel farthest past it, as red does in skin. It is worked out over the
    /// window's frame for an opaque or masked surface drawn with the model pass's own shader, so a
    /// render texture and a reflection probe's faces draw the surface without it.
    /// </remarks>
    public float SubsurfaceRadius { get; set; }

    /// <summary>
    /// How far each of red, green and blue travels under the surface, each a share of
    /// <see cref="SubsurfaceRadius"/> from 0 to 255 of it, white for all alike, as (255, 90, 60)
    /// for skin, whose red goes farthest.
    /// </summary>
    public Color SubsurfaceColor { get; set; } = Color.White;

    /// <summary>
    /// How thick the material's parts are, in world units, which the light from behind a part
    /// crosses at most, or 0 to have the scene measure it alone. A glTF file's
    /// <c>KHR_materials_volume</c> thickness sets it.
    /// </summary>
    /// <remarks>
    /// The light that comes through a part from behind falls with the thickness the scene's
    /// distance field or the sun's shadow map measures toward its light, which holds a leaf drawn
    /// as one sheet a cell thick, half a cell either side of it, and measures nothing at all toward
    /// a lamp that casts no shadow where the field is coarse. A thickness set here caps what was
    /// measured and stands in where nothing was.
    /// </remarks>
    public float SubsurfaceThickness { get; set; }

    /// <summary>
    /// The share of light that passes a unit of the surface's depth, as through a canopy's leaves,
    /// from 0, solid, the default, to 1, which lets all of it through, as the path-traced reference
    /// traces it.
    /// </summary>
    /// <remarks>
    /// The rays of global illumination end at such a surface as at a solid one, so the floor under
    /// a canopy takes none of the light its leaves let through. The paths of the reference the
    /// <c>gi.reference</c> command traces cross it, each keeping that share of its light for each
    /// unit it runs through. The share leaves the sun's shadow map alone, so the surface casts its
    /// whole shadow of the sun.
    /// </remarks>
    public float LightThrough { get; set; }

    /// <summary>
    /// A shader that draws the mesh in place of the model pass's own, which imports
    /// <c>modelpass</c> and has its uniforms set by name. A default shader uses the model pass's.
    /// </summary>
    /// <remarks>As raylib's <c>material.shader</c>: <c>model.Materials[0].Shader = LoadShader("toon.slang");</c>.</remarks>
    public Shader Shader { get; set; }
}

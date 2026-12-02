using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine;

/// <summary>One light as the model pass's uniform buffer holds it, four <c>float4</c>, 64 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LightUboEntry
{
    /// <summary>xyz: world position. w: the <see cref="LightKind"/> as a number.</summary>
    public Vector4 PositionAndKind;

    /// <summary>xyz: the way the light points. w: its range, 0 for none.</summary>
    public Vector4 DirectionAndRange;

    /// <summary>xyz: color times intensity. w: 1 when it casts shadows.</summary>
    public Vector4 ColorAndShadow;

    /// <summary>x: cosine of a spot's inner angle. y: cosine of its outer angle.</summary>
    public Vector4 Cone;
}

/// <summary>
/// CPU mirror of the lighting UBO the model pass reads (<c>modelpass.slang</c>), a count, the
/// shadowed light and its cascades' world to map transforms, then a fixed-size array of
/// <see cref="LightUboEntry"/>, worked out in world numbers and uploaded with every place in it
/// against the frame's origin (<c>LightingUboPrepare.Placed</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LightingUbo
{
    /// <summary>Number of valid entries in <c>Lights</c> (<c>0..MaxLights</c>).</summary>
    public int LightCount;

    /// <summary>The index in <c>Lights</c> of the light the shadow map was drawn from, or -1 for none.</summary>
    public int ShadowLight;

    /// <summary>How many of <see cref="ShadowCascades"/> hold a cascade.</summary>
    public int CascadeCount;

    /// <summary>The index in <c>Lights</c> of the spot light drawn into the map's last tile, or -1 for none.</summary>
    public int SpotShadowCount;

    /// <summary>
    /// The width in world units one texel of each cascade covers, which the shader offsets a surface
    /// by along its normal, and in the slot after the counted cascades the fill's, 0 where there is
    /// no fill.
    /// </summary>
    public Vector4 ShadowTexels;

    /// <summary>
    /// World space to each cascade's clip space, the light's view and projection, nearest first,
    /// and in the slot after the counted cascades the fill's.
    /// </summary>
    public ShadowCascadeArray ShadowCascades;

    /// <summary>x: the environment map's intensity. y: its last mip. z: 1 when there is one. w: the exposure a reflection probe's faces are drawn at, 0 meaning 1.</summary>
    public Vector4 Environment;

    /// <summary>Inline fixed-size light array. Use <see cref="LightingUboPacker.WriteEntry"/> to populate by index.</summary>
    public LightUboEntryArray Lights;

    /// <summary>x: the width of a point light's shadow texel per unit of distance from it. y: how many are shadowed. z: how many of them have a layer to each face.</summary>
    public Vector4 PointShadow;

    /// <summary>World space to each face's clip space for each shadowed point light, six to a light.</summary>
    public PointShadowFaceArray PointShadowFaces;

    /// <summary>The width of each shadowed spot light's texel per unit of distance from it, by slot, four to an element.</summary>
    public SpotTexelArray SpotShadowTexels;

    /// <summary>World space to each shadowed spot light's clip space, by slot.</summary>
    public SpotShadowArray SpotShadows;

    /// <summary>How many of <see cref="Probes"/> are bound, in x.</summary>
    public Vector4 ProbeCount;

    /// <summary>The reflection probes bound this frame, by the slot their cube is bound at.</summary>
    public ProbeUboArray Probes;

    /// <summary>x: 1 when the model pass leaves the view's light linear, a reflection probe's faces. y: 1 when it leaves it encoded on past 1 with no tonemap, the window's, which the pass after the scene bends.</summary>
    public Vector4 Output;

    /// <summary>x: 1 when the view's ambient light is darkened by the occlusion bound beside the buffer, the window's or a render target's drawn through a camera. y: 1 when the shadowed directional light is darkened by its green channel. zw: the pixels temporal antialiasing moved the window's frame by, which a pixel's place in the screen's images is taken back by.</summary>
    public Vector4 AmbientOcclusion;

    /// <summary>
    /// x: 1 when the view's light from all around is indirect light, read from the probes
    /// bound beside the buffer, the window's, a render target's and a probe capture's alike. y: the
    /// probes' spacing in cells. z: the probes along each side of a cascade. w: how many cascades.
    /// </summary>
    public Vector4 Indirect;

    /// <summary>
    /// x: the pixels along each side of a screen probe's tile. y: 1 when the screen's probes are
    /// read before the world's. z: 1 where they are put in at <see cref="GlobalIllumination.Low"/>
    /// and stand for the glow lights alone, whose light on the depth's texels is read. w: the
    /// switches a reading sets, 1 every surface white, 2 the reflection of the indirect light left
    /// out and 4 the materials' normal maps left out (<c>gi.albedo</c>, <c>gi.specular</c> and
    /// <c>gi.normals</c>), 8 the surfaces' roughness left unwidened, where specular antialiasing
    /// is off (<c>SetSpecularAntialiasing</c>), and 64 a pixel's probes below every surface that it
    /// does not see kept at a twentieth of their weight (<c>gi.under off</c>).
    /// </summary>
    public Vector4 Screen;

    /// <summary>The window's camera this frame, world to clip space, which a glossy surface's reflection is traced through the window's depth with.</summary>
    public Matrix4x4 ReflectViewProjection;

    /// <summary>Clip space back to the world, for the points of the window's depth a reflection meets.</summary>
    public Matrix4x4 ReflectInverseViewProjection;

    /// <summary>The window's camera the frame before, which a reflection looks the surface it met up in the frame before's picture by.</summary>
    public Matrix4x4 ReflectLastViewProjection;

    /// <summary>Its clip space back to the world, for the surface the frame before's depth held where a reflection looks.</summary>
    public Matrix4x4 ReflectLastInverseViewProjection;

    /// <summary>
    /// x: 1 when a glossy surface traces its reflection, the window's alone. y: the roughness from
    /// which none is traced. z: the steps through the window's depth. w: 1 when the frame before's
    /// picture is held.
    /// </summary>
    public Vector4 Reflection;

    /// <summary>
    /// x: how far a reflection is traced through the window's depth, in world units. y: 1 where a
    /// reflection the field misses is traced through the device's rays. z: 1 where a reflection is
    /// traced through the window's depth before the field, 0 where through the field alone.
    /// </summary>
    public Vector4 ReflectionReach;

    /// <summary>
    /// rgb: what the environment map's light on the scene is multiplied by, the share and the tint
    /// <c>E3D.SetEnvironmentLight</c> set, linear, apart from the sky the map draws.
    /// </summary>
    public Vector4 EnvironmentLight;

    /// <summary>
    /// x: how wide the sun's shadow's edge spreads per unit of a caster's height over the point it
    /// shades, twice the tangent of half the sun's width across (<c>E3D.SetShadowSoftness</c>),
    /// 0 for an edge as sharp everywhere.
    /// </summary>
    public Vector4 ShadowSoftness;

    /// <summary>
    /// The plane the window's glossy surfaces lying in it mirror the scene in
    /// (<c>E3D.SetReflectionPlane</c>), its normal in xyz and how far along it the plane lies in w.
    /// </summary>
    public Vector4 MirrorPlane;

    /// <summary>
    /// x: 1 in the window's view where the scene mirrored in the plane was drawn this frame. y: the
    /// mirrored picture's last mip. z: how far off the plane a surface still takes its image.
    /// </summary>
    public Vector4 Mirror;

    /// <summary>xy: one over the window's width and height, which a pixel's place in the mirrored picture is read by.</summary>
    public Vector4 MirrorScreen;

    /// <summary>x: the window's pixels along each side of a texel of the glow lights' images (<see cref="GpuScreenProbes.GlowTexelAt"/>).</summary>
    public Vector4 ScreenGlow;

    /// <summary>xyz: the frame's render origin (RenderOrigin), which every place in the buffer is against.</summary>
    public Vector4 Origin;

    /// <summary>
    /// x: how far from the window's eye along each axis the split cascades' store holds a point
    /// (<see cref="IIlluminationPasses.SplitReach"/>), across whose outer band its light fades to
    /// the light from beyond the probes, 0 where the view takes no split gather. yzw: the window's
    /// eye against the frame's origin, about which the store holds its points in every view,
    /// written as it is.
    /// </summary>
    public Vector4 Split;
}

/// <summary>One reflection probe as the model pass reads it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ProbeUboEntry
{
    /// <summary>xyz: the middle of the box, where the probe was captured from. w: its intensity.</summary>
    public Vector4 CenterAndIntensity;

    /// <summary>xyz: half the box's size. w: the last mip of its cube.</summary>
    public Vector4 HalfSizeAndMip;
}

/// <summary>Fixed-size storage for the bound reflection probes.</summary>
[InlineArray(LightingUboPacker.MaxProbes)]
internal struct ProbeUboArray
{
    /// <summary>The first probe.</summary>
    public ProbeUboEntry _element0;
}

/// <summary>Fixed-size storage for the shadowed spot lights' texel widths, four to an element.</summary>
[InlineArray((ShadowFit.MaxSpotLights + 3) / 4)]
internal struct SpotTexelArray
{
    /// <summary>The first four spot lights' widths.</summary>
    public Vector4 _element0;
}

/// <summary>Fixed-size storage for the shadowed spot lights' projections.</summary>
[InlineArray(ShadowFit.MaxSpotLights)]
internal struct SpotShadowArray
{
    /// <summary>The first spot light's.</summary>
    public Matrix4x4 _element0;
}

/// <summary>Fixed-size storage for the faces of the shadowed point lights.</summary>
[InlineArray(ShadowFit.MaxPointLights * 6)]
internal struct PointShadowFaceArray
{
    /// <summary>The first face.</summary>
    public Matrix4x4 _element0;
}

/// <summary>Inline storage for <see cref="LightingUbo.ShadowCascades"/>, four matrices.</summary>
[InlineArray(LightingUboPacker.MaxCascades)]
internal struct ShadowCascadeArray
{
    /// <summary>First-element placeholder required by <see cref="InlineArrayAttribute"/>.</summary>
    public Matrix4x4 _element0;
}

/// <summary>Inline fixed-length backing storage for the <see cref="LightingUbo.Lights"/> array.</summary>
[InlineArray(LightingUboPacker.MaxLights)]
internal struct LightUboEntryArray
{
    /// <summary>First-element placeholder required by <see cref="InlineArrayAttribute"/>.</summary>
    public LightUboEntry _element0;
}

/// <summary>
/// Packs a <see cref="RenderLights"/> snapshot into a <see cref="LightingUbo"/> ready
/// for upload through <see cref="DynamicBufferAllocator"/>.
/// </summary>
internal static class LightingUboPacker
{
    /// <summary>
    /// Hard cap on the number of analytic lights the lighting UBO carries per frame.
    /// Matches the array size compiled into the engine-side struct, and shaders should
    /// declare a matching constant. Picked so the whole buffer fits within a single 16 KiB
    /// uniform buffer.
    /// </summary>
    public const int MaxLights = 16;

    /// <summary>The most shadow cascades the buffer carries, the three tiles of the shadow map and the fill past them.</summary>
    public const int MaxCascades = 4;

    /// <summary>The most reflection probes bound at once, each a cube beside the environment map.</summary>
    public const int MaxProbes = 4;

    /// <summary>Returns the byte size of <see cref="LightingUbo"/>.</summary>
    public static int SizeBytes => Marshal.SizeOf<LightingUbo>();

    /// <summary>
    /// Builds a <see cref="LightingUbo"/> by copying up to <see cref="MaxLights"/>
    /// entries from <paramref name="lights"/>. Surplus lights are silently dropped;
    /// the count clamps to <see cref="MaxLights"/>.
    /// </summary>
    public static LightingUbo Pack(IReadOnlyList<RenderLight> lights)
    {
        var ubo = default(LightingUbo);
        int count = lights.Count < MaxLights ? lights.Count : MaxLights;
        ubo.LightCount = count;
        ubo.ShadowLight = -1;


        for (int i = 0; i < count; i++)
        {
            var l = lights[i];
            WriteEntry(ref ubo, i, in l);
        }

        return ubo;
    }

    /// <summary>
    /// Translates a single <see cref="RenderLight"/> into <c>ubo.Lights[index]</c>.
    /// Public so callers needing finer control (filtering, sorting) can pack directly.
    /// </summary>
    public static void WriteEntry(ref LightingUbo ubo, int index, in RenderLight light)
    {
        ref var e = ref ubo.Lights[index];
        e.PositionAndKind = new Vector4(light.Position, (int)light.Kind);
        e.DirectionAndRange = new Vector4(light.Direction, light.Range);
        e.ColorAndShadow = new Vector4(light.EmittedColor, light.CastsShadows ? 1f : 0f);
        e.Cone = new Vector4(light.CosInner, light.CosOuter, 0, 0);
    }
}




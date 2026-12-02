// The model pass's lights' descriptor set, the lights and the shadow maps that cut them, the
// environment map and the reflection probes, the occlusion, and where global illumination is on its
// probes and what a glossy surface traces its reflection through. Imported by lights, which
// reads it, and passed on by modelpass to every shader that imports modelpass.
module lightset;

import scenefield;
import gi;

// One light, packed by LightingUboPacker as position and kind, direction and range, color times
// intensity, and the cosines of a spot's inner and outer angles.
public struct Light
{
    public float4 positionAndKind;
    public float4 directionAndRange;
    public float4 colorAndShadow;
    public float4 cone;
};

// One reflection probe, as ProbeUboEntry holds it, the middle of its box, where it was captured
// from, and its intensity, and half the box's size and its cube's last mip. Its irradiance is in
// the buffer of its slot, which the GPU writes as it filters the capture.
public struct Probe
{
    public float4 centerAndIntensity;
    public float4 halfSizeAndMip;
};

// Laid out as LightingUbo is, every place in it against the frame's origin (RenderOrigin). The
// count, the shadowed light's index or -1, how many cascades it has and the shadowed spot light's
// index or -1 come first, then the world width of a texel of each cascade, the cascades'
// transforms nearest first, and the lights.
public struct Lighting
{
    public int count;
    public int shadowLight;
    public int cascadeCount;
    // How many spot lights cast shadows, drawn into the map's last tile, the whole of it for one
    // and a quarter each for more.
    public int spotShadowCount;
    // A texel's world width for each cascade, and in the slot after the counted cascades the fill's,
    // whose transform follows theirs, 0 where there is no fill.
    public float4 shadowTexels;
    public float4x4 shadowCascades[4];
    // The environment map's intensity, its last mip, 1 when there is one, and the exposure a
    // reflection probe's faces are drawn at, 0 meaning 1.
    public float4 environment;
    public Light lights[16];
    // The width of a point light's shadow texel per unit of distance from it, in x, how many are
    // shadowed in y, and in z how many of them have a layer to each face.
    public float4 pointShadow;
    // A place to each face's clip space for each shadowed point light, six to a light in the
    // order +X, -X, +Y, -Y, +Z, -Z.
    public float4x4 pointShadowFaces[72];
    // The width of each shadowed spot light's texel per unit of distance from it, by slot.
    public float4 spotShadowTexels[3];
    // A place to each shadowed spot light's clip space, by slot.
    public float4x4 spotShadows[10];
    // How many probes are bound, in x, and the probes by the slot their cube is bound at.
    public float4 probeCount;
    public Probe probes[4];
    // 1 in x when toDisplay leaves the view's light linear, a reflection probe's faces, and 1 in y
    // when it encodes it on past 1 with no tonemap, the window's frame, which a pass after the
    // scene bends. Neither for a render texture, whose light toDisplay bends and encodes, its
    // channels past the knee in z bent toward 1 on their own by the strength in w (tonemapKnee).
    public float4 output;
    // 1 in x when the view's ambient light is darkened by ambientOcclusionMap, the window's or a
    // render texture's drawn through a camera, never a probe's faces, and 1 in y when the shadowed
    // directional light is darkened by its green channel, the sun's contact shadows through the
    // scene's distance field. zw: the pixels temporal antialiasing moved the window's frame by,
    // which a pixel's place in the screen's images is taken back by (screenPlace).
    public float4 ambientOcclusion;
    // 1 in x when the view's light from all around is indirect light, read from bouncedLight,
    // in every view where global illumination is on. y: the probes' spacing in cells of the
    // field. z: the probes along each side of a cascade. w: how many cascades.
    public float4 indirect;
    // x: the pixels along each side of a screen probe's tile. y: 1 when the screen's probes, in
    // screenLight and screenSurfaces, are read before the world's. z: 1 at Low, which leaves them
    // out, where they stand for the glow lights alone, whose light on the depth's texels is read.
    // w: the switches a reading sets, 1 where every surface is drawn white, the light alone
    // (gi.albedo off), 2 where the reflection of the indirect light is left out (gi.specular off)
    // and 4 where the materials' normal maps are, the faces lit by their own normals (gi.normals
    // off), set with global illumination off as well. 8 where the surfaces' roughness is left as
    // the materials give it, 16 where the screen's texels are the gather by pixel's, 32 where a
    // pixel reads its probes' faces moved toward the surfaces their rays met (gi.toward), and 64
    // where its probes below every surface that it does not see keep a twentieth of their weight
    // (gi.under off).
    public float4 screen;
    // The window's camera this frame, a place to clip space and back, and the frame before's, both
    // ways, which a glossy surface's reflection is traced through the window's depth with and
    // looked up in the frame before's picture by.
    public float4x4 reflectViewProjection;
    public float4x4 reflectInverseViewProjection;
    public float4x4 reflectLastViewProjection;
    public float4x4 reflectLastInverseViewProjection;
    // x: 1 when a glossy surface traces its reflection, the window's alone. y: the roughness from
    // which none is traced, the probes and the environment reflecting alone. z: the steps through
    // the window's depth. w: 1 when reflectHistory holds the frame before.
    public float4 reflection;
    // x: how far a reflection is traced through the window's depth. y: 1 when a reflection the
    // field misses is traced through rayScene, where the device traces rays. z: 1 when a reflection
    // is traced through the window's depth before the field, and 0 when through the field alone. w:
    // unused.
    public float4 reflectionReach;
    // rgb: what the environment map's light on the scene is multiplied by, the share and the tint
    // the program set, linear, apart from the sky the map draws, which reads environment.x alone.
    public float4 environmentLight;
    // x: how wide the sun's shadow's edge spreads per unit of a caster's height over the point it
    // shades, 0 for an edge as sharp everywhere (cascadeSoftly).
    public float4 shadowSoftness;
    // The plane a program set for the window's glossy surfaces lying in it to mirror the scene in
    // (SetReflectionPlane), its normal toward the side the camera stands on in xyz and how far
    // along it the plane lies in w.
    public float4 mirrorPlane;
    // x: 1 in the window's view where mirrorMap holds the scene mirrored in the plane this frame.
    // y: its last mip. z: how far off the plane a surface still takes it, none that far off. w: unused.
    public float4 mirror;
    // xy: one over the window's width and height, which a pixel's place in mirrorMap is read by.
    public float4 mirrorScreen;
    // x: the window's pixels along each side of a texel of screenGlow, two up to 1,080 rows and more
    // past them (GpuScreenProbes.GlowTexelAt).
    public float4 screenGlow;
    // xyz: the frame's render origin, which every place here is against, a world point being the
    // place plus it (placeOf).
    public float4 origin;
    // x: how far from the window's eye along each axis the split cascades' store holds a point,
    // across whose outer band its light fades to the light from beyond the probes (splitHold), 0
    // where the view takes no split gather. yzw: the window's eye, about which the store holds its
    // points in every view.
    public float4 split;
};

// A world point as a place against the frame's origin, which the functions of lights ending in
// Placed take, for a point a program's shader holds in world numbers.
public float3 placeOf(float3 world)
{
    return world - lighting.origin.xyz;
}

[[vk::binding(0, 1)]]
public ConstantBuffer<Lighting> lighting;

// The depths the shadowed light sees, or a white texture, which reads as nothing in shadow.
[[vk::binding(1, 1)]]
public Texture2D shadowMap;

// The light from all around, prefiltered by roughness down its mips, or a black cube for none.
[[vk::binding(2, 1)]]
public TextureCube environmentMap;

// The same light unfiltered, at about its image's resolution, which sky.slang draws as a backdrop,
// or a black cube for none.
[[vk::binding(3, 1)]]
public TextureCube skyMap;

// The depths the shadowed light sees past its cascades to the camera's far plane, the fill
// cascade, or a white texture where there is none.
[[vk::binding(37, 1)]]
public Texture2D shadowFillMap;

// The scene as the window's camera mirrored in the program's plane sees it, at half the window's
// size in linear light with its mips, upside down, or a white texture where the view has none.
[[vk::binding(38, 1)]]
public Texture2D mirrorMap;

// The depths each shadowed point light sees, a layer for each of its six faces.
[[vk::binding(4, 1)]]
public Texture2DArray pointShadowMap;

// The bound reflection probes' cubes, prefiltered as the environment map is, or black cubes.
[[vk::binding(5, 1)]]
public TextureCube probeMap0;
[[vk::binding(6, 1)]]
public TextureCube probeMap1;
[[vk::binding(7, 1)]]
public TextureCube probeMap2;
[[vk::binding(8, 1)]]
public TextureCube probeMap3;

// How much of the light from all around reaches each pixel of the view, the window or a render
// texture, at half its size, from ao.slang, or a white texture where no occlusion is worked out.
[[vk::binding(9, 1)]]
public Texture2D ambientOcclusionMap;

// The bound reflection probes' irradiance over pi, nine spherical harmonic coefficients in xyz
// each, which the filter that made each probe's cube wrote, or zeros.
[[vk::binding(10, 1)]]
public StructuredBuffer<float4> probeIrradiance0;
[[vk::binding(11, 1)]]
public StructuredBuffer<float4> probeIrradiance1;
[[vk::binding(12, 1)]]
public StructuredBuffer<float4> probeIrradiance2;
[[vk::binding(13, 1)]]
public StructuredBuffer<float4> probeIrradiance3;

// The environment's irradiance the same way, or zeros where there is none.
[[vk::binding(14, 1)]]
public StructuredBuffer<float4> environmentIrradianceBuffer;

// The indirect light reaching each probe, six faces a probe, every cascade, as gi_ambient.slang
// gathers it, and where the scene's distance field it was traced through lies, which the probes
// lie in, or a field of nothing where light does not bounce.
[[vk::binding(15, 1)]]
public Texture3D bouncedLight;

[[vk::binding(16, 1)]]
public ConstantBuffer<SceneFieldInfo> bouncedField;

// How far each probe's rays reached along each of eight by eight directions, as gi_ambient.slang
// lays it out, which weighs how much of a probe a surface takes, or the field's image where light
// does not bounce.
[[vk::binding(31, 1)]]
public Texture3D bouncedReach;

// The share of each probe's faces that sees the sky, laid out as the indirect light is, which
// the environment's reflection is weighed by, or the field's image where light does not bounce.
[[vk::binding(32, 1)]]
public Texture3D bouncedSky;

// The light each probe receives along eight by eight directions, laid out as the reach is, which a
// rough surface reflects (reflectedAt), or the field's image where light does not bounce.
[[vk::binding(39, 1)]]
public Texture3D bouncedWays;

// Each probe's faces' light at the surface its ray along the face's opposite way met, laid out as
// the indirect light is, with that ray's distance in alpha, which a pixel reads its probes' faces
// moved toward where they lie behind it (towardSurface), or the field's image where light does not
// bounce.
[[vk::binding(41, 1)]]
public Texture3D bouncedAtSurface;

// rgb: the light each of the window's pixels' points takes from the world's probes over pi, as the
// RadianceCascades module gathers a surface point (gi_surface.slang), or -1 where the depth holds
// no surface or no level of probes stands about the point, which a pixel reads in place of its
// probes' faces where gi.surface asks, or a texel of -1 where it does not. a: the point's distance
// from the eye, or -1 where the depth holds no surface.
[[vk::binding(42, 1)]]
public Texture2D surfaceGathered;

// The share of the light from all around a surface reflects by its specular lobe, the split sum's
// scale on F0 in r and bias in g, by the cosine between the normal and the eye across and the
// roughness down (SpecularShares), read through lightLinear.
[[vk::binding(40, 1)]]
public Texture2D specularShares;

// The light arriving at each of the screen's probes, irradiance, its alpha 1 where the probe holds
// it, and each probe's surface's normal and distance from the eye, a texel a probe of the tiles
// the window is cut into, as gi_screen.slang leaves them, or zeros where light does not bounce.
[[vk::binding(17, 1)]]
public Texture2D screenLight;

[[vk::binding(18, 1)]]
public Texture2D screenSurfaces;

// rgb: the glow lights' light on the window's surfaces, irradiance, a texel of the window's depth
// each, half its size, as gi_screen_glow.slang blends it over the frames. a: the texel's point's
// distance from the eye, or -1 where it lies on no surface.
[[vk::binding(33, 1)]]
public Texture2D screenGlow;

// xyz: the normal of each texel of screenGlow, a half and a half of it. w: 1 for a texel on a surface.
[[vk::binding(34, 1)]]
public Texture2D screenGlowNormal;

// rgb: the light of the glow lights far from each texel's point, irradiance, as gi_screen_glow.slang
// blends it.
[[vk::binding(35, 1)]]
public Texture2D screenGlowFar;

// The scene's distance field, its surfaces' colors and emission, and the lights
// that light them, which a reflection is traced through past the window's depth and shaded from,
// or a field of nothing where global illumination is off.
[[vk::binding(19, 1)]]
public Texture3D reflectField;

[[vk::binding(20, 1)]]
public Texture3D reflectAlbedo;

[[vk::binding(21, 1)]]
public Texture3D reflectGlow;

// The way each cell of the field's nearest face looks, which a reflection's hit takes its color
// from cells by (gi.slang's surfaceAlbedoFacing).
[[vk::binding(36, 1)]] [format("r32ui")]
public Texture3D<uint> reflectFaces;

[[vk::binding(22, 1)]]
public ConstantBuffer<GiLights> reflectLights;

// The window's depth at half its size this frame, which a reflection is traced through first.
[[vk::binding(23, 1)]]
public Texture2D reflectDepth;

// The window's scene as the frame before drew it, in linear light at half its size with its mips,
// which a reflection that meets a surface on the screen reads that surface's light from.
[[vk::binding(24, 1)]]
public Texture2D reflectHistory;

// The window's depth at half its size the frame before, beside its picture, which says whether the
// picture showed the surface a reflection met there or something in front of it.
[[vk::binding(25, 1)]]
public Texture2D reflectHistoryDepth;

// The two samplers every image of the set is read through, one blending between texels and
// levels and one reading the nearest texel, bound apart from the images, since a stage may have
// no more than sixteen samplers on Metal and the set's images alone are seventeen.
[[vk::binding(26, 1)]]
public SamplerState lightLinear;

[[vk::binding(27, 1)]]
public SamplerState lightNearest;

#if defined(RAY_QUERY)
// Where the device traces rays, the window's meshes as its ray tracing sees them, each drawn copy's
// color, emission and where its mesh's corners lie, and every mesh's corners in its own
// space, which a reflection the scene's distance field misses is traced and shaded through.
[[vk::binding(28, 1)]]
public RaytracingAccelerationStructure rayScene;

public struct RaySurface
{
    // rgb: the copy's color, linear.
    public float4 color;
    // rgb: its emission, linear.
    public float4 emission;
    // x: its mesh's first corner in rayCorners. y, z, w: its roughness's, metallic's and share of
    // light through's bits, which gi_reference.slang reads.
    public uint4 corners;
};

[[vk::binding(29, 1)]]
public StructuredBuffer<RaySurface> raySurfaces;

// Every mesh's corners in its own space, and in w each corner's color, three sRGB bytes under a bit
// that keeps the uint a whole float (GpuRayScene).
[[vk::binding(30, 1)]]
public StructuredBuffer<float4> rayCorners;
#endif

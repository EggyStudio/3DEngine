// The model pass's lights' descriptor set, the lights and the shadow maps that cut them, the
// environment map and the reflection probes, the occlusion, and where global illumination is on the
// scene's distance field, the glow lights and the split cascades' gather of each pixel. Imported by
// lights, which reads it, and passed on by modelpass to every shader that imports modelpass.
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
    // for the window's frame, which holds linear light a pass after the scene bends, and for which
    // toDisplay encodes on past 1 with no tonemap what a program's shader returns, decoded as it is
    // written. Neither for a render texture, whose light toDisplay bends and encodes, its
    // channels past the knee in z bent toward 1 on their own by the strength in w (tonemapKnee).
    public float4 output;
    // 1 in x when the view's ambient light is darkened by ambientOcclusionMap, the window's or a
    // render texture's drawn through a camera, never a probe's faces, 2 where the light gathered
    // at its pixels' points holds the occlusion already, and 1 in y when the shadowed directional
    // light is darkened by its green channel, the sun's contact shadows through the scene's
    // distance field. zw: the pixels temporal antialiasing moved the window's frame by, which a
    // pixel's place in the screen's images is taken back by (screenPlace).
    public float4 ambientOcclusion;
    // 1 in x when the view's light from all around is indirect light, the split cascades' gather
    // or the voxel store's (surfaceGathered), in every view where global illumination is on. y: 1
    // where that is the light swept through the scene field's cells instead (lightSwept). zw: the
    // view's pixels across and down where global illumination is on.
    public float4 indirect;
    // x: the switches a reading sets, 1 where every surface is drawn white, the light alone
    // (gi.albedo off), 2 where the reflection of the indirect light is left out (gi.specular off)
    // and 4 where the materials' normal maps are, the faces lit by their own normals (gi.normals
    // off), set with global illumination off as well. 8 where the surfaces' roughness is left as
    // the materials give it, and 128 where it takes the light the split cascades or the voxel
    // store gave its point. The one term of the light alone light.terms asks for, numbered as
    // termTaken lists them, in 256ths. yzw: unused.
    public float4 switches;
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
    // xyz: the frame's render origin, which every place here is against, a world point being the
    // place plus it (placeOf).
    public float4 origin;
    // x: how far from the window's eye along each axis the split cascades' store holds a point,
    // or the voxel store where it lights the window, across whose outer band its light fades to
    // the light from beyond the probes (splitHold), 0 where the view takes neither's gather. yzw:
    // the window's eye, about which the store holds its points in every view.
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

// Whether the view's pixels take the light swept through the scene field's cells (gi_sweep.slang)
// in place of the split cascades' gather. It holds the glow lights' own light with it.
public bool lightSwept() { return lighting.indirect.y > 0.0; }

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

// The scene's distance field's cascades and their cells, which reflectField is read by.
[[vk::binding(16, 1)]]
public ConstantBuffer<SceneFieldInfo> bouncedField;

// rgb: the light the point at each texel of the view's depth takes from the split cascades over
// pi, as the RadianceCascades module gathers a surface point (gi_split.slang), or -1 where the
// depth holds no surface or the store holds no light about the point, or a texel of -1 where the
// view takes no gather. Where the voxel store gives the light instead, a surface it holds no cell
// of light for has -2 (cellMissing in windowgather.slang). a: the point's distance from the eye,
// below 0 for a see-through surface, or -1 where the depth holds no surface.
[[vk::binding(42, 1)]]
public Texture2D surfaceGathered;

// r: the share of the sky the store lets through along the way each of those points
// reflects the eye's way (splitSkyAlong in gi_split.slang), 1 where the store does not hold the
// point or the view takes no gather, which the environment's reflection is weighed by.
// gba: the point's normal, each axis halved and raised by a half, which a pixel's gather is told
// to stand on its own surface by (windowGathered in windowgather.slang).
[[vk::binding(43, 1)]]
public Texture2D surfaceSkies;

// rgb: the share of the glow lights' light at each of those points that what stands between lets
// through (glowLightsShare in gi.slang), -2 where the lights send it none, or -1 where the depth
// holds no surface and where the view takes no gather. a: the point's distance from the eye, as
// above.
[[vk::binding(44, 1)]]
public Texture2D surfaceGlowShares;

// The share of the light from all around a surface reflects by its specular lobe, the split sum's
// scale on F0 in r and bias in g, by the cosine between the normal and the eye across and the
// roughness down (SpecularShares), read through lightLinear.
[[vk::binding(40, 1)]]
public Texture2D specularShares;

// The scene's distance field and the lights that light it, which the glow lights are marched to
// through, or a field of nothing where global illumination is off.
[[vk::binding(19, 1)]]
public Texture3D reflectField;

[[vk::binding(22, 1)]]
public ConstantBuffer<GiLights> reflectLights;

// The two samplers every image of the set is read through, one blending between texels and
// levels and one reading the nearest texel, bound apart from the images, so the set holds two
// samplers however many images it reads, since a stage may have no more than sixteen on Metal.
[[vk::binding(26, 1)]]
public SamplerState lightLinear;

[[vk::binding(27, 1)]]
public SamplerState lightNearest;

// What the model pass gives every shader drawn with it, imported by model.slang and by a shader a
// program assigns to a model's material:
//
//     import modelpass;
//
//     uniform float4 rimColor;
//
//     [shader("fragment")]
//     float4 fragmentMain(ModelVertexOutput input) : SV_Target
//     {
//         float4 color = baseColor(input);
//         return float4(lit(color.rgb, input), color.a) + rimColor;
//     }
//
// Uniforms a shader declares at the top level are set by name with SetShaderValue. A shader with no
// vertexMain uses the one in model.slang.
//
// Color is linear inside the pass, and a program's shader returns it sRGB-encoded. baseColor gives
// linear color, lit takes linear color and gives it encoded, ready to return, and toDisplay encodes
// a linear color a shader works out itself. A color a shader returns as it is, such as a uniform
// set from the program, is taken as already encoded, as the 2D passes take every color, in the
// window and in a render texture alike. The window's frame holds linear light past white, so what a
// program's shader returns is encoded on past 1 and decoded as it is written
// (ShaderProgram.HeldToEightBits), and the engine's own stages write their light as it is, with
// litForFrame and toFrame. One pass after the scene brings the frame under 1 with the tonemap and
// encodes it, so light is bent there once, after it is blended. A render texture holds eight bits,
// so its view bends and encodes the light here.
module modelpass;

// sRGB's transfer functions and the tonemap, which a shader importing this module reaches too.
__exported import color;
// The lights, the shadow maps, the probes and the rest of the lights' set, which a shader that
// imports this module reads too, and what reads them, which it does not see.
__exported import lightset;
__exported import modelvertex;
import lights;
import scenefield;
import gi;
import windowgather;

[[vk::binding(1, 0)]]
public Sampler2D boundTexture;

// The material's tangent-space normal map, read only when its normal scale is above 0.
[[vk::binding(2, 0)]]
public Sampler2D normalMap;

// The material's metallic-roughness map as glTF packs it, roughness in green and metallic in
// blue, multiplying its factors. White when it has none.
[[vk::binding(3, 0)]]
public Sampler2D metallicRoughnessMap;

// A color multiplying the material's emission, decoded from sRGB as it is sampled. White when it
// has none.
[[vk::binding(4, 0)]]
public Sampler2D emissiveMap;

// How much light from all around reaches into the material's creases, in red, as glTF has it.
// White when it has none.
[[vk::binding(5, 0)]]
public Sampler2D occlusionMap;

// The material's emission at this point, linear, which no light entity is needed for.
public float3 emitted(ModelVertexOutput input)
{
    return materialEmission(input) * emissiveMap.Sample(input.uv).rgb;
}

// Linear color as a program's shader returns it. The light is scaled by the view's exposure first,
// 1 for every view but a reflection probe's faces, which draw at a quarter and are scaled back as
// the capture is read. For the window's frame it is encoded on past 1, decoded again as it is
// written, and the pass after the scene bends it under 1. A render texture's eight bits take it
// bent and encoded here, and a probe's faces keep it linear.
public float3 toDisplay(float3 linear)
{
    float exposure = lighting.environment.w > 0.0 ? lighting.environment.w : 1.0;
    if (lighting.output.x > 0.0)
        return linear * exposure;
    if (lighting.output.y > 0.0)
        return linearToSrgbPastWhite(linear * exposure);
    return linearToSrgb(tonemapKnee(linear * exposure, lighting.output.z, lighting.output.w));
}

// Light as the window's frame holds it, no less than 0 and under half floats' last value, so a
// blend or a pixel's samples never meet an infinity.
float3 heldLight(float3 linear)
{
    return clamp(linear, 0.0, 60000.0);
}

// Linear color as the engine's own stages write it, as it is into the window's frame, and what
// toDisplay gives in any other view.
public float3 toFrame(float3 linear)
{
    return lighting.output.y > 0.0 ? heldLight(linear) : toDisplay(linear);
}

// The material's factors at this point, which its instance carried through the vertex stage.
public float4 materialColor(ModelVertexOutput input) { return input.color; }
public float materialMetallic(ModelVertexOutput input) { return input.factors.x; }
public float materialRoughness(ModelVertexOutput input) { return input.factors.y; }
public float materialNormalScale(ModelVertexOutput input) { return input.factors.z; }
public float materialOcclusionStrength(ModelVertexOutput input) { return input.factors.w; }
public float3 materialEmission(ModelVertexOutput input) { return input.emission.xyz; }

// Where a fragment's pixel lies in the screen's images, its occlusion and the light gathered at its
// point, which are worked out through the camera without temporal antialiasing's move, so the move
// is taken back out of the pixel's place, and each reads the point the pixel shows.
public float2 screenPlace(ModelVertexOutput input)
{
    return input.position.xy - lighting.ambientOcclusion.zw;
}

// The light the module's gather took at the point of the view's depth a fragment's pixel shows
// (gi_split.slang, gi_voxel_light.slang), its own surface's at an edge (windowGathered in
// windowgather.slang), or -1 where it took none, and in sky the store's share of the sky along
// the way that point reflects the eye's.
public float3 surfaceGatheredAt(ModelVertexOutput input, out float sky) { return windowGathered(input, screenPlace(input), sky); }

// The light of the nearest texel around a fragment's pixel the gather took any at, or -1 where it
// took none around it either, below that where a surface there has no cell of light
// (windowGatheredNear in windowgather.slang), and in sky the store's share of the sky along the
// way that texel's point reflects the eye's.
public float3 surfaceGatheredNear(ModelVertexOutput input, out float sky) { return windowGatheredNear(screenPlace(input), sky); }

// The share of the light from all around that reaches the pixel a fragment is at, 1 where the view
// has no occlusion. The map is half the window's size, so a pixel reads it at half its position.
public float screenOcclusion(ModelVertexOutput input)
{
    if (lighting.ambientOcclusion.x <= 0.0)
        return 1.0;
    uint width, height;
    ambientOcclusionMap.GetDimensions(width, height);
    return ambientOcclusionMap.SampleLevel(lightLinear, screenPlace(input) * 0.5 / float2(width, height), 0).r;
}

// The share of the sun's light its contact shadows through the scene's distance field let reach
// the pixel a fragment is at, 1 where the view has none. Where they are kept past the shadow map's
// reach alone, ambientOcclusion.y 2, they reach a point as little as the map holds it.
public float sunContact(ModelVertexOutput input, float held = 0.0)
{
    if (lighting.ambientOcclusion.y <= 0.0)
        return 1.0;
    uint width, height;
    ambientOcclusionMap.GetDimensions(width, height);
    float contact = ambientOcclusionMap.SampleLevel(lightLinear, screenPlace(input) * 0.5 / float2(width, height), 0).g;
    return lighting.ambientOcclusion.y > 1.5 ? lerp(contact, 1.0, held) : contact;
}

// The material's color times its texture at this point, in linear color. The texture is bound
// through a view that decodes it from sRGB as it is sampled, so filtering blends linear values.
// A masked material's alpha is read two levels finer than its color, over CutStep of the steps its
// texture coordinate takes from a pixel to the next, which leaves nothing to how a device rounds a
// level bias. The smaller levels blur the alpha toward its mean, by which a far pattern is cut in
// blots where the mean lies over the cutoff and is left out whole where it lies under it. Every
// pass that cuts a surface out calls this, so each cuts it alike.
public float4 baseColor(ModelVertexOutput input)
{
    float4 texel = boundTexture.Sample(input.uv);
    float2 across = CutStep * ddx(input.uv), down = CutStep * ddy(input.uv);
    if (cutByAlpha(input))
        texel.a = boundTexture.SampleGrad(input.uv, across, down).a;
    return materialColor(input) * texel;
}

// The part of a pixel's step across the texture a masked material's alpha is read over, a half for
// each level finer than its color.
static const float CutStep = 0.25;

// The same times the mesh's color at this point.
public float4 baseColor(ModelStreamsOutput input)
{
    return baseColor(input.base) * input.vertexColor;
}

// Set by the pipeline of a batch whose material cuts nothing out, which folds alphaTested's discard
// away, since a stage that can discard keeps the GPU's early depth test off, so every fragment
// behind a wall is lit before the depth test throws it away.
[vk::constant_id(0)]
public const bool solidMaterial = false;

// Set by a pipeline that draws faces' backs, a double-sided material's, a pass that culls nothing
// and an outline drawn from inside, and by the one that draws the front faces of a double-sided
// surface apart from its backs, where surfaceNormal turns a normal facing away from the eye toward
// it. True unless set, so a pass that sets nothing turns it.
[vk::constant_id(1)]
public const bool drawsBacks = true;

// Set by the pipeline of a masked material's batch in a frame of several samples a pixel, which
// takes the alpha the fragment gives as the share of the pixel's samples it covers, so a cutout's
// edge falls between samples rather than whole pixels.
[vk::constant_id(2)]
public const bool alphaCoverage = false;

// Set by the pipeline of a surface the view's depth leaves out or holds in part, one that casts no
// shadow or is seen through, whose pixels take none of what the gather found at the depth's points,
// which lie on what stands behind it.
[vk::constant_id(3)]
public const bool offDepth = false;

// Set by the pipeline of see-through copies that each stand twice in the instances, one that draws
// the side of the mesh facing away from the eye and one after it that draws the side facing it,
// where the emission's w says which side an instance keeps, above 0 the front faces and below 0
// the back ones, in place of the alpha mode, which blends.
[vk::constant_id(4)]
public const bool sideByInstance = false;

// Drops a fragment of the side its instance leaves to the copy's other one.
public void keepSide(ModelVertexOutput input, bool front)
{
    if (sideByInstance && front != input.emission.w > 0.0)
        discard;
}

// The roughness of a surface whose normal turns across the pixel as its screen derivatives say,
// GGX's alpha squared widened by the normal's spread over the pixel, 0.15 of the derivatives'
// squared length doubled and no more than 0.2, so a highlight on a far curve or a fine normal map,
// which falls between pixels, spreads over the ways the pixel holds rather than lighting one pixel
// and passing the next as the camera moves. A highlight wider than a pixel keeps its roughness,
// the normal turning little across one. Every reflection the surface makes reads the roughness so
// widened, the lights', the environment's and the indirect light's.
float widenedRoughness(float roughness, float3 n)
{
    float3 across = ddx(n), down = ddy(n);
    float spread = min(2.0 * 0.15 * (dot(across, across) + dot(down, down)), 0.2);
    float alpha = roughness * roughness;
    return sqrt(sqrt(saturate(alpha * alpha + spread)));
}

// Whether the material cuts the surface out where its alpha is below a cutoff.
public bool cutByAlpha(ModelVertexOutput input) { return !solidMaterial && !sideByInstance && input.emission.w > 0.0; }

// The color as the material's alpha mode means it. Alpha is ignored for an opaque material, cut
// out below the cutoff for a masked one and solid above it, and kept for a blended one, whose
// clear parts are cut out so they leave the depth buffer alone. The mode rides in the
// instance's emission w. Where the pipeline takes the alpha as the samples covered, a masked
// material's alpha is instead sharpened about the cutoff to the width of a pixel, by how fast it
// changes across the screen, so the samples cut the edge where it crosses the cutoff, and a far
// surface whose alpha the texture's smaller levels have blurred toward the cutoff covers the
// share of its pixels that its holes leave.
public float4 alphaTested(float4 color, ModelVertexOutput input)
{
    if (solidMaterial)
        return float4(color.rgb, 1.0);
    float spread = alphaCoverage ? fwidth(color.a) : 0.0;
    float cutoff = sideByInstance ? 0.0 : input.emission.w;
    if (cutoff < 0.0)
        return float4(color.rgb, 1.0);
    if (cutoff > 0.0)
    {
        if (alphaCoverage)
            return float4(color.rgb, saturate((color.a - cutoff) / max(spread, 1e-4) + 0.5));
        if (color.a < cutoff)
            discard;
        return float4(color.rgb, 1.0);
    }
    if (color.a <= 0.0)
        discard;
    return color;
}

// The surface's normal at this point, bent by the normal map when the material has one. The map's
// tangent frame is worked out per pixel from how the position and texture coordinates change
// across the screen (Christian Schüler's cotangent frame), so a mesh needs no tangents. Up in the
// map is toward the top of the image, which is falling v.
public float3 surfaceNormal(ModelVertexOutput input)
{
    float3 n = normalize(input.normal);
    // The back of a double-sided face is lit as its front, by the normal turned toward the viewer,
    // as glTF has it, where drawsBacks alone. A single-sided face's back is never
    // drawn, so a normal there is left as it was given, as a shader's sample of the light a face
    // turned up takes keeps its normal above the eye's height.
    if (drawsBacks && dot(n, input.toEye) < 0.0)
        n = -n;
    // Left out for a reading of the faces against a reference that takes their own normals
    // (gi.normals off).
    float strength = materialNormalScale(input);
    if (strength <= 0.0 || (uint(lighting.switches.x + 0.5) & 4u) != 0u)
        return n;

    float3 dp1 = worldAcross(input);
    float3 dp2 = worldDown(input);
    float2 duv1 = ddx(input.uv);
    float2 duv2 = ddy(input.uv);
    float3 dp2perp = cross(dp2, n);
    float3 dp1perp = cross(n, dp1);
    // The frame over the determinant's sign rather than its size, which the scale below takes
    // out, since a projection that mirrors the screen flips it.
    float flip = dot(dp1, dp2perp) < 0.0 ? -1.0 : 1.0;
    float3 t = (dp2perp * duv1.x + dp1perp * duv2.x) * flip;
    float3 b = -(dp2perp * duv1.y + dp1perp * duv2.y) * flip;
    float scale = max(dot(t, t), dot(b, b));
    if (scale <= 1e-20)
        return n;

    float3 sampled = normalMap.Sample(input.uv).xyz;
    float3 mapped = sampled * 2.0 - 1.0;
    // A map of two channels, as BC5 holds a normal map's x and y, samples its blue as 0, which no
    // map of three has, a normal leaving the surface having its blue past a half, so its z is
    // worked out from x and y, where read as it is it would turn the normal into the surface.
    if (sampled.z == 0.0)
        mapped.z = sqrt(saturate(1.0 - dot(mapped.xy, mapped.xy)));
    mapped.xy *= strength;
    float s = rsqrt(scale);
    return normalize(t * s * mapped.x + b * s * mapped.y + n * mapped.z);
}

// A color as it is, given sRGB-encoded with no tonemap to bend it, or linear for a probe's faces,
// as raylib's default shader draws a model, its texture times its color, so a color near white in
// a render texture is not bent by the curve the lit colors take there.
public float3 unlit(float3 albedo)
{
    if (lighting.output.x > 0.0)
        return albedo;
    return lighting.output.y > 0.0 ? linearToSrgbPastWhite(albedo) : linearToSrgb(albedo);
}

// The light a surface sends toward the eye at a point, linear, in two shares, what it scatters
// diffusely, which subsurface scattering spreads under a surface, and what it reflects, which
// stays where it is. Neither holds the material's emission.
// Whether the light's term numbered k is drawn, every one where none is asked for (only of 0) and
// the one asked for alone otherwise, which light.terms reads a pixel's light by in turn: 1 the
// indirect light the pixels gather, 2 the glow lights', 3 the reflection of a mirror's
// plane, 4 and 5 a reflection probe's capture scattered and reflected, 6 and 7 the environment's, 8
// and 9 the ambient lights', 10 a directional light's share of the ground's light past the store's
// reach, 11 and 12 each light's own scattered and reflected, 13 what the surface itself gives off,
// 14 the reflection of the scene around, which the gathered light stands in for.
// A number past those draws none, which reads what lies over the surface, a fog's light among it.
public float termTaken(uint only, uint k)
{
    return only == 0u || only == k ? 1.0 : 0.0;
}

public struct LitLight
{
    public float3 diffuse;
    public float3 specular;
}

// Whether this fragment is a helper lane, one the GPU runs beside a quad's drawn pixels for their
// derivatives alone, which shows no pixel. Read by the fragment stage's own built-in, which needs
// no device feature, where HLSL's IsHelperLane needs the device's demote to helper. A discard in
// the pass ends the fragment (OpKill), so no fragment it drops reads the built-in.
bool helperLane()
{
    return spirv_asm { result:$$bool = OpLoad builtin(HelperInvocation:bool); };
}

// A linear color lit at this point by each light reflected by the material's metallic-roughness
// model, the shadowed light cut by its shadow map and the light from all around darkened by its
// occlusion map, with indirect light where global illumination is on, in its two shares. A caller
// that reads the shadowed light's map itself, as one stepping the shadow along a grid of its own,
// hands the share it read as `shadow` and how much of its point the counted cascades hold as
// `shadowHeld` (lightReaching), which stand for the read at the point, so the map is read once,
// where stepping it would read it three times a pixel, at the point here, at the point again to
// take that share out, and at the step. A negative `shadow` has it read here.
public LitLight litLight(float3 albedo, ModelVertexOutput input, float shadow = -1.0, float shadowHeld = 0.0)
{
    LitLight light;
    light.diffuse = float3(0.0);
    light.specular = float3(0.0);
    // Every surface white, and the reflection of the indirect light left out, for debugging
    // (gi.albedo and specular).
    uint switches = uint(lighting.switches.x + 0.5);
    // One term of the light alone, numbered as termTaken lists them, where light.terms asks for it.
    uint only = switches >> 8;
    if ((switches & 1u) != 0u)
        albedo = float3(1.0);
    float reflects = (switches & 2u) != 0u ? 0.0 : 1.0;
    float3 n = surfaceNormal(input);
    int probe = probeAtPlaced(input.place);
    bool environment = lighting.environment.z > 0.0 || probe >= 0;

    float4 packed = metallicRoughnessMap.Sample(input.uv);
    float metallic = saturate(materialMetallic(input) * packed.b);
    float roughness = clamp(materialRoughness(input) * packed.g, 0.045, 1.0);
    if ((switches & 8u) == 0u)
        roughness = widenedRoughness(roughness, n);
    // Occlusion darkens the light from all around, which reaches into a crease less, and leaves
    // the direct light, which the shadow map takes care of.
    float creases = lerp(1.0, occlusionMap.Sample(input.uv).r, saturate(materialOcclusionStrength(input)));
    float occlusion = creases * screenOcclusion(input);
    float alpha = roughness * roughness;
    float3 f0 = lerp(float3(0.04), albedo, metallic);
    float3 diffuseColor = albedo * (1.0 - metallic);

    float3 v = normalize(input.toEye);
    float nv = max(dot(n, v), 1e-4);

    // The indirect light where global illumination is on, the light the split cascades' gather
    // took at the pixel's point of the depth, which stands in for the diffuse share of the light
    // from all around, the environment's, a probe's and the ambient lights', its rays having met
    // that light where they met nothing. Where the gather took none there, the nearest texel's
    // around that took any, and none past them, so past the store's reach the pixel takes the
    // light from beyond the probes alone. A surface the voxel store holds no cell of light for
    // takes the light of the points near it that face its way, and none where there are none.
    // While the store waits for the field the view takes no gather, the light from beyond the
    // probes lighting it alone.
    float3 bouncedHere = float3(-1.0);
    // The share of the sky the store lets through along the way the point the gather read
    // reflects the eye's, 1 where the pixel takes no gather.
    float skyAlong = 1.0;
    bool gathers = (switches & 128u) != 0u && (lightSwept() || lighting.split.x > 0.0);
    if (Bouncing && gathers)
    {
        float sky;
        float3 world = surfaceGatheredAt(input, sky);
        if (world.x < 0.0 && !cellMissing(world))
            world = surfaceGatheredNear(input, sky);
        if (cellMissing(world))
            world = windowGatheredAbout(input, screenPlace(input), max(fieldCell(bouncedField, input.place), 1e-6), sky);
        if (world.x >= 0.0)
        {
            bouncedHere = world;
            skyAlong = sky;
        }
    }
    bool bounces = bouncedHere.x >= 0.0;
    // Across the outer eighth of the box the store holds, the indirect light fades to the
    // light from beyond the probes, which past it takes its place whole (splitHold). Where global
    // illumination is on that light is a sky over a ground (distantAround), the environment's and
    // the ambient lights' light from above and the ground's under it, which the directional lights
    // add their share of. The light swept through the field's cells has no such end.
    bool distant = Bouncing && lighting.indirect.x > 0.0;
    float held = !bounces ? 0.0 : lightSwept() ? 1.0 : splitHold(input.place - lighting.split.yzw, lighting.split.x);
    // A surface cut out by its alpha, as leaves painted on cards are, takes the gathered light
    // without the screen's occlusion, since the gather's rays have met the cards around it already
    // and the light they shut out would be taken away twice. Nor does any surface where the
    // gather has darkened its bounced light by it and left the lamps' own as it is.
    bool darkened = cutByAlpha(input) || lighting.ambientOcclusion.x > 1.5;
    if (bounces)
        light.diffuse += termTaken(only, 1u) * (darkened ? creases : occlusion) * diffuseColor * bouncedHere * held;
    // The glow lights' light straight to the surface, worked out at the pixel in closed form and
    // weighed by the share the gather found let through at the depth's points around it
    // (glowGathered), or where none of them lies on the pixel's surface, as at an edge and on a
    // thin part, at the points within a cell of the field of it (glowGatheredNear). A pixel whose
    // points the lights send none takes none and asks no light. Where no point stands so near, and
    // on a surface the depth does not hold, the pixel marches to each light it keeps once instead
    // (glowLights). The build for a frame with no glow lights leaves
    // it out (Glowing in lights). A helper lane marches to none (helperLane), since a wave runs
    // until its longest march ends, so a helper's marches cost its drawn lanes, and nothing after
    // the sum takes a derivative of it. The swept light holds the glow lights' with it, so a
    // pixel that took it takes none here.
    float3 glowLit = float3(0.0);
    if (Glowing && lighting.indirect.x > 0.0 && !(bounces && lightSwept()))
    {
        float4 share = float4(0.0);
        if (!offDepth)
        {
            share = glowGathered(input, screenPlace(input));
            if (share.w == 0.0)
                share = glowGatheredNear(input, screenPlace(input), max(fieldCell(bouncedField, input.place), 1e-6));
        }
        if (share.w > 0.0)
            glowLit = share.rgb * glowLightsUnhiddenPlaced(input.place, n);
        else if (share.w == 0.0 && !helperLane())
            glowLit = glowLightsPlaced(input.place, n, false);
        light.diffuse += termTaken(only, 2u) * diffuseColor * glowLit;
    }

    float3 specularShare = ambientReflected(f0, roughness, nv);
    // A surface lying in the plane a program set mirrors the scene drawn from the camera mirrored in
    // it (mirrored), over the probe's and the environment's reflection as far as it holds and the
    // surface is glossy, with or without global illumination.
    float4 plane = mirroredPlaced(input.position, input.place, n, roughness);
    float gloss = plane.a * (1.0 - smoothstep(0.25, 0.5, roughness));
    light.specular += termTaken(only, 3u) * reflects * occlusion * plane.rgb * gloss * specularShare;
    float3 mirror = reflect(-v, n);

    // The environment, as an ambient light that differs by direction. The mirror direction is
    // looked up at the mip prefiltered for this roughness and weighted as the split sum's table
    // weights an ambient light's reflection, and the diffuse share scatters the irradiance the
    // harmonics hold.
    // Inside a probe's box the probe's capture stands in for the environment.
    if (probe >= 0)
    {
        float lastMip = lighting.probes[probe].halfSizeAndMip.w;
        float3 reflected = probeSample(probe, boxProjectedPlaced(probe, input.place, reflect(-v, n)), roughness * lastMip);
        float3 around = probeIrradiance(probe, n) * (1.0 - held);
        float strength = lighting.probes[probe].centerAndIntensity.w * occlusion;
        light.diffuse += termTaken(only, 4u) * strength * diffuseColor * around;
        light.specular += termTaken(only, 5u) * reflects * strength * reflected * specularShare * (1.0 - gloss);
    }
    else if (environment)
    {
        float3 around = (distant ? distantAround(environmentIrradiance(float3(0.0, 1.0, 0.0)), n, diffuseColor) : environmentIrradiance(n)) * (1.0 - held);
        // The map's light times the share and tint the program set for the scene, which the sky
        // drawn from the same map does not take.
        float3 strength = lighting.environment.x * lighting.environmentLight.rgb * occlusion;
        light.diffuse += termTaken(only, 6u) * strength * diffuseColor * around;
        // Its reflection, the environment's alone where global illumination is on as well, since
        // the model pass reads no light the split cascades hold along the mirror way, weighed by
        // the share of the sky the store lets through along that way where the pixel takes the
        // gather, so a room sealed from the sky reflects none of it. The share goes to the whole
        // of the sky across the store's outer eighth as the gather's light goes to the light from
        // beyond the probes, so a floor reflects the same sky on both sides of the store's end.
        float lastMip = lighting.environment.y;
        float3 reflected = environmentMap.SampleLevel(lightLinear, mirror, roughness * lastMip).rgb;
        light.specular += termTaken(only, 7u) * reflects * strength * reflected * specularShare * (1.0 - gloss) * lerp(1.0, skyAlong, held);
    }

    // The part of the gathered light the ambient lights' own reflection stands for.
    float3 ambient = float3(0.0);
    for (int i = 0; i < min(lighting.count, 16); i++)
    {
        Light lamp = lighting.lights[i];
        float3 arrived = arrivingPlaced(lamp, input.place, n);
        if (int(lamp.positionAndKind.w) == Ambient)
        {
            // Its reflection as far as the indirect light reaching the surface, the probes' where
            // they hold it, holds this light's own, so a floor under a roof reflects as little of
            // it as the roof lets reach it, where taken whole a floor under a solid slab takes more
            // from the reflection alone than the light that reaches it in all. Held against the
            // light the face takes in the open instead, the sky above it and below it a ground of
            // its own color, a dark face turned down takes more than that from the floor under the
            // slab and reflects this light whole, and the slab's underside reads far brighter than
            // the light that reaches it.
            float3 inOpen = distant ? distantAround(arrived, n, diffuseColor) : arrived;
            float reaches = bounces ? lerp(1.0, saturate(luminance(bouncedHere) / max(luminance(arrived), 1e-5)), held) : 1.0;
            light.diffuse += termTaken(only, 8u) * inOpen * occlusion * diffuseColor * (1.0 - held);
            light.specular += termTaken(only, 9u) * reflects * arrived * occlusion * specularShare * (1.0 - gloss) * reaches;
            ambient += arrived * reaches;
            continue;
        }

        // A directional light's share of the ground's light past the store's reach, the shadowed
        // one's read where the ground the face looks at lies (groundReached), and none for a face
        // that sees no ground, so a floor takes no second read of the map.
        if (distant && held < 1.0 && n.y < 1.0 && int(lamp.positionAndKind.w) == Directional)
        {
            float reached = i == lighting.shadowLight ? groundReachedPlaced(input.place, n) : 1.0;
            light.diffuse += termTaken(only, 10u) * distantSun(lamp, n, diffuseColor, reached) * occlusion * diffuseColor * (1.0 - held);
        }

        if (i == lighting.shadowLight)
        {
            float held = shadowHeld;
            if (shadow >= 0.0)
                arrived *= shadow;
            else
                arrived *= lightReachingPlaced(input.place, normalize(input.normal), held);
            arrived *= sunContact(input, held);
        }
        else if (lamp.cone.z > 0.0 && int(lamp.positionAndKind.w) == Spot)
            arrived *= spotLightReachingPlaced(input.place, normalize(input.normal), lamp.positionAndKind.xyz, int(lamp.cone.z) - 1);
        else if (lamp.cone.z > 0.0)
            arrived *= pointLightReachingPlaced(input.place, normalize(input.normal), lamp.positionAndKind.xyz, int(lamp.cone.z) - 1);
        float3 l = -fromLightPlaced(lamp, input.place);
        float3 fresnel;
        float3 specular = specularReflected(n, v, l, f0, alpha, fresnel);
        // What the surface reflects at its face is not there to scatter diffusely.
        light.diffuse += termTaken(only, 11u) * arrived * diffuseColor * (1.0 - fresnel);
        light.specular += termTaken(only, 12u) * arrived * specular;
    }

    // The scene a surface reflects outside a probe's box, as far as its mirror way meets the
    // scene and not the sky. No ray goes along that way, so the light gathered at the pixel, the
    // lamps' with it, stands for the light along it, less the part the ambient lights' reflection
    // stands for. The gathered light is a mean over every way, and `stands` is how far that mean
    // holds for the mirror way. A smooth pane reflects one way alone, which a lamp beside it
    // seldom lies on, and takes little of it. A rough surface reflects a wider mean and takes up
    // to half, since under an open sky the gathered light holds the sky's, which a mirror way
    // that meets the scene does not. A metal takes all of it at any roughness, since it scatters
    // no light and is black without it. Light read along the mirror way itself takes the place of
    // `along` with `stands` at 1.
    if (Bouncing && probe < 0)
    {
        float3 along = max((darkened ? creases : occlusion) * (max(bouncedHere, 0.0) * held + glowLit) - occlusion * ambient * held, 0.0);
        float stands = lerp(0.5 * roughness, 1.0, metallic);
        float meets = lerp(1.0, 1.0 - skyAlong, held);
        light.specular += termTaken(only, 14u) * reflects * meets * stands * along * specularShare * (1.0 - gloss);
    }
    return light;
}

// Whether a point is drawn unlit, as raylib draws a model before a program makes a light, with no
// light, no environment, no probe and no global illumination.
public bool drawnUnlit(ModelVertexOutput input)
{
    return lighting.count == 0 && lighting.environment.z <= 0.0 && lighting.indirect.x <= 0.0 && probeAtPlaced(input.place) < 0;
}

// The light a surface of a linear color sends the eye at this point, linear, its two shares of
// light with the material's emission.
float3 lightSent(float3 albedo, ModelVertexOutput input)
{
    LitLight light = litLight(albedo, input);
    return light.diffuse + light.specular + emitted(input) * termTaken(uint(lighting.switches.x + 0.5) >> 8, 13u);
}

// A linear color lit at this point, given sRGB-encoded for a program's shader to return, its two
// shares of light with the material's emission, through the tonemap and the encoding. With no light
// and no environment it is the color unlit, as raylib draws a model before a program makes a light,
// with the material's emission added.
public float3 lit(float3 albedo, ModelVertexOutput input)
{
    if (drawnUnlit(input))
        return unlit(albedo + emitted(input));
    return toDisplay(lightSent(albedo, input));
}

// What lit gives, as the engine's own stages write it, the light as it is into the window's frame.
public float3 litForFrame(float3 albedo, ModelVertexOutput input)
{
    if (drawnUnlit(input))
    {
        float3 color = albedo + emitted(input);
        return lighting.output.y > 0.0 ? heldLight(color) : unlit(color);
    }
    return toFrame(lightSent(albedo, input));
}

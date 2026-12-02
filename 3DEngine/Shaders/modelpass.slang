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
// Color is linear inside the pass and sRGB-encoded where it leaves it. baseColor gives linear
// color, lit takes linear color and gives it encoded, ready to return, and toDisplay encodes a
// linear color a shader works out itself. A color a shader returns as it is, such as a uniform
// set from the program, is taken as already encoded, as the 2D passes take every color, in the
// window and in a render texture alike. The window's frame holds light past white, encoded on past
// 1, and one pass after the scene brings it under 1 with the tonemap, so light is bent there once,
// after it is blended. A render texture holds eight bits, so its view bends the light here.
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

// Linear color as the view stores it. The light is scaled by the view's exposure first, 1 for
// every view but a reflection probe's faces, which draw at a quarter and are scaled back as the
// capture is read. The window's frame takes it encoded on past 1, the pass after the scene
// bending it under 1; a render texture's eight bits take it bent and encoded here; and a probe's
// faces keep it linear.
public float3 toDisplay(float3 linear)
{
    float exposure = lighting.environment.w > 0.0 ? lighting.environment.w : 1.0;
    if (lighting.output.x > 0.0)
        return linear * exposure;
    if (lighting.output.y > 0.0)
        return linearToSrgbPastWhite(linear * exposure);
    return linearToSrgb(tonemapKnee(linear * exposure, lighting.output.z, lighting.output.w));
}

// The material's factors at this point, which its instance carried through the vertex stage.
public float4 materialColor(ModelVertexOutput input) { return input.color; }
public float materialMetallic(ModelVertexOutput input) { return input.factors.x; }
public float materialRoughness(ModelVertexOutput input) { return input.factors.y; }
public float materialNormalScale(ModelVertexOutput input) { return input.factors.z; }
public float materialOcclusionStrength(ModelVertexOutput input) { return input.factors.w; }
public float3 materialEmission(ModelVertexOutput input) { return input.emission.xyz; }

// Where a fragment's pixel lies in the screen's images, its occlusion, its probes and their glow,
// which are worked out through the camera without temporal antialiasing's move, so the move is
// taken back out of the pixel's place, and each reads the point the pixel shows.
public float2 screenPlace(ModelVertexOutput input)
{
    return input.position.xy - lighting.ambientOcclusion.zw;
}

// The light the module's gather took at the point of the view's depth a fragment's pixel shows
// (gi_surface.slang, gi_split.slang), its own surface's at an edge (windowGathered in
// windowgather.slang), or -1 where it took none.
public float3 surfaceGatheredAt(ModelVertexOutput input) { return windowGathered(input, screenPlace(input)); }

// The light of the nearest texel around a fragment's pixel the gather took any at, or -1 where it
// took none around it either (windowGatheredNear in windowgather.slang).
public float3 surfaceGatheredNear(ModelVertexOutput input) { return windowGatheredNear(screenPlace(input)); }

// The four screen probes around the pixel a fragment is at, as screenProbesHere finds them, where
// each is, how much each counts for indirect light, 0 for one that holds no light or stands
// on no surface like the pixel's; how much for the glow lights, the same but for the light, since
// every probe on a surface holds them; and how much by how near it is alone, 0 for one on no surface.
public struct ScreenProbesHere
{
    public int2 at[4];
    public float bounced[4];
    public float glow[4];
    public float near[4];
};

// Each probe weighed by how near it is, how alike its normal is to the fragment's, and how near its
// distance from the eye is to the distance the fragment's own plane lies at under the probe's tile
// middle, found from how the fragment's point moves from pixel to pixel, so a floor seen at a slant
// takes the probes up and down its slope as well as those beside it. Found once for both the light
// that bounced and the glow lights.
public ScreenProbesHere screenProbesHere(ModelVertexOutput input, float3 n)
{
    ScreenProbesHere probes;
    [unroll]
    for (int none = 0; none < 4; none++)
    {
        probes.at[none] = int2(0);
        probes.bounced[none] = 0.0;
        probes.glow[none] = 0.0;
        probes.near[none] = 0.0;
    }
    // A view with no screen probes, whose tile is no size, has none around any pixel.
    if (lighting.screen.y <= 0.0)
        return probes;
    uint across, down;
    screenLight.GetDimensions(across, down);
    float2 place = screenPlace(input);
    float2 g = place / lighting.screen.x - 0.5;
    int2 base = int2(floor(g));
    float2 f = g - float2(base);
    float distance = length(input.toEye);
    float3 acrossOne = worldAcross(input), downOne = worldDown(input);
    [unroll]
    for (int corner = 0; corner < 4; corner++)
    {
        int2 offset = int2(corner & 1, corner >> 1);
        probes.at[corner] = clamp(base + offset, int2(0), int2(int(across) - 1, int(down) - 1));
        float4 surface = screenSurfaces.Load(int3(probes.at[corner], 0));
        if (surface.w < 0.0)
            continue;
        float2 lerps = lerp(1.0 - f, f, float2(offset));
        probes.near[corner] = lerps.x * lerps.y;
        float2 toProbe = (float2(probes.at[corner]) + 0.5) * lighting.screen.x - place;
        float expected = length(input.toEye - acrossOne * toProbe.x - downOne * toProbe.y);
        probes.glow[corner] = probes.near[corner] * pow(saturate(dot(n, surface.xyz)), 8.0)
                            * exp(-abs(surface.w - expected) / (0.02 * distance + 0.05));
        probes.bounced[corner] = screenLight.Load(int3(probes.at[corner], 0)).a < 0.5 ? 0.0 : probes.glow[corner];
    }
    return probes;
}

// How much of a pixel's four screen probes stand on a surface like its own, their weights summed,
// from none to the whole of their nearness.
public float screenMatched(ScreenProbesHere probes)
{
    return probes.bounced[0] + probes.bounced[1] + probes.bounced[2] + probes.bounced[3];
}

// The indirect light reaching the pixel a fragment is at, irradiance over pi, blended between the
// four screen probes around it that stand on a surface like its own. Or -1 where none does.
public float3 screenBounced(ScreenProbesHere probes)
{
    float4 sum = float4(0.0);
    [unroll]
    for (int corner = 0; corner < 4; corner++)
        if (probes.bounced[corner] > 0.0)
            sum += float4(screenLight.Load(int3(probes.at[corner], 0)).rgb, 1.0) * probes.bounced[corner];
    return sum.w > 1e-3 ? sum.rgb / sum.w / 3.14159265 : float3(-1.0);
}

// How alike a screen texel's surface is to the fragment's, by its normal and by how near its
// distance from the eye is to the distance the fragment's own plane lies at under the texel's
// middle, as screenProbesHere weighs the probes, or -1 for a texel on no surface or with no light.
float screenTexelLike(ModelVertexOutput input, float3 n, int2 at, float2 place, float3 acrossOne, float3 downOne)
{
    float4 surface = screenSurfaces.Load(int3(at, 0));
    if (surface.w < 0.0 || screenLight.Load(int3(at, 0)).a < 0.5)
        return -1.0;
    float2 toTexel = (float2(at) + 0.5) * lighting.screen.x - place;
    float expected = length(input.toEye - acrossOne * toTexel.x - downOne * toTexel.y);
    return pow(saturate(dot(n, surface.xyz)), 8.0)
         * exp(-abs(surface.w - expected) / (0.02 * length(input.toEye) + 0.05));
}

// The indirect light of the gather by pixel's texel nearest the pixel a fragment is at that stands
// on a surface like its own for at least a quarter, irradiance over pi, the texel under the pixel
// first and then the eight around it, or -1 where none does. A pixel at a surface's edge whose own
// texel shows the surface behind, as where a pixel's samples cover the edge but its middle does
// not, reads the texel beside it on its own surface.
public float3 screenNearest(ModelVertexOutput input, float3 n)
{
    uint across, down;
    screenLight.GetDimensions(across, down);
    float2 place = screenPlace(input);
    int2 under = clamp(int2(floor(place / lighting.screen.x)), int2(0), int2(int(across) - 1, int(down) - 1));
    float3 acrossOne = worldAcross(input), downOne = worldDown(input);
    if (screenTexelLike(input, n, under, place, acrossOne, downOne) >= 0.25)
        return screenLight.Load(int3(under, 0)).rgb / 3.14159265;
    float nearest = 1e9;
    int2 found = int2(-1);
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            int2 at = under + int2(x, y);
            if ((x == 0 && y == 0) || any(at < int2(0)) || at.x >= int(across) || at.y >= int(down))
                continue;
            float2 toTexel = (float2(at) + 0.5) * lighting.screen.x - place;
            float far = dot(toTexel, toTexel);
            if (far < nearest && screenTexelLike(input, n, at, place, acrossOne, downOne) >= 0.25)
            {
                nearest = far;
                found = at;
            }
        }
    return found.x >= 0 ? screenLight.Load(int3(found, 0)).rgb / 3.14159265 : float3(-1.0);
}

// The light the glow lights send a pixel straight, irradiance over pi, as gi_screen_glow.slang left
// it on the two by two texels of the window's depth around the pixel, the share each texel takes of
// the rough light of the glow light that gives it the most of it near it (glowLightRough,
// glowLightNear), worked out here at the pixel with the pixel's own normal, and the other lights'
// light as it is. Each texel weighed by how near it is, how alike its normal is to the fragment's,
// and how near its point's distance from the eye is to the distance the fragment's own plane lies
// at there, found from how the fragment's point moves from pixel to pixel, as screenProbesHere
// weighs the probes. Weighed by the distance alone, the floor's texels at a lamp's foot, as far
// from the eye as the lamp's face, lend the face the floor's light. A pixel whose like texels no
// probe around holds, as a sliver of floor seen between two lamps, marches to the lights' middles
// itself, and one where the screen's probes are not read to their faces' halves, as a probe does
// (glowLights), since marched to the halves the slivers above the near lamps hold up the groups of
// pixels they run in. A pixel no texel around holds a point like its own, as along a thin mesh the
// half-sized depth misses, takes the texels around on any surface by how near each is rather than
// marching from those few pixels, as from a pixel at an edge no probe around holds, since each
// group of pixels the GPU runs together waits on its slowest.
public float3 glowLightsHere(ModelVertexOutput input, float3 n, bool screen)
{
    int count = min(int(reflectLights.glowCounts.x), MostGlowLights);
    if (count == 0)
        return float3(0.0);
    if (screen)
    {
        uint width, height;
        screenGlow.GetDimensions(width, height);
        float2 place = screenPlace(input);
        float texelPixels = lighting.screenGlow.x > 0.0 ? lighting.screenGlow.x : 2.0;
        float2 g = place / texelPixels - 0.5;
        int2 base = int2(floor(g));
        float2 f = g - float2(base);
        float distance = length(input.toEye);
        float3 acrossOne = worldAcross(input), downOne = worldDown(input);
        float3 facing = normalize(input.normal);
        float margin = max(fieldCell(bouncedField, input.place), 0.0) * 0.5;
        float3 alike = float3(0.0), anywhere = float3(0.0);
        float alikeWeight = 0.0, anywhereWeight = 0.0, askWeight = 0.0;
        bool onLight = false;
        // The rough light of the last light a texel named, so texels that name the same light work
        // it out once.
        int named = -1;
        float3 rough = float3(0.0);
        [unroll]
        for (int corner = 0; corner < 4; corner++)
        {
            int2 offset = int2(corner & 1, corner >> 1);
            int3 texel = int3(clamp(base + offset, int2(0), int2(int(width) - 1, int(height) - 1)), 0);
            float4 held = screenGlow.Load(texel);
            float4 normal = screenGlowNormal.Load(texel);
            int kind = int(normal.w * 255.0 + 0.5);
            if (kind == 0)
                continue;
            float2 lerps = lerp(1.0 - f, f, float2(offset));
            float near = lerps.x * lerps.y;
            float2 toTexel = (float2(base + offset) + 0.5) * texelPixels - place;
            float expected = length(input.toEye - acrossOne * toTexel.x - downOne * toTexel.y);
            float weight = near * pow(saturate(dot(facing, normal.xyz * 2.0 - 1.0)), 8.0) * exp(-abs(held.a - expected) / (0.02 * distance + 0.05));
            onLight = onLight || kind == GlowOnLight;
            if (kind == GlowAsk)
                askWeight += weight;
            if (kind >= GlowOnLight)
                continue;
            int dominant = kind - 2;
            if (dominant >= 0 && dominant != named)
            {
                GlowLight light = reflectLights.glows[min(dominant, count - 1)];
                float faded = glowLightFade(light, input.place, n);
                rough = faded > 0.0 ? glowLightRough(light, input.place, n, margin) * (faded * glowLightNear(light, input.place)) : float3(0.0);
                named = dominant;
            }
            float3 lit = (dominant >= 0 ? held.rgb * rough : float3(0.0)) + screenGlowFar.Load(texel).rgb;
            alike += lit * weight;
            alikeWeight += weight;
            anywhere += lit * near;
            anywhereWeight += near;
        }
        // A pixel whose texels around lie on a glow light's own surface alone takes no other's.
        if (alikeWeight > 1e-3)
            return alike / (alikeWeight * 3.14159265);
        if (anywhereWeight > 1e-3 && askWeight <= 1e-3)
            return anywhere / (anywhereWeight * 3.14159265);
        if (onLight && askWeight <= 1e-3)
            return float3(0.0);
        // A pixel on a lamp's own side, whose half-sized texels lie across its edge, takes no other
        // light's either, since marched, the pixels along the lamps' sides hold up the groups of
        // pixels they run in.
        [loop]
        for (int i = 0; i < count; i++)
            if (glowLightNear(reflectLights.glows[i], input.place) > 0.0 && glowLightOn(reflectLights.glows[i], input.place, n, margin))
                return float3(0.0);
    }
    return glowLightsPlaced(input.place, n, !screen);
}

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
public float4 baseColor(ModelVertexOutput input)
{
    return materialColor(input) * boundTexture.Sample(input.uv);
}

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
// and an outline drawn from inside, where surfaceNormal turns a normal facing away from the eye
// toward it. True unless set, so a pass that sets nothing turns it.
[vk::constant_id(1)]
public const bool drawsBacks = true;

// Set by the pipeline of a masked material's batch in a frame of several samples a pixel, which
// takes the alpha the fragment gives as the share of the pixel's samples it covers, so a cutout's
// edge falls between samples rather than whole pixels.
[vk::constant_id(2)]
public const bool alphaCoverage = false;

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
    float cutoff = input.emission.w;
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
    // as glTF has it, in a pipeline that draws backs alone. A single-sided face's back is never
    // drawn, so a normal there is left as it was given, as a shader's sample of the light a face
    // turned up takes keeps its normal above the eye's height.
    if (drawsBacks && dot(n, input.toEye) < 0.0)
        n = -n;
    // Left out for a reading of the faces against a reference that takes their own normals
    // (gi.normals off).
    float strength = materialNormalScale(input);
    if (strength <= 0.0 || (uint(lighting.screen.w + 0.5) & 4u) != 0u)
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
// indirect light the probes of global illumination hold, 2 the glow lights', 3 the reflection
// traced through the depth and the field with a mirror's plane, 4 the reflection the probes hold
// along the mirror direction, 5 and 6 a reflection probe's capture scattered and reflected, 7 and 8
// the environment's, 9 and 10 the ambient lights', 11 a directional light's share of the ground's
// light past the probes' reach, 12 and 13 each light's own scattered and reflected, 14 what the
// surface itself gives off. A number past those draws none, which reads what lies over the surface,
// a fog's light among it.
public float termTaken(uint only, uint k)
{
    return only == 0u || only == k ? 1.0 : 0.0;
}

public struct LitLight
{
    public float3 diffuse;
    public float3 specular;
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
    uint switches = uint(lighting.screen.w + 0.5);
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
    float occlusion = lerp(1.0, occlusionMap.Sample(input.uv).r, saturate(materialOcclusionStrength(input))) * screenOcclusion(input);
    float alpha = roughness * roughness;
    float3 f0 = lerp(float3(0.04), albedo, metallic);
    float3 diffuseColor = albedo * (1.0 - metallic);

    float3 v = normalize(input.toEye);
    float nv = max(dot(n, v), 1e-4);

    // The indirect light, where global illumination is on and a cascade of probes holds the point,
    // which stands in for the diffuse share of the light from all around, the environment's, a
    // probe's and the ambient lights', its rays having met that light where they met nothing.
    float3 bouncedHere = float3(-1.0);
    // The share of the sky the probes around the surface see along its mirror direction, taken in
    // the world probes' gather where the pixel reads them, or -1 where it does not.
    float skyHere = -1.0;
    // Whether the pixel takes the split's gather, whose reach it fades by, the view's own over its
    // depth, or none while the store waits for the field, the light from beyond the probes then
    // lighting it alone.
    bool split = (switches & 128u) != 0u && lighting.split.x > 0.0;
    bool screen = Bouncing && lighting.indirect.x > 0.0 && lighting.screen.y > 0.0;
    // Looked up along the normal turned to the eye, which the shading takes too, so the back of a
    // two-sided face takes the screen's probes standing on it, where its front's normal finds none.
    float3 facingEye = normalize(input.normal);
    if (drawsBacks && dot(facingEye, input.toEye) < 0.0)
        facingEye = -facingEye;
    ScreenProbesHere probes = screenProbesHere(input, facingEye);
    if (Bouncing && lighting.indirect.x > 0.0)
    {
        if (screen)
            bouncedHere = screenBounced(probes);
        // The screen's probes reach as far as the world's last cascade, across whose outer band
        // their light fades to the world's probes', which read alone past it. Switched there, a
        // floor shows a step in its light.
        // And a pixel whose four probes stand on a surface like its own for under a quarter of their
        // weight, as along a thin column's silhouette, takes the world's probes' light by as much as
        // it falls short, since the few like probes it has, normalized to the whole, lend it the
        // light of the wall behind.
        float matched = screenMatched(probes);
        // The gather by pixel's texels each stand at a pixel's own place, so at its full size a
        // pixel reads its own texel, or the nearest like one where its own shows another surface,
        // and at the smaller sizes a pixel its four texels fall short for reads the nearest like
        // texel, before the world's probes in either case.
        if (screen && (switches & 16u) != 0u && (lighting.screen.x <= 1.0 || bouncedHere.x < 0.0 || matched < 0.25))
        {
            float3 nearest = screenNearest(input, facingEye);
            if (nearest.x >= 0.0)
            {
                bouncedHere = nearest;
                matched = 1.0;
            }
        }
        float near = bouncedHere.x >= 0.0 ? screenHoldPlaced(input.place, n) * saturate(matched / 0.25) : 0.0;
        if (near < 1.0)
        {
            // A pixel the screen's probes stand around on no surface like its own, or on one for
            // under a quarter of their weight, as at a corner, reads the world's probes it sees
            // through the field (bouncedSeen) where it lies by a wall thinner than a cell, whose
            // probes beyond the reach takes for seen (byThinWall),
            // and so does one where no screen probe stands, as at Low. It is not marched at every
            // such pixel, since leaves, grass and far surfaces make many, most of them by no wall
            // that thin.
            bool edge = screen && (bouncedHere.x < 0.0 || matched < 0.25) && probes.near[0] + probes.near[1] + probes.near[2] + probes.near[3] > 0.0
                && byThinWallPlaced(input.place, n);
            // Where the module gathers the view's points, the light its gather took at the
            // pixel's point of the depth. Where the split's took none there, the nearest texel's
            // around that took any, and none past them, so past the store's reach the pixel takes
            // the light from beyond the probes alone (splitHold). Where gi.surface's gather took
            // none, the probes' faces. The sky along the mirror way is still read of the faces
            // (skySeenPlaced).
            float3 world = (switches & 128u) != 0u ? surfaceGatheredAt(input) : float3(-1.0);
            if (world.x < 0.0 && split)
                world = surfaceGatheredNear(input);
            else if (world.x < 0.0)
                world = edge || (!screen && byThinWallPlaced(input.place, n)) ? bouncedSeenPlaced(input.place, n)
                    : bouncedAndSkyPlaced(input.place, n, reflect(-v, n), skyHere);
            if (world.x >= 0.0)
                bouncedHere = bouncedHere.x >= 0.0 ? lerp(world, bouncedHere, near) : world;
        }
    }
    bool bounces = bouncedHere.x >= 0.0;
    // Across the last cascade's outer band, an eighth of its width, the indirect light fades to
    // the light from beyond the probes, which past it takes its place whole (bouncedHold), so the
    // near does not step into the far where the probes end, and across the outer eighth of the box
    // the split's store holds where the pixel takes its gather (splitHold). Where global
    // illumination is on that light is a sky over a ground (distantAround), the environment's and
    // the ambient lights' light from above and the ground's under it, which the directional lights
    // add their share of.
    bool distant = Bouncing && lighting.indirect.x > 0.0;
    float held = !bounces ? 0.0
        : split ? splitHold(input.place - lighting.split.yzw, lighting.split.x)
        : bouncedHold(bouncedField, input.place, n, lighting.indirect.y, lighting.indirect.w);
    if (bounces)
        light.diffuse += termTaken(only, 1u) * occlusion * diffuseColor * bouncedHere * held;
    // The glow lights' light straight to the surface, taken here at each pixel rather than at the
    // screen's probes, whose filter spreads a small bright strip's light near it over five tiles
    // (glowLightsAt). The build for a frame with no glow lights leaves it out (Glowing in lights).
    // Where the screen's probes are put in at Low, they stand for the glow lights alone, so a
    // pixel reads their texels as it does with the whole probes, at a cost that does not grow with
    // the lights in view (GlowOnly in GlobalIlluminationRenderer.cs).
    if (Glowing && lighting.indirect.x > 0.0)
        light.diffuse += termTaken(only, 2u) * diffuseColor * glowLightsHere(input, n, screen || lighting.screen.z > 0.0);

    // A glossy surface's reflection traced through the scene where global illumination is on, which
    // takes the place of the probe's and the environment's as far as it met a surface and fades
    // back to them as the surface grows rough.
    float4 traced = tracedReflectionPlaced(input.place, n, reflect(-v, n), roughness, input.place + input.toEye);
    float gloss = traced.a * (1.0 - smoothstep(lighting.reflection.y * 0.5, lighting.reflection.y, roughness));
    float3 specularShare = ambientReflected(f0, roughness, nv);
    // A surface lying in the plane a program set mirrors the scene drawn from the camera mirrored in
    // it (mirrored), over the trace and the probe's and the environment's as far as it holds and
    // the surface is glossy, with or without global illumination.
    float4 plane = mirroredPlaced(input.position, input.place, n, roughness);
    float planeShare = plane.a * (1.0 - smoothstep(0.25, 0.5, roughness));
    light.specular += termTaken(only, 3u) * reflects * occlusion * (traced.rgb * gloss * (1.0 - planeShare) + plane.rgb * planeShare) * specularShare;
    gloss += planeShare * (1.0 - gloss);

    // A rough surface's reflection where global illumination is on and the probes hold the point,
    // the light they hold along its mirror way blended by its roughness (probesReflected), which
    // takes the place of the environment's and the ambient lights' reflection as the surface grows
    // rough past what the trace keeps, from a roughness of 0.25 to 0.5, so stone and wood reflect
    // the room around them rather than the sky the probes around them see along the mirror
    // way. A glossier surface keeps the environment's reflection, which holds the sky's
    // detail that the probes' eight by eight directions blur, and a reflection probe's box keeps
    // its capture.
    float3 mirror = reflect(-v, n);
    float waysShare = bounces && probe < 0 ? held * smoothstep(0.25, 0.5, roughness) : 0.0;
    if (waysShare > 0.0)
    {
        // Where the surface sees few of the probes around it, as at a wall's foot whose point off
        // the wall lies in the floor's cells, the light reaching the surface stands in for theirs.
        float4 along = probesReflectedPlaced(input.place, n, mirror, roughness);
        if (along.x >= 0.0)
            light.specular += termTaken(only, 4u) * reflects * occlusion * lerp(bouncedHere, along.rgb, along.a) * specularShare * (1.0 - gloss) * waysShare;
        else
            waysShare = 0.0;
    }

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
        light.diffuse += termTaken(only, 5u) * strength * diffuseColor * around;
        light.specular += termTaken(only, 6u) * reflects * strength * reflected * specularShare * (1.0 - gloss);
    }
    else if (environment)
    {
        float3 around = (distant ? distantAround(environmentIrradiance(float3(0.0, 1.0, 0.0)), n, diffuseColor) : environmentIrradiance(n)) * (1.0 - held);
        // The map's light times the share and tint the program set for the scene, which the sky
        // drawn from the same map does not take.
        float3 strength = lighting.environment.x * lighting.environmentLight.rgb * occlusion;
        light.diffuse += termTaken(only, 7u) * strength * diffuseColor * around;
        // Its reflection where the probes' takes less than all of it, so a rough surface the probes
        // hold makes no second gather of them for the sky's share (skySeen).
        if (waysShare < 1.0)
        {
            float lastMip = lighting.environment.y;
            float3 reflected = environmentMap.SampleLevel(lightLinear, mirror, roughness * lastMip).rgb;
            // Where global illumination is on, by the share of the sky the probes around the
            // surface see along its mirror direction, so a room sealed from the sky reflects none
            // of it, where the occlusion alone leaves a rough wall in a sealed cave a blue sheen.
            // The share is read against an open plain's, whose probes' faces see the whole sky up,
            // half of it level and none down, so a floor in the open reflects the sky toward its
            // horizon whole inside the field as past it, where read as it is a floor steps where
            // the field ends.
            float open = (mirror.y > 0.0 ? mirror.y * mirror.y : 0.0) + 0.5 * (mirror.x * mirror.x + mirror.z * mirror.z);
            float seen = skyHere >= 0.0 ? skyHere : skySeenPlaced(input.place, n, mirror);
            float sky = bounces ? lerp(1.0, saturate(seen / max(open, 0.05)), held) : 1.0;
            light.specular += termTaken(only, 8u) * reflects * strength * reflected * specularShare * (1.0 - gloss) * sky * (1.0 - waysShare);
        }
    }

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
            light.diffuse += termTaken(only, 9u) * inOpen * occlusion * diffuseColor * (1.0 - held);
            light.specular += termTaken(only, 10u) * reflects * arrived * occlusion * specularShare * (1.0 - gloss) * reaches * (1.0 - waysShare);
            continue;
        }

        // A directional light's share of the ground's light past the probes' reach, the shadowed
        // one's read where the ground the face looks at lies (groundReached), and none for a face
        // that sees no ground, so a floor takes no second read of the map.
        if (distant && held < 1.0 && n.y < 1.0 && int(lamp.positionAndKind.w) == Directional)
        {
            float reached = i == lighting.shadowLight ? groundReachedPlaced(input.place, n) : 1.0;
            light.diffuse += termTaken(only, 11u) * distantSun(lamp, n, diffuseColor, reached) * occlusion * diffuseColor * (1.0 - held);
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
        light.diffuse += termTaken(only, 12u) * arrived * diffuseColor * (1.0 - fresnel);
        light.specular += termTaken(only, 13u) * arrived * specular;
    }
    return light;
}

// Whether a point is drawn unlit, as raylib draws a model before a program makes a light, with no
// light, no environment, no probe and no global illumination.
public bool drawnUnlit(ModelVertexOutput input)
{
    return lighting.count == 0 && lighting.environment.z <= 0.0 && lighting.indirect.x <= 0.0 && probeAtPlaced(input.place) < 0;
}

// A linear color lit at this point, given sRGB-encoded for the frame, its two shares of light
// with the material's emission, through the tonemap and the encoding. With no light and
// no environment it is the color unlit, as raylib draws a model before a program makes a light,
// with the material's emission added.
public float3 lit(float3 albedo, ModelVertexOutput input)
{
    if (drawnUnlit(input))
        return unlit(albedo + emitted(input));
    LitLight light = litLight(albedo, input);
    return toDisplay(light.diffuse + light.specular + emitted(input) * termTaken(uint(lighting.screen.w + 0.5) >> 8, 14u));
}

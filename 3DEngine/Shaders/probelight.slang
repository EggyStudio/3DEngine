// The light a surface the field holds sends back along a ray that met it, which the split
// cascades' rays light their hits by, and the shares of the light from all around a face reflects.
module probelight;

import scenefield;
import gi;

// What a face of a color and a gloss, its roughness and metallic share, sends back of the light
// reaching it toward a way at a cosine of nv from its normal, as though it reflected the light from
// all around evenly, its gloss's share toward that way by the analytic fit of the split sum, its f0
// a dielectric's 0.04 and its color by its metal, as the model pass works it out, and its diffuse
// share past its metal of what the gloss leaves, the two summing to one at most where its color is
// under one, which a ray's hit reflects the glow lights by (hitOwnLight). With the whole diffuse
// share beside the gloss's, a smooth face seen at a grazing way, whose gloss the fit puts near one,
// sends on nearly twice what reaches it, and since the light past the first bounce comes back to
// the store's probes each frame, a scene of such faces reads many times the light it receives, its
// smooth fittings white.
public float3 reflectedShare(float3 color, float2 gloss, float nv)
{
    float3 share = glossShare(lerp(float3(0.04), color, gloss.y), gloss.x, nv);
    return color * (1.0 - gloss.y) * (1.0 - share) + share;
}

// The share of the light from all around a face of f0 and roughness reflects toward a way at a
// cosine of nv from its normal, by the analytic fit of the split sum, one at most.
public float3 glossShare(float3 f0, float roughness, float nv)
{
    float4 r = roughness * float4(-1.0, -0.0275, -0.572, 0.022) + float4(1.0, 0.0425, 1.04, -0.04);
    float a004 = min(r.x * r.x, exp2(-9.28 * saturate(nv))) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    return saturate(f0 * ab.x + ab.y);
}

// What a hit of a paint and a gloss sends back along a ray from way of the light reaching it
// straight from the sun and the lights, with its own glow. Each lamp reflects by the hit's diffuse
// share past its Fresnel and by GGX toward the ray, its alpha squared widened by widen, a lamp the
// field hides giving none. Where the rays carry the emitters' light (glowHigh's w) the hit's glow
// is whole, the copy's own emission where a mesh's copy was met (own's w at 0 or over) and the
// field's at p where the field was, and the glow lights reach the hit through the store's probes
// as any light bounced to it does. With gi.march, on unless set off, the hit takes the glow lights
// by reflectedShare's even shares and its glow less a carried emitter's, which the pixels march
// to. The light bounced to it the split cascades take from the store's own probes (litBy in
// gi_split.slang). Built with NO_GLOW_LIGHTS, for a frame whose hits take no glow light in closed
// form, the hit takes none of their light, which the glow lights' form gives such a frame too. The
// form held in a kernel slows every hit of it, though none of its code runs.
public float3 hitOwnLight<V : IVolume, Shadows : IHitShadows>(V field, SceneFieldInfo info, V albedo, V glow, GiLights lights, float3 p, float3 n,
    float3 paint, float2 gloss, float3 way, Shadows shadows, float4 own = float4(0.0, 0.0, 0.0, -1.0), float widen = 0.0)
{
    float3 v = -way;
    float3 f0 = lerp(float3(0.04), paint, gloss.y);
    float3 diffuse = paint * (1.0 - gloss.y);
    float3 direct = directReflected(field, info, lights, p, n, v, diffuse, f0, gloss.x, widen, shadows);
    if (lights.glowHigh.w > 0.5)
        return direct + (own.w >= 0.0 ? own.rgb : surfaceGlow(glow, albedo, info, p));
#if defined(NO_GLOW_LIGHTS)
    float3 glowLit = float3(0.0);
#else
    float3 glowLit = glowLightsAt(field, info, lights, p, n, 1, way, shadows);
#endif
    return direct + reflectedShare(paint, gloss, dot(n, v)) * glowLit / Pi + surfaceGlowUncarried(glow, albedo, info, p);
}

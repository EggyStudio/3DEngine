// The window's light against a path-traced reference, drawn over the window to be looked at
// (gi.show difference, DrawBounceWindow), red where the frame is brighter and blue where it is
// darker, by the share of the reference's light, over the reference's light dimmed.
import fullscreen;

// The window's light, decoded.
[[vk::binding(0, 0)]]
Sampler2D frame;

// The reference's light.
[[vk::binding(1, 0)]]
Sampler2D reference;

[shader("vertex")]
FullscreenOutput vertexMain(uint id : SV_VertexID)
{
    return fullscreenTriangle(id);
}

float luminance(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

[shader("fragment")]
float4 fragmentMain(FullscreenOutput input) : SV_Target
{
    float3 f = frame.SampleLevel(input.uv, 0).rgb;
    float3 r = reference.SampleLevel(input.uv, 0).rgb;
    float lr = luminance(r);
    float share = (luminance(f) - lr) / (lr + 0.05);
    // As gi.compare draws it, over the reference's light dimmed.
    float backdrop = min(sqrt(max(lr, 0.0)) * 60.0, 60.0) / 255.0;
    return float4(backdrop + saturate(share), backdrop, backdrop + saturate(-share), 1.0);
}

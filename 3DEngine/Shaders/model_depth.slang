// The cut of a masked material in the model pass's depth draw, which the window's scene pass draws
// before its colors, so the color draws after it, tested for a depth equal to the one it wrote,
// light each pixel once. Its alpha is model.slang's, cut out below the cutoff or taken as the
// samples it covers, from the same inputs through model.slang's vertex stage, so the depth it
// writes covers the samples the color draw covers. The pipeline writes no color, so the color the
// stage gives is never kept. A solid material's depth is drawn with no fragment stage at all.
import modelpass;

[shader("fragment")]
float4 fragmentMain(ModelVertexOutput input) : SV_Target
{
    return float4(0.0, 0.0, 0.0, alphaTested(baseColor(input), input).a);
}

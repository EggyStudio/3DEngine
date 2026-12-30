// model_depth.slang's cut for a mesh with a color or a second texture coordinate at each vertex,
// drawn through model_streams.slang's vertex stage, whose vertices' alpha the cut reads as the
// color draw does.
import modelpass;

[shader("fragment")]
float4 fragmentMain(ModelStreamsOutput input) : SV_Target
{
    return float4(0.0, 0.0, 0.0, alphaTested(baseColor(input), input.base).a);
}

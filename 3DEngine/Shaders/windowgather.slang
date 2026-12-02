// The light the RadianceCascades module's gather took at the point of the view's depth a
// fragment's pixel shows, the window's, a render target's or a probe's face's, as the model pass
// reads it (surfaceGatheredAt in modelpass.slang).
module windowgather;

import lightset;
import modelvertex;

// Whether a pixel's gather (surfaceGathered) stands on the fragment's own surface, its point's
// distance from the eye near the distance the fragment's plane lies at under the middle of the
// depth's texel it was taken at, the gap between them weighed against a fiftieth of the distance
// from the eye and a twentieth of a unit and the weight a quarter at least.
bool gatheredHere(ModelVertexOutput input, float4 gathered, float2 middle, float2 place, float3 acrossOne, float3 downOne)
{
    float2 toTexel = middle - place;
    float expected = length(input.toEye - acrossOne * toTexel.x - downOne * toTexel.y);
    return gathered.a >= 0.0 && exp(-abs(gathered.a - expected) / (0.02 * length(input.toEye) + 0.05)) >= 0.25;
}

// The light the module's gather took at the point of the view's depth the pixel at place shows
// (gi_split.slang), or -1 where it took none, and in sky the share of the sky the store lets
// through along the way the same texel's point reflects the eye's (surfaceSkies). Each pixel's
// gather stands at the middle of the depth's texel its own middle falls in, which at the depth's
// half size may show the surface behind where the pixel lies at an edge, so a pixel whose gather
// stands on another surface reads the nearest of the eight texels around whose gather stands on its
// own, and its own where none does. A pixel along a column's edge would take the light of the wall
// behind it otherwise, a line of specks a pixel wide down the edge.
public float3 windowGathered(ModelVertexOutput input, float2 place, out float sky)
{
    uint width, height, across, down;
    surfaceGathered.GetDimensions(width, height);
    reflectDepth.GetDimensions(across, down);
    int2 at = clamp(int2(place), int2(0), int2(int(width), int(height)) - 1);
    float4 own = surfaceGathered.Load(int3(at, 0));
    sky = surfaceSkies.Load(int3(at, 0)).r;
    // The depth's texels to a pixel along each axis, and the texel the pixel's middle falls in.
    float2 scale = float2(float(across), float(down)) / float2(float(width), float(height));
    int2 texel = int2(floor((float2(at) + 0.5) * scale));
    float3 acrossOne = worldAcross(input), downOne = worldDown(input);
    if (gatheredHere(input, own, (float2(texel) + 0.5) / scale, place, acrossOne, downOne))
        return own.rgb;
    float nearest = 1e9;
    float3 found = own.rgb;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 middle = (float2(texel + int2(x, y)) + 0.5) / scale;
            int2 there = int2(floor(middle));
            if ((x == 0 && y == 0) || any(there < int2(0)) || there.x >= int(width) || there.y >= int(height))
                continue;
            float4 gathered = surfaceGathered.Load(int3(there, 0));
            float far = dot(middle - place, middle - place);
            if (far < nearest && gathered.x >= 0.0 && gatheredHere(input, gathered, middle, place, acrossOne, downOne))
            {
                nearest = far;
                found = gathered.rgb;
                sky = surfaceSkies.Load(int3(there, 0)).r;
            }
        }
    return found;
}

// The light of the nearest of the eight depth texels around the pixel at place whose gather took
// any, whatever surface its point stands on, or -1 where none did, which a pixel of the split's
// gather reads where its own took none, as where its own texel shows the sky past an edge, and in
// sky the share of the sky along the way that texel's point reflects the eye's, 1 where none took
// any.
public float3 windowGatheredNear(float2 place, out float sky)
{
    uint width, height, across, down;
    surfaceGathered.GetDimensions(width, height);
    reflectDepth.GetDimensions(across, down);
    int2 at = clamp(int2(place), int2(0), int2(int(width), int(height)) - 1);
    float2 scale = float2(float(across), float(down)) / float2(float(width), float(height));
    int2 texel = int2(floor((float2(at) + 0.5) * scale));
    float nearest = 1e9;
    float3 found = float3(-1.0);
    sky = 1.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 middle = (float2(texel + int2(x, y)) + 0.5) / scale;
            int2 there = int2(floor(middle));
            if ((x == 0 && y == 0) || any(there < int2(0)) || there.x >= int(width) || there.y >= int(height))
                continue;
            float4 gathered = surfaceGathered.Load(int3(there, 0));
            float far = dot(middle - place, middle - place);
            if (far < nearest && gathered.x >= 0.0)
            {
                nearest = far;
                found = gathered.rgb;
                sky = surfaceSkies.Load(int3(there, 0)).r;
            }
        }
    return found;
}

// How much of the light from all around a point the split's gather gives rather than the light
// from beyond the probes, across the outer eighth of the box about the window's eye its store holds
// points in, reach along each axis, fromEye being the point's way from that eye, whichever view
// draws the point. Past the box the gather takes none, so the fade keeps a floor from stepping
// where the store ends.
public float splitHold(float3 fromEye, float reach)
{
    float3 off = abs(fromEye);
    return saturate((reach - max(off.x, max(off.y, off.z))) / (0.25 * reach));
}

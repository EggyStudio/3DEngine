// The light the RadianceCascades module's gather took at the point of the view's depth a
// fragment's pixel shows, the window's, a render target's or a probe's face's, as the model pass
// reads it (surfaceGatheredAt in modelpass.slang). The split's gather holds a texel for each of the
// view's pixels, and the light swept through the field's cells one for each of the depth's texels
// (lightSwept in lightset.slang), which every pixel whose middle falls in it reads.
module windowgather;

import lightset;
import modelvertex;

// Whether a pixel's gather (surfaceGathered) stands on the fragment's plane, its point's distance
// from the eye near the distance the fragment's plane lies at under the middle of the depth's texel
// it was taken at, the gap between them weighed against a fiftieth of the distance from the eye and
// a twentieth of a unit and the weight a quarter at least.
bool gatheredOnPlane(ModelVertexOutput input, float4 gathered, float2 middle, float2 place, float3 acrossOne, float3 downOne)
{
    float2 toTexel = middle - place;
    float expected = length(input.toEye - acrossOne * toTexel.x - downOne * toTexel.y);
    return gathered.a >= 0.0 && exp(-abs(gathered.a - expected) / (0.02 * length(input.toEye) + 0.05)) >= 0.25;
}

// Whether a gather's point faces as the fragment's face does, its normal (surfaceSkies) within 60
// degrees of the face's. Where a floor meets a wall the wall's point a texel off the corner lies on
// the floor's plane, and the normals tell the two faces apart. The 60 degrees leave a face's own
// gather to it where its normal map bends the point's normal.
bool gatheredFacing(float4 skies, float3 face) { return dot(skies.gba * 2.0 - 1.0, face) >= 0.5; }

// The light the module's gather took at the point of the view's depth the pixel at place shows
// (gi_split.slang), or -1 where it took none, and in sky the share of the sky the store lets
// through along the way the same texel's point reflects the eye's (surfaceSkies). Each pixel's
// gather stands at the middle of the depth's texel its own middle falls in, which at the depth's
// half size may show another surface where the pixel lies at an edge. A pixel along a column's edge
// would take the light of the wall behind it, a line of specks a pixel wide down the edge, and a
// floor's pixel by a wall the wall's light, a line of light along the corner. So a pixel whose
// gather stands on another surface reads the nearest of the eight texels around whose gather lies
// on its plane and faces as it does. Where none does it reads its own if that lies on its plane,
// else the nearest around on its plane, else its own, so a pixel the normals find no texel for
// reads the texel the distance alone chooses.
public float3 windowGathered(ModelVertexOutput input, float2 place, out float sky)
{
    uint width, height, across, down;
    surfaceGathered.GetDimensions(width, height);
    reflectDepth.GetDimensions(across, down);
    bool swept = lightSwept();
    float2 pixels = swept ? lighting.indirect.zw : float2(float(width), float(height));
    int2 at = clamp(int2(place), int2(0), int2(pixels) - 1);
    // The depth's texels to a pixel along each axis, and the texel the pixel's middle falls in.
    float2 scale = float2(float(across), float(down)) / pixels;
    int2 texel = int2(floor((float2(at) + 0.5) * scale));
    int2 held = swept ? min(texel, int2(int(width), int(height)) - 1) : at;
    float4 own = surfaceGathered.Load(int3(held, 0));
    float4 skies = surfaceSkies.Load(int3(held, 0));
    sky = skies.r;
    float3 acrossOne = worldAcross(input), downOne = worldDown(input);
    // The normal of the fragment's face toward the eye, from its plane's ways across the pixel.
    float3 face = cross(acrossOne, downOne);
    face = (dot(face, input.toEye) < 0.0 ? -face : face) * rsqrt(max(dot(face, face), 1e-30));
    bool ownOnPlane = gatheredOnPlane(input, own, (float2(texel) + 0.5) / scale, place, acrossOne, downOne);
    if (ownOnPlane && gatheredFacing(skies, face))
        return own.rgb;
    // The nearest texel around on the plane facing as the fragment does, and the nearest on it.
    float facingFar = 1e9, planeFar = 1e9;
    float3 facing = own.rgb, onPlane = own.rgb;
    float facingSky = sky, planeSky = sky;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 middle = (float2(texel + int2(x, y)) + 0.5) / scale;
            int2 there = swept ? texel + int2(x, y) : int2(floor(middle));
            if ((x == 0 && y == 0) || any(there < int2(0)) || there.x >= int(width) || there.y >= int(height))
                continue;
            float4 gathered = surfaceGathered.Load(int3(there, 0));
            if (gathered.x < 0.0 || !gatheredOnPlane(input, gathered, middle, place, acrossOne, downOne))
                continue;
            float4 skiesThere = surfaceSkies.Load(int3(there, 0));
            float far = dot(middle - place, middle - place);
            if (far < facingFar && gatheredFacing(skiesThere, face))
            {
                facingFar = far;
                facing = gathered.rgb;
                facingSky = skiesThere.r;
            }
            if (far < planeFar)
            {
                planeFar = far;
                onPlane = gathered.rgb;
                planeSky = skiesThere.r;
            }
        }
    if (facingFar < 1e9)
    {
        sky = facingSky;
        return facing;
    }
    if (ownOnPlane)
        return own.rgb;
    sky = planeSky;
    return onPlane;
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
    bool swept = lightSwept();
    float2 pixels = swept ? lighting.indirect.zw : float2(float(width), float(height));
    int2 at = clamp(int2(place), int2(0), int2(pixels) - 1);
    float2 scale = float2(float(across), float(down)) / pixels;
    int2 texel = int2(floor((float2(at) + 0.5) * scale));
    float nearest = 1e9;
    float3 found = float3(-1.0);
    sky = 1.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 middle = (float2(texel + int2(x, y)) + 0.5) / scale;
            int2 there = swept ? texel + int2(x, y) : int2(floor(middle));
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

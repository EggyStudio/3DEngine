// The light the RadianceCascades module's gather took at the point of the view's depth a
// fragment's pixel shows, the window's, a render target's or a probe's face's, as the model pass
// reads it (surfaceGatheredAt in modelpass.slang), and the share of the glow lights' light let
// through there. The split's gather, the voxel store's and the light swept through the field's
// cells (lightSwept in lightset.slang) hold a texel for each of the depth's, which every pixel
// whose middle falls in it reads.
module windowgather;

import lightset;
import modelvertex;

// Whether a pixel's gather (surfaceGathered) stands on the fragment's plane, its point's distance
// from the eye near the distance the fragment's plane lies at under the middle of the depth's texel
// it was taken at, the gap between them weighed against a fiftieth of the distance from the eye and
// a twentieth of a unit and the weight a quarter at least. A see-through surface's point, whose
// distance is kept below 0, is taken within a tenth of that gap, so a wall takes the gather of a
// stain that lies on it and none of a pane's before it.
bool gatheredOnPlane(ModelVertexOutput input, float4 gathered, float2 middle, float2 place, float3 acrossOne, float3 downOne)
{
    float2 toTexel = middle - place;
    float expected = length(input.toEye - acrossOne * toTexel.x - downOne * toTexel.y);
    float width = (0.02 * length(input.toEye) + 0.05) * (gathered.a < 0.0 ? 0.1 : 1.0);
    return max(gathered.a, gathered.x) >= 0.0 && exp(-abs(abs(gathered.a) - expected) / width) >= 0.25;
}

// Whether a gather's point faces as the fragment's face does, its normal (surfaceSkies) within 60
// degrees of the face's. Where a floor meets a wall the wall's point a texel off the corner lies on
// the floor's plane, and the normals tell the two faces apart. The 60 degrees leave a face's own
// gather to it where its normal map bends the point's normal.
bool gatheredFacing(float4 skies, float3 face) { return dot(skies.gba * 2.0 - 1.0, face) >= 0.5; }

// The normal of the fragment's face toward the eye, from its plane's ways across a pixel and down
// one.
public float3 faceOf(ModelVertexOutput input, float3 acrossOne, float3 downOne)
{
    float3 face = cross(acrossOne, downOne);
    return (dot(face, input.toEye) < 0.0 ? -face : face) * rsqrt(max(dot(face, face), 1e-30));
}

// The gather's texels to a pixel along each axis.
float2 gatheredScale()
{
    uint width, height;
    surfaceGathered.GetDimensions(width, height);
    return float2(float(width), float(height)) / max(lighting.indirect.zw, float2(1.0));
}

// The light the module's gather took at the point of the view's depth the pixel at place shows
// (gi_split.slang, gi_voxel_light.slang), or -1 where it took none, and in sky the share of the
// sky the store lets through along the way the same texel's point reflects the eye's
// (surfaceSkies). A pixel's gather stands at the middle of the depth's texel its own middle falls
// in, which at the depth's half size may show another surface where the pixel lies at an edge. A
// pixel along a column's edge would take the light of the wall behind it, a line of specks a
// pixel wide down the edge, and a floor's pixel by a wall the wall's light, a line of light along
// the corner. So a pixel whose gather stands on another surface reads the nearest of the eight
// texels around whose gather lies on its plane and faces as it does. Where none does it reads its
// own if that lies on its plane, else the nearest around on its plane, else its own, so a pixel
// the normals find no texel for reads the texel the distance alone chooses.
public float3 windowGathered(ModelVertexOutput input, float2 place, out float sky)
{
    uint width, height;
    surfaceGathered.GetDimensions(width, height);
    float2 scale = gatheredScale();
    // The texel the pixel's middle falls in.
    int2 texel = clamp(int2(floor((floor(place) + 0.5) * scale)), int2(0), int2(int(width), int(height)) - 1);
    float4 own = surfaceGathered.Load(int3(texel, 0));
    float4 skies = surfaceSkies.Load(int3(texel, 0));
    sky = skies.r;
    float3 acrossOne = worldAcross(input), downOne = worldDown(input), face = faceOf(input, acrossOne, downOne);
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
            int2 there = texel + int2(x, y);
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

// Whether a texel shows a surface the voxel store holds no cell of light for. The light all
// around the scene may not stand in for its light, since a room closed to the sky holds such
// texels too.
public bool cellMissing(float3 gathered) { return gathered.x < -1.5; }

// The light of the nearest of the eight depth texels around the pixel at place whose gather took
// any, whatever surface its point stands on, or -1 where none did, which a pixel reads where its
// own took none, as where its own texel shows the sky past an edge, and in
// sky the share of the sky along the way that texel's point reflects the eye's, 1 where none took
// any. Where none took any and one of them shows a surface with no cell of light, it is -2.
public float3 windowGatheredNear(float2 place, out float sky)
{
    uint width, height;
    surfaceGathered.GetDimensions(width, height);
    float2 scale = gatheredScale();
    int2 texel = clamp(int2(floor((floor(place) + 0.5) * scale)), int2(0), int2(int(width), int(height)) - 1);
    float nearest = 1e9;
    float3 found = float3(-1.0);
    sky = 1.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 middle = (float2(texel + int2(x, y)) + 0.5) / scale;
            int2 there = texel + int2(x, y);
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
            else if (found.x < 0.0 && cellMissing(gathered.rgb))
                found = gathered.rgb;
        }
    return found;
}

// The share of the glow lights' light let through to the pixel at place in rgb and 1 in w, the mean
// of the four texels about the pixel's middle whose points lie on the fragment's plane and face as
// it does, since those points' rays turn by the texel (GlowPointShadows in meshrays.slang). In w it
// is -1 where the lights send none to those that do, and 0 where none of them does.
public float4 glowGathered(ModelVertexOutput input, float2 place)
{
    uint width, height;
    surfaceGlowShares.GetDimensions(width, height);
    float2 scale = gatheredScale();
    float3 acrossOne = worldAcross(input), downOne = worldDown(input), face = faceOf(input, acrossOne, downOne);
    int2 least = int2(floor((floor(place) + 0.5) * scale - 0.5));
    float4 sum = float4(0.0);
    bool unlit = false;
    for (int i = 0; i < 4; i++)
    {
        int2 there = clamp(least + int2(i & 1, i >> 1), int2(0), int2(int(width), int(height)) - 1);
        float4 share = surfaceGlowShares.Load(int3(there, 0));
        if (share.x == -1.0 || !gatheredOnPlane(input, share, (float2(there) + 0.5) / scale, place, acrossOne, downOne)
            || !gatheredFacing(surfaceSkies.Load(int3(there, 0)), face))
            continue;
        if (share.x >= 0.0)
            sum += float4(share.rgb, 1.0);
        else
            unlit = true;
    }
    return sum.w > 0.0 ? float4(sum.rgb / sum.w, 1.0) : float4(0.0, 0.0, 0.0, unlit ? -1.0 : 0.0);
}

// The way to the eye from the point a texel of the view's depth shows, which stands toTexel
// pixels from the pixel's place and far from the eye.
float3 pointToEye(ModelVertexOutput input, float3 acrossOne, float3 downOne, float2 toTexel, float far)
{
    float squared = max(dot(input.toEye, input.toEye), 1e-12);
    float3 across = acrossOne - input.toEye * (dot(acrossOne, input.toEye) / squared);
    float3 down = downOne - input.toEye * (dot(downOne, input.toEye) / squared);
    float3 way = input.toEye - across * toTexel.x - down * toTexel.y;
    return way * (far * rsqrt(max(dot(way, way), 1e-12)));
}

// The share of the glow lights' light let through to a pixel none of whose four texels shows its
// surface (glowGathered), in rgb and 1 in w, the mean of those of the sixteen texels about its
// middle whose points stand within a cell of the field of it, or 0 in w where none does. A point
// counts by its nearness and by how squarely it faces the fragment's way. One turned away counts
// a millionth of that at most, so such points give the share where no other lies near.
public float4 glowGatheredNear(ModelVertexOutput input, float2 place, float cell)
{
    uint width, height;
    surfaceGlowShares.GetDimensions(width, height);
    float2 scale = gatheredScale();
    float3 acrossOne = worldAcross(input), downOne = worldDown(input), face = faceOf(input, acrossOne, downOne);
    int2 least = int2(floor((floor(place) + 0.5) * scale - 0.5));
    float4 sum = float4(0.0);
    [loop]
    for (int i = 0; i < 16; i++)
    {
        int2 there = least + int2(i & 3, i >> 2) - 1;
        if (any(there < int2(0)) || there.x >= int(width) || there.y >= int(height))
            continue;
        float4 share = surfaceGlowShares.Load(int3(there, 0));
        if (share.x < 0.0)
            continue;
        float3 toEye = pointToEye(input, acrossOne, downOne, (float2(there) + 0.5) / scale - place, abs(share.a));
        float facing = dot(surfaceSkies.Load(int3(there, 0)).gba * 2.0 - 1.0, face);
        float weight = max(1.0 - length(toEye - input.toEye) / cell, 0.0)
            * (pow(max(facing, 0.0), 4.0) + 1e-6 * pow(max(0.5 + 0.5 * facing, 0.01), 8.0));
        sum += float4(share.rgb, 1.0) * weight;
    }
    return sum.w > 0.0 ? float4(sum.rgb / sum.w, 1.0) : float4(0.0);
}

// The light at the pixel at place where the voxel store holds no cell of light for its surface
// (cellMissing), the mean of the light of those of the sixteen texels about its middle whose
// points face as it does and stand within reach of it, by how near and how squarely, and in sky
// their share of the sky. Where there is no such point both are 0.
public float3 windowGatheredAbout(ModelVertexOutput input, float2 place, float reach, out float sky)
{
    uint width, height;
    surfaceGathered.GetDimensions(width, height);
    float2 scale = gatheredScale();
    float3 acrossOne = worldAcross(input), downOne = worldDown(input), face = faceOf(input, acrossOne, downOne);
    int2 least = int2(floor((floor(place) + 0.5) * scale - 0.5));
    float4 sum = float4(0.0);
    float weights = 0.0;
    [loop]
    for (int i = 0; i < 16; i++)
    {
        int2 there = least + int2(i & 3, i >> 2) - 1;
        if (any(there < int2(0)) || there.x >= int(width) || there.y >= int(height))
            continue;
        float4 light = surfaceGathered.Load(int3(there, 0));
        if (light.x < 0.0)
            continue;
        float3 toEye = pointToEye(input, acrossOne, downOne, (float2(there) + 0.5) / scale - place, abs(light.a));
        float4 skies = surfaceSkies.Load(int3(there, 0));
        float weight = max(1.0 - length(toEye - input.toEye) / reach, 0.0) * pow(max(dot(skies.gba * 2.0 - 1.0, face), 0.0), 4.0);
        sum += float4(light.rgb, skies.r) * weight;
        weights += weight;
    }
    sum = weights > 0.0 ? sum / weights : float4(0.0);
    sky = sum.a;
    return sum.rgb;
}

// How much of the light from all around a point the store's gather gives rather than the light
// from beyond the probes, across the outer eighth of the box about the window's eye its store holds
// points in, reach along each axis, fromEye being the point's way from that eye, whichever view
// draws the point. Past the box the gather takes none, so the fade keeps a floor from stepping
// where the store ends.
public float splitHold(float3 fromEye, float reach)
{
    float3 off = abs(fromEye);
    return saturate((reach - max(off.x, max(off.y, off.z))) / (0.25 * reach));
}

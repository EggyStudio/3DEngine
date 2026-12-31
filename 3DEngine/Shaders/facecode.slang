// The way a surface's own face points, held beside its shaded normal in the alpha of the image of
// a view's normals (surface_normals.slang), a half float. A solid surface holds 1 or more there,
// the face's way in the 14 bits by which a half float of 1 or more differs from 1, one that its
// material cuts out by its alpha the same with its sign turned, a see-through one -0.75, whose
// normal is its face's, and a texel no surface was drawn at 0.
module facecode;

static const float SeeThrough = -0.75;
static const uint FaceSteps = 126u;

// The bits of 1 as a float, and by how many bits a float's fraction is longer than a half
// float's. The code is laid by whole numbers, so no kernel asks the device for half floats of its
// own.
static const uint OneBits = 0x3F800000u, LongerBits = 13u;

// Whether a surface was drawn at a texel, by the image's alpha there.
public bool isDrawn(float alpha) { return abs(alpha) > 0.5; }

// Whether the surface drawn at a texel is a see-through one.
public bool isSeeThrough(float alpha) { return alpha < -0.5 && alpha > -0.9; }

// Whether the surface drawn at a texel is a solid one that its material cuts out by its alpha.
public bool isCutOut(float alpha) { return alpha < -0.9; }

// The alpha of a see-through surface.
public float seeThroughAlpha() { return SeeThrough; }

// The alpha of a solid surface whose face points along n, the face's place on the octahedron in
// steps of a 126th, which hold the ways along the axes exactly. cut: whether its material cuts
// it out by its alpha.
public float faceAlpha(float3 n, bool cut)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    float2 at = n.z < 0.0 ? (1.0 - abs(n.yx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0) : n.xy;
    uint2 steps = uint2(floor(saturate(at * 0.5 + 0.5) * float(FaceSteps) + 0.5));
    float code = asfloat(OneBits + ((steps.x | steps.y << 7) << LongerBits));
    return cut ? -code : code;
}

// The way of the face a solid surface's alpha holds.
public float3 faceOfAlpha(float alpha)
{
    uint bits = asuint(abs(alpha)) - OneBits >> LongerBits;
    float2 at = float2(float(bits & 127u), float(bits >> 7 & 127u)) / float(FaceSteps) * 2.0 - 1.0;
    float3 n = float3(at, 1.0 - abs(at.x) - abs(at.y));
    float under = max(-n.z, 0.0);
    n.xy += float2(n.x >= 0.0 ? -under : under, n.y >= 0.0 ? -under : under);
    return normalize(n);
}

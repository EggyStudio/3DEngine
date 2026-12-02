// The window's view and a camera's depth, which the module's gather of a view's points reads them
// through (gi_split.slang), apart from the rest of global illumination (gi.slang).
module screenmarch;

// The view the module's gather of a view's points reads them through, every place and matrix in it
// against the frame's origin (RenderOrigin).
public struct ScreenView
{
    // World to clip space, and back, as the view's camera has it this frame.
    public float4x4 viewProjection;
    public float4x4 inverseViewProjection;
    // xyz: the eye. w: unused.
    public float4 eye;
    // xy: the depth's texels across and down. zw: the view's pixels across and down.
    public float4 sizes;
    // Clip space back to the way from the eye, the eye at the origin, so a point of the depth is
    // found as its offset from the eye in numbers as small as the view, and the ways between
    // neighboring texels keep their precision far from the world's origin.
    public float4x4 inverseFromEye;
};

// A camera's matrices and eye, which a point of its depth is placed in the world with.
public struct ScreenCamera
{
    // World to clip space, and back.
    public float4x4 viewProjection;
    public float4x4 inverseViewProjection;
    public float3 eye;
};

// The world position a point of a depth image at uv and depth d stands for.
public float3 screenWorld(ScreenCamera camera, float2 uv, float d)
{
    float4 world = mul(camera.inverseViewProjection, float4(uv * 2.0 - 1.0, d, 1.0));
    return world.xyz / world.w;
}

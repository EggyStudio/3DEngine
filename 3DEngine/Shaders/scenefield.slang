// The scene's distance field as the passes that read it see it. Cascades of cells around the
// camera, each twice as coarse and as wide as the one before, and after them the far cascade where
// the program asks for one, its cells as wide as its reach takes, hold how far each cell's middle
// is from the nearest surface of the meshes that cast shadows, below zero inside a mesh with an
// inside, exact within a few cells of a surface and held at that many beyond. They lie one after
// another along z in one texture, so a pass binds the field once, and a cascade not yet built has a
// cell size of 0 and is passed over.
module scenefield;

// The field's reads and marches, the RadianceCascades module's.
import rc_field_read;

// A 3D image a pass reads the field, its colors or the indirect light through, sampled between
// texels at a level or a texel loaded as it is. A pass that binds its images with their samplers
// passes them as they are, and the model pass, which binds its images apart from a few samplers
// they share, since a stage may have no more than sixteen samplers on Metal, passes a SplitVolume.
public interface IVolume
{
    public float4 sampleAt(float3 uvw, float lod);
    public float4 loadAt(int3 texel);
}

public extension Sampler3D : IVolume
{
    public float4 sampleAt(float3 uvw, float lod) { return this.SampleLevel(uvw, lod); }
    public float4 loadAt(int3 texel) { return this.Load(int4(texel, 0)); }
}

// An image and the sampler it is read through, bound apart.
public struct SplitVolume : IVolume
{
    public Texture3D image;
    public SamplerState sampler;

    public __init(Texture3D image, SamplerState sampler)
    {
        this.image = image;
        this.sampler = sampler;
    }

    public float4 sampleAt(float3 uvw, float lod) { return image.SampleLevel(sampler, uvw, lod); }
    public float4 loadAt(int3 texel) { return image.Load(int4(texel, 0)); }
}

// The field with the second plane a cell keeps where two double-sided faces lie as near it, which
// the split's rays read (fieldDistanceSheetIn).
public interface ISheetVolume : IVolume
{
    public float3 secondAt(int3 texel);
}

// The field and the image of the second planes, bound apart.
public struct SheetVolume : ISheetVolume
{
    public Sampler3D field;
    public Texture3D second;

    public __init(Sampler3D field, Texture3D second)
    {
        this.field = field;
        this.second = second;
    }

    public float4 sampleAt(float3 uvw, float lod) { return field.SampleLevel(uvw, lod); }
    public float4 loadAt(int3 texel) { return field.Load(int4(texel, 0)); }
    public float3 secondAt(int3 texel) { return second.Load(int4(texel, 0)).xyz; }
}

public struct FieldCascade
{
    // xyz: the place of the cascade's corner against the frame's origin (RenderOrigin), its first
    // cell's least corner. w: the width of a cell, or 0 for a cascade not yet built.
    public float4 originAndCell;
};

public struct SceneFieldInfo
{
    // x: how many cascades the texture holds, 0 where the field is off. y: the cells along each
    // side of a cascade. z: how many cells from a surface the distances are exact. w: the far
    // cascade's place, the last, or 0 where there is none.
    public float4 counts;
    public FieldCascade cascades[9];
    // xyz: the eye the cascades lie around this frame, which their outer bands keep clear of
    // (bandHold). w: unused.
    public float4 eye;
};

// Whether the field holds anything to read.
public bool fieldOn(SceneFieldInfo info)
{
    return info.counts.x > 0.5;
}

// Cascade c's corner and the width of its cell.
public float4 cascadeAt(SceneFieldInfo info, int c)
{
    return info.cascades[c].originAndCell;
}

// The cells of the field's last cascade's outer band, across which a pass that reads the field's
// distances fades to what it gives where the field holds nothing (fieldHold).
public static const float HoldBand = 8.0;

// The cells an outer band ends short of the eye on a side the eye stands near (bandHold).
public static const float EyeClear = 6.0;

// How far into cascade c's outer band a point `cell` lies, in its cells, as a share of the band, 1
// at the band's inner edge and beyond and 0 at the side, `margin` cells off each side. On a side
// the eye stands near, the band ends EyeClear cells short of it, or is none and the light steps at
// the side. A cascade lies around the eye, its middle on the grid point of SceneFieldPlan.SnapCells
// nearest it, so the eye stands half the cascade less half those cells from a side at the nearest,
// past a band of eight and EyeClear, and this holds the band whole but for a cascade laid about
// another point, as one held ahead of the eye is (SetSceneFieldAhead). The side the eye stands near
// lies behind it there, where no surface it sees lies, or level with it where it looks up or down,
// and the step stands in view. With the last cascade's band across the side behind an eye standing
// near it, a closed room's walls take the sky's light wherever the band reaches them
// (CascadeEdgeTests).
public float bandHold(SceneFieldInfo info, int c, float3 cell, float band, float margin)
{
    float4 oc = cascadeAt(info, c);
    float3 eye = (info.eye.xyz - oc.xyz) / oc.w;
    float3 low = clamp(eye - margin - EyeClear, 0.0, band);
    float size = info.counts.y;
    float3 high = clamp(size - eye - margin - EyeClear, 0.0, band);
    float3 held = saturate(min((cell - margin) / max(low, 1e-3), (size - cell - margin) / max(high, 1e-3)));
    return min(min(held.x, held.y), held.z);
}

// How much of what the field holds at p a pass takes, all of it inside the field's cascades,
// falling to none across the outer band (HoldBand) of the coarsest one built, kept clear of the
// eye (bandHold), and none past it, so a pass that reads the field to its edge, as the occlusion
// from it, the sun's contact shadows or a glow light's march, fades there rather than stepping.
// Taken from the last cascade whether built or not, it reads none while the last is not built, and
// a turn of a few pixels shifts the floor's light across an emissive block's penumbra
// (GlowPenumbraTests).
public float fieldHold(SceneFieldInfo info, float3 p)
{
    int c = fieldCoarsestBuilt(info, int(info.counts.x) - 1);
    if (c < 0)
        return 0.0;
    float4 oc = cascadeAt(info, c);
    return bandHold(info, c, (p - oc.xyz) / oc.w, HoldBand, 1.0);
}

// The coarsest built cascade no coarser than `upTo`, or -1 where none is built, as in an app's
// first frames, where the field builds its cascades finest first as many a frame as its budget
// allows.
public int fieldCoarsestBuilt(SceneFieldInfo info, int upTo)
{
    [loop]
    for (int i = min(upTo, int(info.counts.x) - 1); i >= 0; i--)
        if (cascadeAt(info, i).w > 0.0)
            return i;
    return -1;
}

// The finest built cascade p lies in, at least margin cells inside its sides, or -1 for none.
public int fieldCascade(SceneFieldInfo info, float3 p, float margin)
{
    float3 cells;
    return fieldCascadeCells(info, p, margin, cells);
}

// The cascade fieldCascade picks for p, with p in that cascade's cells from its corner, or -1 and
// no cells where none holds it.
public int fieldCascadeCells(SceneFieldInfo info, float3 p, float margin, out float3 cells)
{
    int count = int(info.counts.x);
    cells = float3(0.0);
    for (int i = 0; i < count; i++)
    {
        float4 oc = cascadeAt(info, i);
        if (oc.w <= 0.0)
            continue;
        float3 cell = (p - oc.xyz) / oc.w;
        float size = info.counts.y;
        if (all(cell >= margin) && all(cell <= size - margin))
        {
            cells = cell;
            return i;
        }
    }
    return -1;
}

// A field of no second planes, for the reads and marches that take the cells' blend alone.
struct NoSecond<V : IVolume> : ISheetVolume
{
    V field;

    __init(V field) { this.field = field; }

    float4 sampleAt(float3 uvw, float lod) { return field.sampleAt(uvw, lod); }
    float4 loadAt(int3 texel) { return field.loadAt(texel); }
    float3 secondAt(int3 texel) { return 0.0; }
}

// The field as the module's reads and marches take it (IFieldVolume), over the images a pass binds
// and the table of its cascades, the cascades laid one after another along z.
public struct FieldOf<S : ISheetVolume> : IFieldVolume
{
    S field;
    SceneFieldInfo info;

    public __init(S field, SceneFieldInfo info)
    {
        this.field = field;
        this.info = info;
    }

    public int cascadeOf(float3 p, float margin) { return fieldCascade(info, p, margin); }

    public float4 cornerAndCell(int cascade) { return info.cascades[cascade].originAndCell; }
    public int size() { return int(info.counts.y); }

    public float4 between(int cascade, float3 cells)
    {
        float size = info.counts.y;
        return field.sampleAt(float3(cells.xy / size, (cells.z + float(cascade) * size) / (size * info.counts.x)), 0);
    }

    public float4 cellAt(int cascade, int3 cell) { return field.loadAt(int3(cell.xy, cell.z + cascade * int(info.counts.y))); }
    public float3 secondAt(int cascade, int3 cell) { return field.secondAt(int3(cell.xy, cell.z + cascade * int(info.counts.y))); }
}

// One cascade of the field as the module's reads take it (IFieldVolume), its corner and cell and
// the field's counts as the read was given them, so no table of the cascades is copied into a
// thread's own memory to be indexed there.
struct CascadeRead<S : ISheetVolume> : IFieldVolume
{
    S field;
    float4 oc;
    float4 counts;
    int index;

    __init(S field, float4 oc, float4 counts, int index)
    {
        this.field = field;
        this.oc = oc;
        this.counts = counts;
        this.index = index;
    }

    int cascadeOf(float3 p, float margin) { return index; }
    float4 cornerAndCell(int cascade) { return oc; }
    int size() { return int(counts.y); }

    float4 between(int cascade, float3 cells)
    {
        float size = counts.y;
        return field.sampleAt(float3(cells.xy / size, (cells.z + float(cascade) * size) / (size * counts.x)), 0);
    }

    float4 cellAt(int cascade, int3 cell) { return field.loadAt(int3(cell.xy, cell.z + cascade * int(counts.y))); }
    float3 secondAt(int cascade, int3 cell) { return field.secondAt(int3(cell.xy, cell.z + cascade * int(counts.y))); }
}

// The distance from p to the nearest surface in cascade i, in world units, blended between the
// eight cells around it, each read no nearer a side than half a cell, so cascades stacked in the
// texture do not bleed into each other. A double-sided face is held below zero within half a cell
// either side where the cells around keep its plane (sheetOf, as field_resolve.slang keeps it), as
// every reader but the split's rays takes the field (fieldDistanceSheetIn), so a march meets a
// sheet wherever it lies between the cells' middles.
public float fieldDistanceIn<V : IVolume>(V field, SceneFieldInfo info, int i, float3 p)
{
    return fieldDistanceIn(CascadeRead<NoSecond<V>>(NoSecond<V>(field), info.cascades[i].originAndCell, info.counts, i), i, p);
}

// The distance fieldDistanceIn reads in cascade i, at a point given in the cascade's cells as
// fieldCascadeCells gives them, so a march reads the cascade it picked without working the cells
// out again. Picked a cell or more inside every side, they lie where the module's read holds a
// point as it is, half a cell from each side, and the two read the same.
public float fieldDistanceAtCells<V : IVolume>(V field, SceneFieldInfo info, int i, float3 cells)
{
    float4 oc = info.cascades[i].originAndCell;
    float4 read = CascadeRead<NoSecond<V>>(NoSecond<V>(field), oc, info.counts, i).between(i, cells);
    return read.r - 0.5 * oc.w * saturate(length(read.yzw));
}

// The distance from p to the nearest surface in cascade i as the split's rays take it, the cells'
// blend or p's distance from the plane of a double-sided face the cell it lies in keeps, held a
// quarter of a cell either side, where nearer. So a ray meets a sheet thinner than a cell at its
// plane from either side wherever it lies between the cells' middles, where the cells' blend holds
// it no nearer than half a cell, and two sheets two cells apart leave the cells between them open,
// where held within half a cell either side every cell between them would read a surface and a ray
// leaving a point there would meet a wall at its start. The split's rays alone take it, since
// where each sample reads the plane the model pass's march costs more even with no sheet near. A
// cell where a second double-sided face of another way passes near, as where two walls cross, keeps
// its plane too.
public float fieldDistanceSheetIn<S : ISheetVolume>(S field, SceneFieldInfo info, int i, float3 p)
{
    return fieldDistanceSheetIn(CascadeRead<S>(field, info.cascades[i].originAndCell, info.counts, i), i, p);
}

// Whether the cell of cascade i that p lies in keeps the plane of a double-sided face (sheetOf, as
// field_resolve.slang keeps it), with the way of the nearer of the two it may keep and how far p
// lies from it along that way.
public bool sheetIn<S : ISheetVolume>(S field, SceneFieldInfo info, int i, float3 p, out float3 way, out float off)
{
    float4 oc = info.cascades[i].originAndCell;
    float size = info.counts.y;
    int3 at = int3(min(floor(clamp((p - oc.xyz) / oc.w, 0.5, size - 0.5)), size - 1.0));
    int3 texel = int3(at.xy, at.z + i * int(size));
    float3 local = p - (oc.xyz + (float3(at) + 0.5) * oc.w);
    float3 first = field.loadAt(texel).yzw, other = field.secondAt(texel);
    float3 sheet = sheetDistance(other, local, oc.w) < sheetDistance(first, local, oc.w) ? other : first;
    float kept = length(sheet);
    way = kept < 0.5 ? float3(0.0) : sheet / kept;
    off = dot(local, way) - (kept - SheetLength) * oc.w;
    return kept >= 0.5;
}

// The distance from p to the nearest surface, from the finest cascade around it, or far where none
// holds it.
public float fieldDistance<V : IVolume>(V field, SceneFieldInfo info, float3 p)
{
    int i = fieldCascade(info, p, 1.0);
    return i < 0 ? 1e6 : fieldDistanceIn(field, info, i, p);
}

// The way out from the nearest surface at p, the field's gradient across half a cell, or up where
// the field is flat or holds nothing there.
public float3 fieldNormal<V : IVolume>(V field, SceneFieldInfo info, float3 p)
{
    int i = fieldCascade(info, p, 1.5);
    if (i < 0)
        return float3(0, 1, 0);
    float e = info.cascades[i].originAndCell.w * 0.5;
    float3 g = float3(
        fieldDistanceIn(field, info, i, p + float3(e, 0, 0)) - fieldDistanceIn(field, info, i, p - float3(e, 0, 0)),
        fieldDistanceIn(field, info, i, p + float3(0, e, 0)) - fieldDistanceIn(field, info, i, p - float3(0, e, 0)),
        fieldDistanceIn(field, info, i, p + float3(0, 0, e)) - fieldDistanceIn(field, info, i, p - float3(0, 0, e)));
    float length2 = dot(g, g);
    return length2 > 1e-12 ? g * rsqrt(length2) : float3(0, 1, 0);
}

// The way out from the nearest surface at p as the split's rays take the field
// (fieldDistanceSheetIn). Where the nearest is a double-sided face whose plane p's cell keeps, it
// is the plane's way toward the side p lies on, its own way on the plane, since across a sheet the
// gradient of its distance cancels.
public float3 fieldNormalSheet<S : ISheetVolume>(S field, SceneFieldInfo info, float3 p)
{
    int i = fieldCascade(info, p, 1.5);
    if (i < 0)
        return float3(0, 1, 0);
    float4 oc = info.cascades[i].originAndCell;
    float d = fieldDistanceSheetIn(field, info, i, p);
    [branch]
    if (d < oc.w * 0.75)
    {
        float3 way;
        float off;
        if (sheetIn(field, info, i, p, way, off) && abs(off) - SheetHalf * oc.w <= d + 1e-4 * oc.w)
            return off >= 0.0 ? way : -way;
    }
    float e = oc.w * 0.5;
    float3 g = float3(
        fieldDistanceSheetIn(field, info, i, p + float3(e, 0, 0)) - fieldDistanceSheetIn(field, info, i, p - float3(e, 0, 0)),
        fieldDistanceSheetIn(field, info, i, p + float3(0, e, 0)) - fieldDistanceSheetIn(field, info, i, p - float3(0, e, 0)),
        fieldDistanceSheetIn(field, info, i, p + float3(0, 0, e)) - fieldDistanceSheetIn(field, info, i, p - float3(0, 0, e)));
    float length2 = dot(g, g);
    return length2 > 1e-12 ? g * rsqrt(length2) : float3(0, 1, 0);
}

// How near the distance's growth along a ray at its start must run to its growth at the march's
// hit, and how many cells the start may read off the plane of the face there and lie behind it, for
// the face to be the one the ray leaves (fieldLeaves).
static const float LeavesAlike = 0.1, LeavesOff = 0.25, LeavesBehind = 0.5;

// Whether the face a march from origin along way comes within the band of at t (MarchHit) is the
// one the ray started beside and leaves, not one it meets. The distance grows along the ray there
// and as much at the ray's start, and the start reads as far off a face as it lies off this one's
// plane, next to no way behind it, half a cell at most, since wider cells read the distance to a
// face short. A ray that stepped across a wall thinner than a cell started farther behind the side
// it came out on, and beside a wall's foot the distance grows otherwise. Every distance is read
// through the cascade that holds the hit.
public bool fieldLeaves<S : ISheetVolume>(S field, SceneFieldInfo info, float3 origin, float3 way, float t)
{
    float3 p = origin + way * t;
    int i = fieldCascade(info, p, 1.0);
    if (i < 0)
        return false;
    float cell = info.cascades[i].originAndCell.w;
    float3 ahead = 0.5 * cell * way;
    float along = (fieldDistanceSheetIn(field, info, i, p + ahead) - fieldDistanceSheetIn(field, info, i, p - ahead)) / cell;
    float behind = fieldDistanceSheetIn(field, info, i, p) - along * t;
    if (along <= 0.0 || behind < -LeavesBehind * cell)
        return false;
    float there = (fieldDistanceSheetIn(field, info, i, origin + ahead) - fieldDistanceSheetIn(field, info, i, origin - ahead)) / cell;
    return abs(there - along) < LeavesAlike && abs(fieldDistanceSheetIn(field, info, i, origin) - behind) < LeavesOff * cell;
}

// Where a ray from origin along way first comes within a tenth of a cell of a surface between
// tMin and tMax, through the finest cascade that holds each point along it, or -1 where it reaches
// tMax first or leaves every cascade.
public float traceField<V : IVolume>(V field, SceneFieldInfo info, float3 origin, float3 way, float tMin, float tMax)
{
    return traceField(FieldOf<NoSecond<V>>(NoSecond<V>(field), info), origin, way, tMin, tMax);
}

// The share of light a cell painted with alpha lets pass a unit of its surface's depth, 0 for a
// solid surface's cell or one no surface painted.
public float lightThroughOf(float alpha)
{
    return alpha > 0.25 ? saturate(2.0 * (1.0 - alpha)) : 0.0;
}

// The width of a cell of the finest built cascade around p, or 0 where none holds it.
public float fieldCell(SceneFieldInfo info, float3 p)
{
    int i = fieldCascade(info, p, 1.0);
    return i < 0 ? 0.0 : cascadeAt(info, i).w;
}

// The way a face looks from its eight bits (wayCode, the RadianceCascades module's), four along
// each side of the octahedron the sphere is folded onto, enough to tell faces that look apart from
// faces that meet square.
public float3 faceWay(uint bits)
{
    float2 o = (float2(float(bits & 15u), float((bits >> 4) & 15u)) + 0.5) / 16.0 * 2.0 - 1.0;
    float3 n = float3(o, 1.0 - abs(o.x) - abs(o.y));
    if (n.z < 0.0)
        n.xy = (1.0 - abs(n.yx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return normalize(n);
}

// A face's gloss in the bits above its way in a cell of the faces image, its roughness in bits 8 to
// 15 and its metallic share in bits 16 to 23, each in 255ths, with bit 24 set, painted by the
// triangle that painted the cell's color. And the gloss back from the bits, a roughness of a half
// and no metal, a material's default, where no gloss painted the cell, as a shape stamped over the
// field.
public uint glossBits(float roughness, float metallic)
{
    uint2 bytes = uint2(saturate(float2(roughness, metallic)) * 255.0 + 0.5);
    return (bytes.x << 8) | (bytes.y << 16) | (1u << 24);
}

public float2 faceGloss(uint bits)
{
    return (bits & (1u << 24)) != 0u ? float2(float((bits >> 8) & 255u), float((bits >> 16) & 255u)) / 255.0 : float2(0.5, 0.0);
}

// Where the light swept through the scene field's cells lies this frame (gi_sweep.slang), and the
// mean of it a point in the air takes.
module swept;

import rc_sweep;

public struct SweptCells
{
    // The least corner of each cascade counted in its cells from the world's origin, and as it lay
    // in the turn it had before.
    public int4 corner[4];
    public int4 before[4];
    // Where its light lies against the frame's origin, at the corner before where the first one's w
    // says that it moves in the next turn, and the width of a cell in w.
    public float4 lies[4];
};

// The swept light's mean over the sphere at a point in the air, from the finest of the cascades
// that holds it, each as many cells a side as size, or false past them all. The six sums of a cell
// weigh a way by the sum of its three parts, one and a half on the mean, so together they are the
// mean times 6 pi.
public bool sweptAirAt(StructuredBuffer<uint> total, SweptCells cells, int cascades, int size, float3 p, out float3 light)
{
    light = float3(0.0);
    for (int c = 0; c < cascades; c++)
    {
        float4 lies = cells.lies[c];
        int3 cell = int3(floor((p - lies.xyz) / lies.w));
        if (any(cell < 0) || any(cell >= size))
            continue;
        cell = (cell + (cells.corner[c].w != 0 ? cells.before[c].xyz : cells.corner[c].xyz)) & (size - 1);
        int at = 6 * (((c * size + cell.z) * size + cell.y) * size + cell.x);
        for (int side = 0; side < 6; side++)
            light += lightOf(total[at + side]);
        light /= 6.0 * 3.14159265;
        return true;
    }
    return false;
}

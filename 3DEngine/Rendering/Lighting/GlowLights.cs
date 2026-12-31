using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine;

/// <summary>
/// The small emissive surfaces, which global illumination carries as lights of their own rather
/// than by the rays that meet them, which they are and their boxes as <c>glow.slang</c>'s
/// <c>GlowLight</c> reads them in the lights of global illumination.
/// </summary>
/// <remarks>
/// <para>
/// The split's rays meet a small emitter seldom and take it for a whole way of the sky where they
/// do. Carried as a light, its light reaches a surface in closed form from the faces of its box.
/// </para>
/// <para>
/// Each pixel takes it in the model pass by marching the field to the halves of each face of the
/// four brightest lights in reach, a soft shadow from the field's distances. A split ray's hit
/// takes the brightest and the rest as one group shadowed as its brightest is, so the walls a lamp
/// lights reflect its light on, at two marches a hit, since every lamp in reach of a hit is weighed
/// and marched to at every ray of every point, and its light reaches the window only after the
/// bounce. Emitters square to the axes that touch and emit the same light are one light, so a stack
/// of emissive blocks is not four lights each hidden by the others. The field marks the cells such
/// an emitter paints, so a ray that meets it does not take its light a second time.
/// </para>
/// <para>
/// An emitter is carried where its box's longest side in the world is no more than
/// <see cref="LongestCells"/> cells of the field's first cascade, which do not change while it
/// stands still, so the field's mark holds
/// between its builds. A mesh of many separate emitters is cut into its parts, its triangles joined
/// where they share a corner, and is carried where each part is, each a light of its own
/// (<see cref="PartsOf"/>). Its light reaches as far as a surface there takes a 300th of the light
/// it emits, the share below, or a 300th of what a surface takes four cells of the first cascade
/// from it where that is further, as for a lamp's small bulb. The <see cref="Most"/>
/// carried emitters that send the most about the eye, each one's light over its squared distance
/// from the eye, are lights each frame, and one past them lights nothing a ray carries to a floor,
/// its cells marked all the same, so a level of more lamps than that lights only those. The field
/// marks a mesh whole, so a mesh of many parts past them lights none of the ground around those
/// parts.
/// </para>
/// </remarks>
internal static class GlowLights
{
    /// <summary>How many carried emitters are lights at most, those that send the most about the eye, as <c>MostGlowLights</c> in <c>glow.slang</c>, which a test holds to this.</summary>
    public const int Most = 64;

    /// <summary>The uint4 values of a bit a place ahead of the lights, saying which places hold the frame before's light (<c>GlowKeptVectors</c>).</summary>
    public const int KeptVectors = (Most + 127) / 128;

    /// <summary>The bytes of a light, its middle and reach, its three half sides and its light.</summary>
    public const int Bytes = 80;

    /// <summary>
    /// Where the lights start in the lights of global illumination, after the sun, the sky, the
    /// counts and the lamps, their count first.
    /// </summary>
    public const int Offset = 64 + 16 * 64;

    /// <summary>
    /// The bytes ahead of the lights, the count and the least corner of the box every light's
    /// reach lies in, the box's most corner, and a bit a place saying whether it holds the frame
    /// before's light (<c>GlowLightsHead</c>).
    /// </summary>
    public const int Head = 32 + KeptVectors * 16;

    /// <summary>The bytes the count, the box and the lights take.</summary>
    public const int Size = Head + Most * Bytes + Most * 4;

    // Where the reaches the eye can see lie, one float a light, after the lights.
    private const int SeenAt = Head + Most * Bytes;

    // The light a surface at the reach takes from one, a 300th of the light it emits, past which
    // the light is let go, over a quarter of the box's surface as the box's mean face seen from
    // afar. A share of its own light, so every light keeps the same share of its light whatever its
    // brightness, where a light let go at a fixed level reaches less far the dimmer it is, and six
    // emitters of a sixth of one's light each less far still, so a closed room lit by six takes
    // far less light than one lit by one (GlowLightsTests).
    private const float Faint = 1f / 300;

    // How far from an emitter, in cells of the field's first cascade, a surface's light is the one
    // the reach is measured against where that reaches further than the emitter's own light does.
    // An emitter smaller than the probes resolve lights the surfaces about it as a point does, its
    // light falling with the square of the distance, so a reach measured against its own light
    // alone lies a few of its widths from it, short of the floor under a lamp's bulb however
    // bright it burns, and one measured here lies past it.
    private const float MeasuredAt = 4;

    // The share of white that a light's light on a white surface falls to, as the screen shows it,
    // where the pixels let go of it. It is not seen to go there, and one that grows with the
    // exposure comes out of nothing.
    private const float Unseen = 1f / 1024;

    /// <summary>
    /// The most cells of the field's first cascade a carried emitter's box is long.
    /// </summary>
    public const int LongestCells = 16;

    /// <summary>
    /// Whether an instance emitting <paramref name="emission"/> is carried as lights, every part of
    /// its mesh carried as <see cref="Carries(Vector3, SceneFieldPlan.Box, Matrix4x4, float)"/> carries a box.
    /// </summary>
    public static bool Carries(Vector3 emission, IReadOnlyList<Part> parts, Matrix4x4 world, float firstCell)
    {
        if (parts.Count == 0) return false;
        foreach (var part in parts)
            if (!Carries(emission, part.Box, world, firstCell)) return false;
        return true;
    }

    /// <summary>
    /// A part of an emitter's mesh, the box around its triangles in the mesh's space, which of the
    /// box's faces its triangles lie on (<see cref="Light.Faces"/>), and its surface over theirs.
    /// </summary>
    internal readonly record struct Part(SceneFieldPlan.Box Box, float Share, int Faces = 0);

    /// <summary>
    /// The parts of a mesh, its triangles joined where they share a corner, from its corners three a
    /// triangle in its own space, or the mesh whole, <paramref name="box"/> with
    /// <paramref name="share"/>, where its triangles are all joined or it has none.
    /// </summary>
    /// <remarks>
    /// A mesh may hold many small emitters apart from one another in a box as wide as the land,
    /// which taken whole is too large to be carried, so the ground beside each emitter would take
    /// its light through the split's rays alone, which meet it seldom. Cut into parts, each group
    /// of triangles that share a corner is an emitter of its own.
    /// </remarks>
    public static Part[] PartsOf(Vector3[]? corners, SceneFieldPlan.Box box, float share)
    {
        Part[] whole = [new Part(box, share)];
        if (corners is not { Length: >= 6 }) return whole;
        var triangles = corners.Length / 3;
        var parent = new int[triangles];
        for (int i = 0; i < triangles; i++) parent[i] = i;
        int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        // Corners are the same where they lie within a hundred thousandth of the mesh's size.
        var size = MathF.Max((box.Max - box.Min).Length(), 1e-6f);
        var scale = 1e5f / size;
        var first = new Dictionary<(int, int, int), int>();
        for (int c = 0; c < triangles * 3; c++)
        {
            var p = (corners[c] - box.Min) * scale;
            var key = ((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z));
            if (first.TryGetValue(key, out var other)) parent[Root(c / 3)] = Root(other);
            else first[key] = c / 3;
        }
        var groups = new Dictionary<int, (Vector3 Min, Vector3 Max, double Area)>();
        for (int t = 0; t < triangles; t++)
        {
            var (a, b, c) = (corners[t * 3], corners[t * 3 + 1], corners[t * 3 + 2]);
            var root = Root(t);
            var (min, max, area) = groups.TryGetValue(root, out var group) ? group : (new Vector3(float.MaxValue), new Vector3(float.MinValue), 0);
            groups[root] = (Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c))), Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c))), area);
        }
        // The surface each part sends its light out of its box from, its triangles facing away from
        // the box's middle, as a lantern's glass of two layers sends out from the outer alone, the
        // inner facing in and its light kept in the glass, as the path-traced reference keeps it.
        var outward = new Dictionary<int, double>();
        for (int t = 0; t < triangles; t++)
        {
            var (a, b, c) = (corners[t * 3], corners[t * 3 + 1], corners[t * 3 + 2]);
            var root = Root(t);
            var (min, max, _) = groups[root];
            var normal = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(normal, (a + b + c) / 3 - (min + max) / 2) >= 0)
                outward[root] = outward.GetValueOrDefault(root) + normal.Length() / 2;
        }
        foreach (var root in outward.Keys)
            groups[root] = groups[root] with { Area = outward[root] };
        // A mesh of one piece with depth is one part whose faces its triangles name, as two faces of
        // a block handed as one mesh emit from those two and not from the box's six. A flat one is
        // taken whole, lighting both its sides, as the path-traced reference takes a triangle's
        // emission from either side.
        if (groups.Count == 1 && groups.Values.First() is var (lowest, highest, _) && highest - lowest is var extent
            && MathF.Min(extent.X, MathF.Min(extent.Y, extent.Z)) < 0.01f * MathF.Max(extent.X, MathF.Max(extent.Y, extent.Z)))
            return whole;

        // Which faces of its box each part's triangles send their light out of, each triangle facing
        // out of the box naming the face its normal leans toward most, so a lantern's upright panels
        // name its four sides and not its top and bottom, which send nothing, and a triangle facing
        // into the box naming none.
        var faces = new Dictionary<int, int>();
        for (int t = 0; t < triangles; t++)
        {
            var root = Root(t);
            var (a, b, c) = (corners[t * 3], corners[t * 3 + 1], corners[t * 3 + 2]);
            var normal = Vector3.Cross(b - a, c - a);
            var (min, max, _) = groups[root];
            if (normal.LengthSquared() <= 1e-24f || Vector3.Dot(normal, (a + b + c) / 3 - (min + max) / 2) < 0) continue;
            var k = MathF.Abs(normal.X) >= MathF.Abs(normal.Y) && MathF.Abs(normal.X) >= MathF.Abs(normal.Z) ? 0 : MathF.Abs(normal.Y) >= MathF.Abs(normal.Z) ? 1 : 2;
            faces[root] = faces.GetValueOrDefault(root) | 1 << (2 * k + (normal[k] > 0 ? 1 : 0));
        }
        // A part whose triangles all face in, as a lantern's inner layer lying apart from its outer,
        // sends nothing out of its box and is no light of its own, unless every part faces in.
        var sending = groups.Where(g => outward.ContainsKey(g.Key)).ToList();
        return [.. (sending.Count > 0 ? sending : [.. groups]).Select(g =>
        {
            var (min, max, area) = g.Value;
            var box = new SceneFieldPlan.Box(min, max);
            var mask = faces.GetValueOrDefault(g.Key, All);
            var surface = FacesSurface(max - min, mask);
            return new Part(box, surface <= 1e-12f ? 1 : (float)Math.Clamp(area / surface, 0.05, 1), mask == All ? 0 : mask);
        })];
    }

    // Every face of a box, a bit a face, two an axis, the side toward the axis's way the higher.
    private const int All = 63;

    // The surface of the faces of a box of this size the bits name.
    private static float FacesSurface(Vector3 size, int faces)
    {
        float surface = 0;
        for (int k = 0; k < 3; k++)
        {
            var face = size[(k + 1) % 3] * size[(k + 2) % 3];
            surface += ((faces >> (2 * k)) & 1) * face + ((faces >> (2 * k + 1)) & 1) * face;
        }
        return surface;
    }

    // The faces the bits name seen from the other side of the box, as a mesh drawn from both sides emits.
    private static int Mirrored(int faces) => ((faces & 0b010101) << 1) | ((faces & 0b101010) >> 1);

    /// <summary>
    /// Whether an instance emitting <paramref name="emission"/> is carried as a light, its box in
    /// the world at most <see cref="LongestCells"/> cells of the first cascade long.
    /// </summary>
    public static bool Carries(Vector3 emission, SceneFieldPlan.Box box, Matrix4x4 world, float firstCell)
    {
        if (emission is { X: <= 0, Y: <= 0, Z: <= 0 }) return false;
        var size = box.Max - box.Min;
        var longest = MathF.Max(size.X * new Vector3(world.M11, world.M12, world.M13).Length(),
            MathF.Max(size.Y * new Vector3(world.M21, world.M22, world.M23).Length(), size.Z * new Vector3(world.M31, world.M32, world.M33).Length()));
        return longest <= LongestCells * firstCell;
    }

    /// <summary>A light as it is written, the middle of its box, half its side along each of the box's axes, its light and its surface over its box's.</summary>
    /// <remarks>
    /// <see cref="Faces"/> names which faces of its box emit, a bit a face, two an axis of
    /// <see cref="X"/>, <see cref="Y"/> and <see cref="Z"/>, the side the axis points to the higher,
    /// or 0 for every face, its surface spread over them by <see cref="Share"/>, so a box that emits
    /// from its top and one side lights the ground before that side by the whole of the side's
    /// light, where its surface spread over all six faces would give the ground a third of it.
    /// </remarks>
    internal readonly record struct Light(Vector3 Middle, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Glow, float Share, int Faces = 0)
    {
        /// <summary>
        /// Its middle in world numbers, in floats, worked from the world matrices as they are, which
        /// the lights are known by from frame to frame (<see cref="GlowPlaces"/>) and written with
        /// for the lights' signature, the same wherever the frame's origin stands, where
        /// <see cref="Middle"/> takes a place against the origin the lights were gathered against.
        /// </summary>
        public Vector3 Key { get; init; } = Middle;

        /// <summary>
        /// What of its box is seen from a point far from it as a mean over the ways to it, a
        /// quarter of the surface that emits.
        /// </summary>
        public float MeanFace => FacesSurface(new Vector3(X.Length(), Y.Length(), Z.Length()), Faces == 0 ? All : Faces) * Share;

        /// <summary>How far its box's corners lie from its middle.</summary>
        public float Radius => MathF.Sqrt(X.LengthSquared() + Y.LengthSquared() + Z.LengthSquared());
    }

    /// <summary>
    /// Writes the lights the carried emitters among <paramref name="drawn"/> make, those that send
    /// the most about <paramref name="eye"/>, into <paramref name="bytes"/>, the count and then
    /// each light, and gives how many there were in all, written or not.
    /// </summary>
    /// <param name="bytes">The count's and the box's bytes, <see cref="Head"/>, and the lights', <see cref="Size"/> in all.</param>
    /// <param name="drawn">The meshes the field gathered this frame.</param>
    /// <param name="eye">The window's eye, about which the lights are ranked.</param>
    /// <param name="firstCell">The width of a cell of the field's first cascade, which says which emitters are carried.</param>
    /// <param name="boxOf">The box around a mesh's vertices in its own space.</param>
    /// <param name="shareOf">A mesh's surface over its box's, 1 for a box.</param>
    /// <param name="places">
    /// The places the lights kept the frame before, which a light still among them is written in
    /// again, or null to write them in order of their distance from the eye.
    /// </param>
    /// <param name="partsOf">The parts a mesh is cut into (<see cref="PartsOf"/>), or null to take every mesh whole.</param>
    /// <param name="origin">
    /// The frame's origin, which the lights' boxes are gathered against (<see cref="Gather"/>), their
    /// middles kept in <paramref name="places"/> for <see cref="Place"/>, those written being in
    /// world numbers.
    /// </param>
    /// <param name="exposure">
    /// What the light is multiplied by on its way to the screen, by which the pixels take a light
    /// no further than it can be seen, or null where they take each as far as it reaches. What a
    /// ray meets takes it as far as it reaches at any exposure, so the light that is kept between
    /// frames does not change with the exposure.
    /// </param>
    /// <param name="ranked">Filled with every light in the order they are ranked, or null.</param>
    public static int Write(Span<byte> bytes, IReadOnlyList<(SceneFieldPlan.Instance Instance, bool Skinned)> drawn, Vector3 eye, float firstCell,
        Func<ModelVertex[], SceneFieldPlan.Box> boxOf, Func<ModelVertex[], float> shareOf, GlowPlaces? places = null,
        Func<ModelVertex[], IReadOnlyList<Part>>? partsOf = null, RenderOrigin origin = default, float? exposure = null,
        List<Light>? ranked = null)
    {
        var lights = Gather(drawn, firstCell, boxOf, shareOf, partsOf, origin);
        // The lights ranked by what each sends about the eye, its luminance times the surface it
        // emits from over its distance from the eye squared, a cell's at least, so a bright lantern
        // down the street is lit before a faint emitter beside the eye.
        float Sent(Light light)
        {
            var luminance = 0.2126f * light.Glow.X + 0.7152f * light.Glow.Y + 0.0722f * light.Glow.Z;
            return luminance * light.MeanFace / MathF.Max(Vector3.DistanceSquared(light.Key, eye), firstCell * firstCell);
        }
        lights.Sort((a, b) => Sent(b).CompareTo(Sent(a)));
        ranked?.Clear();
        ranked?.AddRange(lights);
        var floats = MemoryMarshal.Cast<byte, float>(bytes);
        var count = Math.Min(lights.Count, Most);
        Span<int> placeOf = stackalloc int[Most];
        floats[0] = places?.Place(lights, count, placeOf) ?? count;
        // The box no light reaches past, empty where there is none, so a point outside it, as one
        // of the far land, takes no light without being weighed against each.
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        floats.Slice(SeenAt / 4, Most).Clear();
        for (int n = 0; n < count; n++)
        {
            if (places is null) placeOf[n] = n;
            var (_, x, y, z, glow, share, faces) = lights[n];
            var middle = lights[n].Key;
            places?.Note(placeOf[n], lights[n].Middle, origin);
            var (reach, seen) = Reach(lights[n], firstCell, exposure);
            floats[SeenAt / 4 + placeOf[n]] = seen;
            var light = floats.Slice(Head / 4 + placeOf[n] * Bytes / 4, Bytes / 4);
            (light[0], light[1], light[2], light[3]) = (middle.X, middle.Y, middle.Z, reach);
            (low, high) = (Vector3.Min(low, middle - new Vector3(reach)), Vector3.Max(high, middle + new Vector3(reach)));
            (light[4], light[5], light[6], light[7]) = (x.X, x.Y, x.Z, x.Length());
            (light[8], light[9], light[10], light[11]) = (y.X, y.Y, y.Z, y.Length());
            (light[12], light[13], light[14], light[15]) = (z.X, z.Y, z.Z, z.Length());
            // The share and the faces in one value, the share below 2 and twice the faces above it,
            // as glowShare and glowFaces in glow.slang read them.
            (light[16], light[17], light[18], light[19]) = (glow.X, glow.Y, glow.Z, share + 2 * faces);
        }
        (floats[1], floats[2], floats[3]) = (low.X, low.Y, low.Z);
        (floats[4], floats[5], floats[6]) = (high.X, high.Y, high.Z);
        var keptBits = MemoryMarshal.Cast<byte, uint>(bytes)[8..(Head / 4)];
        keptBits.Clear();
        if (places is not null) places.Kept.CopyTo(keptBits);
        return lights.Count;
    }

    // How far a light reaches, and how far of that the eye can see it at the exposure given. The
    // surface is four times the light's box's mean face, which a surface far from it sees, and a
    // white surface sends back what reaches it over pi. A light that is seen no further than its
    // own box lights no surface that can be seen, so its second is 0.
    private static (float Whole, float Seen) Reach(in Light light, float firstCell, float? exposure)
    {
        var surface = 4 * light.MeanFace;
        var reach = MathF.Max(MathF.Sqrt(surface / (4 * Faint)), MeasuredAt * firstCell / MathF.Sqrt(Faint));
        if (exposure is not { } shown) return (reach, reach);
        var brightest = MathF.Max(light.Glow.X, MathF.Max(light.Glow.Y, light.Glow.Z)) * shown;
        var seen = MathF.Min(reach, MathF.Sqrt(brightest * surface / (4 * MathF.PI * Unseen)));
        return (reach, seen <= light.Radius ? 0 : seen);
    }

    /// <summary>
    /// The lights <see cref="Write"/> wrote with their middles and the box about their reach taken
    /// against <paramref name="origin"/> (RenderOrigin), a place no light holds left empty. The
    /// middles are those <paramref name="places"/> kept as they were gathered against the origin,
    /// where it kept them against this one, and the box is found again about them, so a light far
    /// from the world's origin is not moved by its middle rounded to the step there.
    /// </summary>
    public static void Place(Span<byte> bytes, RenderOrigin origin, GlowPlaces? places = null)
    {
        var floats = MemoryMarshal.Cast<byte, float>(bytes);
        if (floats[0] <= 0) return;
        var kept = places?.Against == origin;
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (int n = 0; n < (int)floats[0]; n++)
        {
            var light = floats.Slice(Head / 4 + n * Bytes / 4, Bytes / 4);
            if (light[3] <= 0) continue;
            var middle = kept ? places!.Placed[n] : origin.Against(new Vector3(light[0], light[1], light[2]));
            (light[0], light[1], light[2]) = (middle.X, middle.Y, middle.Z);
            (low, high) = (Vector3.Min(low, middle - new Vector3(light[3])), Vector3.Max(high, middle + new Vector3(light[3])));
        }
        if (!kept) (low, high) = (origin.Against(new Vector3(floats[1], floats[2], floats[3])), origin.Against(new Vector3(floats[4], floats[5], floats[6])));
        (floats[1], floats[2], floats[3]) = (low.X, low.Y, low.Z);
        (floats[4], floats[5], floats[6]) = (high.X, high.Y, high.Z);
    }

    /// <summary>
    /// The lights the carried emitters among <paramref name="drawn"/> make, one for each, or, for
    /// each group of boxes square to the world's axes that touch and emit the same light, one
    /// for the group, its box around them all and its share of that box's surface what of theirs no
    /// other covers.
    /// </summary>
    /// <remarks>
    /// Four emissive blocks stacked two by two would otherwise be four lights, each marched to
    /// through the others and each emitting from the faces the others cover, so the stack would
    /// throw a ring of light that comes and goes around it. As one light of a box two blocks wide
    /// its light is the stack's.
    /// <para>
    /// The boxes are moved by each world matrix with its translation taken against
    /// <paramref name="origin"/> in doubles, so a box far from the world's origin keeps its size and
    /// its touching, where its two corners moved into the world in floats each round to the step
    /// there. Each light's <see cref="Light.Key"/> is its middle from the world matrices as they are.
    /// </para>
    /// </remarks>
    internal static List<Light> Gather(IReadOnlyList<(SceneFieldPlan.Instance Instance, bool Skinned)> drawn, float firstCell,
        Func<ModelVertex[], SceneFieldPlan.Box> boxOf, Func<ModelVertex[], float> shareOf, Func<ModelVertex[], IReadOnlyList<Part>>? partsOf = null,
        RenderOrigin origin = default)
    {
        var lights = new List<Light>();
        var square = new List<(SceneFieldPlan.Box Box, SceneFieldPlan.Box World, Vector3 Glow, float Surface, float Share, int Faces)>();
        void Add(SceneFieldPlan.Box box, Matrix4x4 w, Vector3 glow, float share, int faces = 0)
        {
            // A flat emitter, such as a single face showing above the ground around it, is a box a
            // hundredth of its size thick about its face, which lights each side by the face's
            // whole surface. A box of no thickness would leave its faces along its thin side out of
            // its light and count its surface on both sides at half, and the model pass would draw
            // the face itself dark.
            var size = box.Max - box.Min;
            var largest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            var least = 0.01f * largest;
            if (largest > 0 && MathF.Min(size.X, MathF.Min(size.Y, size.Z)) < least)
            {
                var grow = Vector3.Max(Vector3.Zero, new Vector3(least) - size) / 2;
                box = new SceneFieldPlan.Box(box.Min - grow, box.Max + grow);
                // Its two sides emit, and the edges the hundredth gives it are no faces of its own.
                if (faces == 0)
                {
                    share = MathF.Min(1, share * 2);
                    faces = 3 << (2 * (size.X <= size.Y && size.X <= size.Z ? 0 : size.Y <= size.Z ? 1 : 2));
                }
            }
            var placed = origin == RenderOrigin.Zero ? w : origin.Against(w);
            if (Square(w))
            {
                var (moved, world) = (box.Transformed(placed), box.Transformed(w));
                // A side of the box a negative scale turns to the other way names the other face.
                for (int k = 0; k < 3; k++)
                    if ((k == 0 ? w.M11 : k == 1 ? w.M22 : w.M33) < 0 && faces != 0)
                        faces = (faces & ~(3 << (2 * k))) | (((faces >> (2 * k)) & 1) << (2 * k + 1)) | (((faces >> (2 * k + 1)) & 1) << (2 * k));
                square.Add((moved, world, glow, FacesSurface(moved.Max - moved.Min, faces == 0 ? All : faces) * share, share, faces));
                return;
            }
            var (half, middle) = ((box.Max - box.Min) / 2, (box.Min + box.Max) / 2);
            lights.Add(new Light(Vector3.Transform(middle, placed), new Vector3(w.M11, w.M12, w.M13) * half.X,
                new Vector3(w.M21, w.M22, w.M23) * half.Y, new Vector3(w.M31, w.M32, w.M33) * half.Z, glow, share, faces) { Key = Vector3.Transform(middle, w) });
        }
        // A copy recorded twice, as a stereo pair's second eye or a scene drawn into two targets
        // records it, is one emitter.
        HashSet<(ModelVertex[] Vertices, Matrix4x4 World, Vector3 Emission, bool DoubleSided)>? taken = null;
        foreach (var (instance, _) in drawn)
        {
            if (instance.Emission is { X: <= 0, Y: <= 0, Z: <= 0 }) continue;
            if (!(taken ??= []).Add((instance.Vertices, instance.World, instance.Emission, instance.DoubleSided))) continue;
            var w = instance.World;
            if (partsOf?.Invoke(instance.Vertices) is { Count: > 0 } parts)
            {
                if (!Carries(instance.Emission, parts, w, firstCell)) continue;
                foreach (var part in parts)
                {
                    // A mesh drawn from both sides emits from the faces behind its triangles too.
                    var (share, faces) = (part.Share, part.Faces);
                    if (instance.DoubleSided && faces != 0)
                    {
                        var both = faces | Mirrored(faces);
                        var size = part.Box.Max - part.Box.Min;
                        share = MathF.Min(1, share * 2 * FacesSurface(size, faces) / MathF.Max(FacesSurface(size, both), 1e-12f));
                        faces = both;
                    }
                    Add(part.Box, w, instance.Emission, share, faces);
                }
                continue;
            }
            var box = boxOf(instance.Vertices);
            if (!Carries(instance.Emission, box, w, firstCell)) continue;
            Add(box, w, instance.Emission, shareOf(instance.Vertices));
        }

        // The boxes that touch, found through a grid of the largest box's size, and joined.
        var parent = Enumerable.Range(0, square.Count).ToArray();
        int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        var touching = new List<(int A, int B)>();
        if (square.Count > 1)
        {
            var size = square.Max(s => MathF.Max(s.Box.Max.X - s.Box.Min.X, MathF.Max(s.Box.Max.Y - s.Box.Min.Y, s.Box.Max.Z - s.Box.Min.Z)));
            size = MathF.Max(size, 1e-4f);
            var grid = new Dictionary<(int, int, int), List<int>>();
            (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / size), (int)MathF.Floor(p.Y / size), (int)MathF.Floor(p.Z / size));
            for (int i = 0; i < square.Count; i++)
            {
                var key = Key(square[i].Box.Min);
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = [];
                list.Add(i);
            }
            for (int i = 0; i < square.Count; i++)
            {
                var (kx, ky, kz) = Key(square[i].Box.Min);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                            if (grid.TryGetValue((kx + dx, ky + dy, kz + dz), out var near))
                                foreach (var j in near)
                                    if (j > i && Touch(square[i].Box, square[j].Box) && Vector3.DistanceSquared(square[i].Glow, square[j].Glow) < 1e-8f)
                                    {
                                        touching.Add((i, j));
                                        parent[Root(i)] = Root(j);
                                    }
            }
        }
        var covered = new Dictionary<int, float>();
        foreach (var (a, b) in touching)
            covered[Root(a)] = covered.GetValueOrDefault(Root(a)) + 2 * Contact(square[a].Box, square[b].Box);
        foreach (var group in Enumerable.Range(0, square.Count).GroupBy(Root))
        {
            // A box alone keeps its faces and share.
            if (group.Count() == 1 && square[group.Key] is var one)
            {
                var halves = (one.Box.Max - one.Box.Min) / 2;
                lights.Add(new Light((one.Box.Min + one.Box.Max) / 2, new Vector3(halves.X, 0, 0), new Vector3(0, halves.Y, 0), new Vector3(0, 0, halves.Z),
                    one.Glow, one.Share, one.Faces) { Key = (one.World.Min + one.World.Max) / 2 });
                continue;
            }
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            var (worldMin, worldMax) = (min, max);
            float surface = 0;
            foreach (var i in group)
            {
                (min, max) = (Vector3.Min(min, square[i].Box.Min), Vector3.Max(max, square[i].Box.Max));
                (worldMin, worldMax) = (Vector3.Min(worldMin, square[i].World.Min), Vector3.Max(worldMax, square[i].World.Max));
                surface += square[i].Surface;
            }
            // The union's faces that emit, each a member's that lies on the union's side there, so
            // the faces of a corner block handed face by face emit from the two that show and not
            // from the six of the box around them.
            var near = 1e-4f * MathF.Max((max - min).Length(), 1e-6f);
            var faces = 0;
            foreach (var i in group)
            {
                var (box, own) = (square[i].Box, square[i].Faces == 0 ? All : square[i].Faces);
                for (int k = 0; k < 3; k++)
                {
                    if (((own >> (2 * k)) & 1) != 0 && MathF.Abs(box.Min[k] - min[k]) <= near) faces |= 1 << (2 * k);
                    if (((own >> (2 * k + 1)) & 1) != 0 && MathF.Abs(box.Max[k] - max[k]) <= near) faces |= 1 << (2 * k + 1);
                }
            }
            if (faces == 0) faces = All;
            var share = Math.Clamp((surface - covered.GetValueOrDefault(group.Key)) / Math.Max(FacesSurface(max - min, faces), 1e-8f), 0.05f, 1);
            var half = (max - min) / 2;
            lights.Add(new Light((min + max) / 2, new Vector3(half.X, 0, 0), new Vector3(0, half.Y, 0), new Vector3(0, 0, half.Z), square[group.Key].Glow, share,
                faces == All ? 0 : faces) { Key = (worldMin + worldMax) / 2 });
        }
        return lights;
    }

    // Whether a world matrix turns nothing, so a box it moves stays square to the axes.
    private static bool Square(Matrix4x4 w)
    {
        var scale = MathF.Max(MathF.Abs(w.M11), MathF.Max(MathF.Abs(w.M22), MathF.Abs(w.M33)));
        var turned = MathF.Abs(w.M12) + MathF.Abs(w.M13) + MathF.Abs(w.M21) + MathF.Abs(w.M23) + MathF.Abs(w.M31) + MathF.Abs(w.M32);
        return turned <= 1e-5f * MathF.Max(scale, 1e-6f);
    }

    // Whether two boxes touch or overlap, within a thousandth of the smaller one's size.
    private static bool Touch(SceneFieldPlan.Box a, SceneFieldPlan.Box b)
    {
        var slack = 1e-3f * MathF.Min((a.Max - a.Min).Length(), (b.Max - b.Min).Length());
        return a.Min.X <= b.Max.X + slack && b.Min.X <= a.Max.X + slack && a.Min.Y <= b.Max.Y + slack && b.Min.Y <= a.Max.Y + slack
            && a.Min.Z <= b.Max.Z + slack && b.Min.Z <= a.Max.Z + slack;
    }

    // The area of the faces two touching boxes press together, where one's side lies on the
    // other's along an axis, or none where they overlap or meet at an edge.
    private static float Contact(SceneFieldPlan.Box a, SceneFieldPlan.Box b)
    {
        var slack = 1e-3f * MathF.Min((a.Max - a.Min).Length(), (b.Max - b.Min).Length());
        var overlap = Vector3.Max(Vector3.Zero, Vector3.Min(a.Max, b.Max) - Vector3.Max(a.Min, b.Min));
        for (int axis = 0; axis < 3; axis++)
        {
            var meet = MathF.Abs(a.Max[axis] - b.Min[axis]) <= slack || MathF.Abs(b.Max[axis] - a.Min[axis]) <= slack;
            if (meet && overlap[axis] <= slack) return overlap[(axis + 1) % 3] * overlap[(axis + 2) % 3];
        }
        return 0;
    }

    /// <summary>A mesh's surface over its box's, from its triangles' corners three a triangle in its own space, 1 where it has none.</summary>
    public static float ShareOf(Vector3[]? corners, SceneFieldPlan.Box box)
    {
        var size = box.Max - box.Min;
        var boxSurface = 2 * (size.X * size.Y + size.Y * size.Z + size.Z * size.X);
        if (corners is not { Length: >= 3 } || boxSurface <= 1e-12f) return 1;
        double area = 0;
        for (int i = 0; i + 2 < corners.Length; i += 3)
            area += Vector3.Cross(corners[i + 1] - corners[i], corners[i + 2] - corners[i]).Length() / 2;
        return (float)Math.Clamp(area / boxSurface, 0.05, 1);
    }
}

/// <summary> The place each glow light is written in, kept from frame to frame. A light among the
/// frame before's keeps its place and a new one takes the first that is free, so what the glow
/// faces' gather held of a light the frame before is found in its place as the lights move nearer
/// the eye and farther in the order they are taken in. </summary>
internal sealed class GlowPlaces
{
    private readonly Dictionary<Vector3, int> _before = [];
    private readonly Dictionary<Vector3, int> _now = [];

    /// <summary>Each place's light's middle as it was gathered against <see cref="Against"/>, which <see cref="GlowLights.Place"/> writes.</summary>
    public Vector3[] Placed { get; } = new Vector3[GlowLights.Most];

    /// <summary>The origin <see cref="Placed"/> was noted against, the last frame's that wrote its lights.</summary>
    public RenderOrigin? Against { get; private set; }

    /// <summary>Notes the middle of the light in <paramref name="place"/> as it was gathered against <paramref name="origin"/>.</summary>
    public void Note(int place, Vector3 middle, RenderOrigin origin) => (Placed[place], Against) = (middle, origin);

    /// <summary>The places whose light is the one the frame before had there, a bit a place, the first 32 in the first uint.</summary>
    public uint[] Kept { get; } = new uint[GlowLights.KeptVectors * 4];

    /// <summary>
    /// Places the first <paramref name="count"/> of <paramref name="lights"/>, each known by its
    /// middle in world numbers (<see cref="GlowLights.Light.Key"/>), in <paramref name="placeOf"/>,
    /// and gives how many places are taken up to the last.
    /// </summary>
    public int Place(List<GlowLights.Light> lights, int count, Span<int> placeOf)
    {
        Span<bool> taken = stackalloc bool[GlowLights.Most];
        Array.Clear(Kept);
        _now.Clear();
        for (int n = 0; n < count; n++)
        {
            placeOf[n] = -1;
            if (_before.TryGetValue(lights[n].Key, out var place) && !taken[place])
            {
                (placeOf[n], taken[place]) = (place, true);
                Kept[place >> 5] |= 1u << (place & 31);
            }
        }
        int free = 0, used = 0;
        for (int n = 0; n < count; n++)
        {
            if (placeOf[n] < 0)
            {
                while (taken[free]) free++;
                (placeOf[n], taken[free]) = (free, true);
            }
            _now[lights[n].Key] = placeOf[n];
            used = Math.Max(used, placeOf[n] + 1);
        }
        // A place no light took holds nothing new.
        for (int place = 0; place < used; place++)
            if (!taken[place])
                Kept[place >> 5] |= 1u << (place & 31);
        _before.Clear();
        foreach (var (middle, place) in _now) _before[middle] = place;
        return used;
    }

    /// <summary>
    /// Knows every light by its middle moved by a whole step a program moved its world by, so each
    /// light keeps its place through the move.
    /// </summary>
    public void Move(WorldStep step)
    {
        var before = _before.ToArray();
        _before.Clear();
        foreach (var (middle, place) in before) _before[step.Moved(middle)] = place;
        Against = null;
    }

    /// <summary>Lets every place go, for a frame that writes no glow light.</summary>
    public void Forget()
    {
        _before.Clear();
        Array.Clear(Kept);
        Against = null;
    }
}

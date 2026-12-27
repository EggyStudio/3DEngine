using System.Numerics;

namespace Engine;

/// <summary>
/// The boxes of the world that something changed within, kept in a list as boxes of their own, so
/// the light between two that lie apart is not taken as changed with them, and few enough for every
/// way of the split cascades' store to be held against each.
/// </summary>
internal static class ChangedBoxes
{
    /// <summary>
    /// The most boxes a build of the field reports and a frame gives the store, which holds room
    /// for as many.
    /// </summary>
    public const int Most = 16;

    /// <summary>
    /// Adds <paramref name="box"/> to <paramref name="boxes"/>, one with every box it overlaps,
    /// and joins the nearest past <paramref name="most"/> of them.
    /// </summary>
    public static void Join(List<SceneFieldPlan.Box> boxes, SceneFieldPlan.Box box, int most)
    {
        // The box around two may overlap one passed over already, so each join starts again.
        for (int k = boxes.Count - 1; k >= 0; k--)
            if (boxes[k].Overlaps(box))
            {
                box = box.With(boxes[k]);
                boxes.RemoveAt(k);
                k = boxes.Count;
            }
        boxes.Add(box);
        if (boxes.Count > most) Join(boxes, TakeNearest(boxes), most);
    }

    /// <summary>
    /// Adds <paramref name="box"/> to <paramref name="boxes"/> where none of them holds it, those
    /// it holds left out and those it overlaps kept beside it, and joins the nearest past
    /// <paramref name="most"/> of them.
    /// </summary>
    public static void Put(List<SceneFieldPlan.Box> boxes, SceneFieldPlan.Box box, int most)
    {
        for (int k = boxes.Count - 1; k >= 0; k--)
        {
            if (boxes[k].Holds(box)) return;
            if (box.Holds(boxes[k])) boxes.RemoveAt(k);
        }
        boxes.Add(box);
        if (boxes.Count > most) Put(boxes, TakeNearest(boxes), most);
    }

    /// <summary>
    /// Joins the nearest of <paramref name="boxes"/> until there are no more than
    /// <paramref name="most"/>, as <see cref="Put"/> does box by box, and leaves a list of no more
    /// as it is.
    /// </summary>
    public static void Keep(List<SceneFieldPlan.Box> boxes, int most)
    {
        if (boxes.Count <= most) return;
        var all = boxes.ToArray();
        boxes.Clear();
        foreach (var box in all) Put(boxes, box, most);
    }

    /// <summary>
    /// The one box around all of <paramref name="boxes"/>, of which there is one at least.
    /// </summary>
    public static SceneFieldPlan.Box Around(IReadOnlyList<SceneFieldPlan.Box> boxes)
    {
        var around = boxes[0];
        for (int k = 1; k < boxes.Count; k++) around = around.With(boxes[k]);
        return around;
    }

    // Takes the two boxes nearest each other out of the list and gives the box around both. The
    // nearest are the two whose common box has the least surface past their own, since as many rays
    // cross a box as its surface is large.
    private static SceneFieldPlan.Box TakeNearest(List<SceneFieldPlan.Box> boxes)
    {
        var (first, second, least) = (0, 1, float.PositiveInfinity);
        for (int a = 0; a < boxes.Count; a++)
            for (int b = a + 1; b < boxes.Count; b++)
            {
                var added = Surface(boxes[a].With(boxes[b])) - Surface(boxes[a]) - Surface(boxes[b]);
                if (added < least) (first, second, least) = (a, b, added);
            }
        var joined = boxes[first].With(boxes[second]);
        boxes.RemoveAt(second);
        boxes.RemoveAt(first);
        return joined;
    }

    // Half the surface of a box, which orders boxes as the whole of it does.
    private static float Surface(SceneFieldPlan.Box box)
    {
        var size = box.Max - box.Min;
        return size.X * size.Y + size.Y * size.Z + size.Z * size.X;
    }
}

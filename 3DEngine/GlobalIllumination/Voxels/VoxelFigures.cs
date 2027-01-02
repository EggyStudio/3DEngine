using System.Numerics;

namespace Engine;

/// <summary>
/// The figures drawn in a frame, each the meshes of one skeleton drawn at one place, cut into
/// parts that go with one bone each. A part is filled into the voxel store once as it rests, and a
/// figure that walks moves the copies of its parts alone (<see cref="VoxelMovers"/>).
/// </summary>
internal sealed class VoxelFigures
{
    /// <summary>
    /// The most parts a figure is cut into. What a cell on a copy sees of the lamps is kept for 64
    /// copies, and a ray asks each copy whose box it comes through.
    /// </summary>
    public const int MostParts = 16;

    // The frames a figure drawn no more is kept for, as long as the movers keep its parts.
    private const int KeptFrames = 600;

    /// <summary>
    /// A mesh of a figure with its look where the figure stands, how the skeleton holds it, and
    /// its joints' matrices from rest to the pose, or null for one not posed yet.
    /// </summary>
    internal readonly record struct Member(VoxelScene.Copy Of, MeshStore.Binding Binding, Matrix4x4[]? Joints);

    /// <summary>
    /// A part of a figure, the triangles of each of its meshes that go with one bone, in the space
    /// the mesh that carries it rests in.
    /// </summary>
    /// <param name="pieces">The triangles of each mesh, each with its look.</param>
    /// <param name="member">
    /// The mesh by whose joint the part goes, by its place in the figure.
    /// </param>
    /// <param name="joint">That joint.</param>
    internal sealed class Part(VoxelScene.Copy[] pieces, int member, int joint)
    {
        public VoxelScene.Copy[] Pieces { get; } = pieces;
        public int Member { get; } = member;
        public int Joint { get; } = joint;
    }

    private sealed class Figure(Member[] members)
    {
        public Member[] Members { get; } = members;
        public Part[] Parts { get; } = Cut(members);
        public long Seen { get; set; }
    }

    private readonly List<Figure> _known = [];
    private readonly List<List<Member>> _sets = [];
    private readonly Dictionary<(int[] Parents, Matrix4x4 World), int> _places = [];
    private readonly List<(Part Part, Matrix4x4 World)> _now = [];

    /// <summary>The parts of the frame's figures, each with where it is drawn.</summary>
    public IReadOnlyList<(Part Part, Matrix4x4 World)> Now => _now;

    /// <summary>
    /// Takes the posed meshes drawn in a frame. Figures of the same meshes in the same looks share
    /// their parts, so each is filled once however many are drawn.
    /// </summary>
    public void Take(IEnumerable<Member> drawn, long frame)
    {
        _now.Clear();
        _places.Clear();
        var sets = 0;
        foreach (var member in drawn)
        {
            var place = (member.Binding.Parents, member.Of.World);
            if (!_places.TryGetValue(place, out var at) || Holds(_sets[at], member.Binding))
            {
                _places[place] = at = sets++;
                if (at == _sets.Count) _sets.Add([]);
                _sets[at].Clear();
            }
            _sets[at].Add(member);
        }
        for (int s = 0; s < sets; s++)
        {
            var figure = Known(_sets[s]);
            figure.Seen = frame;
            foreach (var part in figure.Parts)
            {
                var member = _sets[s][part.Member];
                var pose = member.Joints is { } joints && part.Joint < joints.Length ? joints[part.Joint] : Matrix4x4.Identity;
                _now.Add((part, pose * member.Of.World));
            }
        }
        for (int i = _known.Count - 1; i >= 0; i--)
            if (frame - _known[i].Seen > KeptFrames) _known.RemoveAt(i);
    }

    private static bool Holds(List<Member> set, MeshStore.Binding binding)
    {
        foreach (var member in set)
            if (ReferenceEquals(member.Binding, binding)) return true;
        return false;
    }

    private Figure Known(List<Member> set)
    {
        foreach (var figure in _known)
            if (Same(figure.Members, set)) return figure;
        var made = new Figure([.. set]);
        _known.Add(made);
        return made;
    }

    private static bool Same(Member[] known, List<Member> set)
    {
        if (known.Length != set.Count) return false;
        for (int m = 0; m < known.Length; m++)
        {
            var (a, b) = (known[m].Of, set[m].Of);
            if (!ReferenceEquals(known[m].Binding, set[m].Binding) || a.Color != b.Color || a.Stands != b.Stands || a.Both != b.Both) return false;
        }
        return true;
    }

    // Cuts a figure's meshes into its parts. A triangle is in one part alone, the one most of its
    // corners go with. In two it would stand twice at rest, and a cell on one of them would lie
    // inside of the other.
    private static Part[] Cut(Member[] members)
    {
        var parents = members[0].Binding.Parents;
        var (area, middle) = (new double[parents.Length], new Vector3[parents.Length]);
        var holders = new int[members.Length][];
        for (int m = 0; m < members.Length; m++)
        {
            var (binding, indices) = (members[m].Binding, members[m].Of.Indices);
            var of = holders[m] = binding.Holders();
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                var (a, b, c) = (binding.Rest[indices[i]].Position, binding.Rest[indices[i + 1]].Position, binding.Rest[indices[i + 2]].Position);
                var third = Vector3.Cross(b - a, c - a).Length() / 6;
                for (int k = 0; k < 3; k++)
                {
                    area[of[indices[i + k]]] += third;
                    middle[of[indices[i + k]]] += third * binding.Rest[indices[i + k]].Position;
                }
            }
        }
        var carriers = Carriers(parents, area, middle, MostParts);
        var parts = new List<Part>();
        foreach (var bone in carriers.Where(bone => bone >= 0).Distinct().Order())
        {
            var carrying = Array.FindIndex(members, member => Array.IndexOf(member.Binding.BoneOfJoint, bone) >= 0);
            var joint = Array.IndexOf(members[carrying].Binding.BoneOfJoint, bone);
            var from = members[carrying].Binding.FromRest[joint];
            var pieces = new List<VoxelScene.Copy>();
            for (int m = 0; m < members.Length; m++)
            {
                var (copy, binding, of) = (members[m].Of, members[m].Binding, holders[m]);
                var own = new List<uint>();
                for (int i = 0; i + 2 < copy.Indices.Length; i += 3)
                {
                    var (a, b, c) = (copy.Indices[i], copy.Indices[i + 1], copy.Indices[i + 2]);
                    var most = carriers[of[b]] == carriers[of[c]] ? of[b] : of[a];
                    if (carriers[most] == bone) own.AddRange([a, b, c]);
                }
                if (own.Count == 0) continue;
                // Meshes that rest in spaces of their own are brought into that of the mesh that
                // carries the part by way of the bone.
                var at = Array.IndexOf(binding.BoneOfJoint, bone);
                var into = at >= 0 && binding.FromRest[at] != from && Matrix4x4.Invert(from, out var back) ? binding.FromRest[at] * back : Matrix4x4.Identity;
                pieces.Add(copy with { Vertices = binding.Rest, Indices = [.. own], World = into });
            }
            if (pieces.Count > 0) parts.Add(new Part([.. pieces], carrying, joint));
        }
        return [.. parts];
    }

    /// <summary>
    /// The bone each bone's triangles go with, -1 for one that holds none. While there are more
    /// than <paramref name="most"/> parts the smallest goes with the one above it in the skeleton,
    /// a finger with its hand, and each part goes as the bone of it that holds the most.
    /// </summary>
    /// <param name="parents">Each bone's parent, -1 for a root.</param>
    /// <param name="area">The area each bone holds.</param>
    /// <param name="middle">The middle of what it holds, taken times that area.</param>
    /// <param name="most">The most parts.</param>
    internal static int[] Carriers(int[] parents, double[] area, Vector3[] middle, int most)
    {
        // A part is named by its bone nearest to the root.
        int[] part = [.. area.Select((held, bone) => held > 0 ? bone : -1)], carrier = [.. Enumerable.Range(0, area.Length)];
        var (sum, middles) = ((double[])area.Clone(), (Vector3[])middle.Clone());

        int Above(int of)
        {
            var bone = parents[of];
            for (int step = 0; bone >= 0 && step < parents.Length; bone = parents[bone], step++)
                if (part[bone] >= 0 && part[bone] != of) return part[bone];
            return -1;
        }

        // Where no part has another above it, as in a skeleton of roots alone, the nearest.
        int Nearest(int of)
        {
            var (nearest, least) = (-1, float.PositiveInfinity);
            for (int bone = 0; bone < part.Length; bone++)
                if (bone != of && part[bone] == bone
                    && Vector3.DistanceSquared(middles[bone] / (float)sum[bone], middles[of] / (float)sum[of]) is var far && (nearest < 0 || far < least))
                    (nearest, least) = (bone, far);
            return nearest;
        }

        for (var parts = part.Count(bone => bone >= 0); parts > Math.Max(1, most); parts--)
        {
            int smallest = -1, into = -1, any = -1;
            for (int bone = 0; bone < part.Length; bone++)
            {
                if (part[bone] != bone) continue;
                if (any < 0 || sum[bone] < sum[any]) any = bone;
                if ((smallest < 0 || sum[bone] < sum[smallest]) && Above(bone) is >= 0 and var above) (smallest, into) = (bone, above);
            }
            if (smallest < 0) (smallest, into) = (any, Nearest(any));
            for (int bone = 0; bone < part.Length; bone++)
                if (part[bone] == smallest) part[bone] = into;
            sum[into] += sum[smallest];
            middles[into] += middles[smallest];
            if (area[carrier[smallest]] > area[carrier[into]]) carrier[into] = carrier[smallest];
        }
        return [.. part.Select(of => of < 0 ? -1 : carrier[of])];
    }
}

using System.Numerics;

namespace Engine;

/// <summary>The four <c>float4</c> values a custom shader reads with <c>param(0)</c> to <c>param(3)</c>.</summary>
internal readonly record struct ShaderParams(Vector4 P0, Vector4 P1, Vector4 P2, Vector4 P3)
{
    /// <summary>The value in <paramref name="slot"/>.</summary>
    public Vector4 this[int slot] => slot switch { 0 => P0, 1 => P1, 2 => P2, 3 => P3, _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Slots are 0 to 3.") };

    /// <summary>A copy with <paramref name="slot"/> set to <paramref name="value"/>.</summary>
    public ShaderParams With(int slot, Vector4 value) => slot switch
    {
        0 => this with { P0 = value },
        1 => this with { P1 = value },
        2 => this with { P2 = value },
        3 => this with { P3 = value },
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Slots are 0 to 3."),
    };
}

/// <summary>
/// The custom shaders the flat API has loaded, by id, with their compiled stages, and the ids that
/// have been unloaded, until <see cref="ImmediateRenderer"/> retires their pipelines.
/// </summary>
/// <remarks>Id 0 is never given out, so a default shader handle draws with the engine's own stages.</remarks>
internal sealed class ShaderStore
{
    /// <summary>
    /// The uniforms and textures a program last set on a shader, which the flat API fills in once it
    /// keeps values for this store, so the mesh entities drawn with the shader take them, or null
    /// where no program set any.
    /// </summary>
    internal Func<int, (byte[]? Uniforms, int[]? Textures)>? ValuesOf { get; set; }

    private readonly object _gate = new();
    private readonly Dictionary<int, ShaderProgram> _live = [];
    private readonly HashSet<int> _keepsPositions = [];
    private readonly Dictionary<int, float> _lightReach = [];
    private readonly List<int> _removals = [];
    private int _next = 1;
    private long _lookups;

    /// <summary>
    /// The reach of a shader that reads none of the shadowed sun's light, as the engine's sky's,
    /// whose draws are no receivers of the shadow's fill wherever they lie.
    /// </summary>
    internal const float ReadsNoLight = float.NegativeInfinity;

    /// <summary>
    /// How many times a shader's program, whether it keeps its mesh's positions and its light's
    /// reach were looked up, each under the store's lock.
    /// </summary>
    internal long Lookups
    {
        get { lock (_gate) return _lookups; }
    }

    /// <summary>Stores a compiled program and returns its id.</summary>
    /// <exception cref="ArgumentException">The program has neither a fragment stage to draw with nor a compute stage to dispatch.</exception>
    public int Add(ShaderProgram program)
    {
        Check(program);
        lock (_gate)
        {
            var id = _next++;
            _live[id] = program;
            return id;
        }
    }

    /// <summary>
    /// Puts <paramref name="program"/> in place of the one id <paramref name="id"/> holds, as a
    /// shader loaded again does, each pass making what it draws the shader with again once it sees
    /// another program under the id.
    /// </summary>
    /// <returns>Whether the id held a shader.</returns>
    /// <exception cref="ArgumentException">The program has neither a fragment stage to draw with nor a compute stage to dispatch.</exception>
    public bool Replace(int id, ShaderProgram program)
    {
        Check(program);
        lock (_gate)
        {
            if (!_live.ContainsKey(id)) return false;
            _live[id] = program;
            return true;
        }
    }

    private static void Check(ShaderProgram program)
    {
        if (!program.Stages.ContainsKey(ShaderStage.Fragment) && !program.Stages.ContainsKey(ShaderStage.Compute))
            throw new ArgumentException($"'{program.Name}' has no fragment stage, which a shader for the immediate pass needs, and no compute stage.", nameof(program));
    }

    /// <summary>The program with id <paramref name="id"/>, or <c>null</c>.</summary>
    public ShaderProgram? Get(int id)
    {
        lock (_gate)
        {
            _lookups++;
            return _live.GetValueOrDefault(id);
        }
    }

    /// <summary>
    /// The program with id <paramref name="id"/>, or <c>null</c>, whether its vertex stage keeps
    /// its mesh's positions, and how far from its surface it said it reads the shadowed sun's
    /// light, or null where it said nothing, in one lookup.
    /// </summary>
    public (ShaderProgram? Program, bool KeepsPositions, float? LightReach) Lookup(int id)
    {
        lock (_gate)
        {
            _lookups++;
            return (_live.GetValueOrDefault(id), _keepsPositions.Contains(id), _lightReach.TryGetValue(id, out var reach) ? reach : null);
        }
    }

    /// <summary>Marks whether a shader's vertex stage keeps its mesh's positions, so its draws are culled by the mesh's box.</summary>
    public void SetKeepsPositions(int id, bool keeps)
    {
        lock (_gate)
        {
            if (!_live.ContainsKey(id)) return;
            if (keeps) _keepsPositions.Add(id);
            else _keepsPositions.Remove(id);
        }
    }

    /// <summary>
    /// Marks how far from its surface, in world units, a shader reads the shadowed sun's light,
    /// <see cref="ReadsNoLight"/> where it reads none, or with null that it said nothing, so its
    /// draws are no receivers the fill's cut can bound.
    /// </summary>
    public void SetLightReach(int id, float? reach)
    {
        lock (_gate)
        {
            if (!_live.ContainsKey(id)) return;
            if (reach is { } said) _lightReach[id] = said;
            else _lightReach.Remove(id);
        }
    }

    /// <summary>Unloads a shader.</summary>
    public bool Remove(int id)
    {
        lock (_gate)
        {
            if (!_live.Remove(id)) return false;
            _keepsPositions.Remove(id);
            _lightReach.Remove(id);
            _removals.Add(id);
            return true;
        }
    }

    /// <summary>Hands the unloaded ids to the renderer.</summary>
    internal int[] TakeRemovals()
    {
        lock (_gate)
        {
            var taken = _removals.ToArray();
            _removals.Clear();
            return taken;
        }
    }
}

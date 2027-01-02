using System.Text.RegularExpressions;

namespace Engine;

/// <summary>
/// Asset loader that compiles a <c>.slang</c> file into a <see cref="ShaderProgram"/>, one stage
/// per function marked <c>[shader("vertex")]</c> or <c>[shader("fragment")]</c>, a fragment stage
/// named <c>shadowMain</c> kept apart as the one the shadow pass cuts a masked surface by.
/// </summary>
/// <remarks>
/// <para>
/// Compiled stages are cached in <see cref="CacheDirectory"/> (see <see cref="SlangCompiler"/>), by
/// default the user's cache folder under this version of the engine (<see cref="UserCache"/>), and
/// read first from <see cref="ShippedDirectory"/>, <c>source/.slang-cache</c> beside the running
/// program, where a game ships its shaders compiled. <c>import</c> statements resolve against
/// <see cref="ImportDirectory"/>, by default <c>source/shaders</c> beside the running program,
/// where the built-in shaders are staged.
/// </para>
/// <para>
/// The cache is kept apart from the program, since a build that deletes the program's folder would
/// delete the compiled shaders with it, and the first start after it would compile every stage
/// again through slangc.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// server.RegisterLoader(new SlangLoader());
/// var mesh = server.LoadSync&lt;ShaderProgram&gt;("shaders/model.slang");
/// var node = new MainPassNode(mesh.Vertex, mesh.Fragment);
/// </code>
/// </example>
/// <seealso cref="SlangCompiler"/>
/// <seealso cref="ShaderProgram"/>
internal sealed partial class SlangLoader : IAssetLoader<ShaderProgram>
{
    /// <summary>Creates a loader.</summary>
    /// <param name="cacheDirectory">
    /// Where compiled SPIR-V is kept, read and written alone. Defaults to <c>shaders</c> under this
    /// version of the engine in the user's cache folder, with <c>source/.slang-cache</c> read
    /// first.
    /// </param>
    /// <param name="importDirectory">Where imports resolve. Defaults to <c>source/shaders</c>.</param>
    public SlangLoader(string? cacheDirectory = null, string? importDirectory = null)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "source");
        CacheDirectory = cacheDirectory ?? UserCache.Versioned("shaders");
        ShippedDirectory = cacheDirectory is null ? Path.Combine(root, ".slang-cache") : null;
        ImportDirectory = importDirectory ?? Path.Combine(root, "shaders");
    }

    /// <summary>Where compiled SPIR-V is kept.</summary>
    public string CacheDirectory { get; }

    /// <summary>Where compiled SPIR-V is read from first and never written, the program's own, or none.</summary>
    public string? ShippedDirectory { get; }

    /// <summary>Where <c>import</c> statements resolve.</summary>
    public string ImportDirectory { get; }

    /// <inheritdoc />
    public string[] Extensions => [".slang"];

    /// <inheritdoc />
    public async Task<AssetLoadResult<ShaderProgram>> LoadAsync(AssetLoadContext context, CancellationToken ct)
    {
        var source = await context.ReadAllTextAsync(ct);
        var fileName = context.Path.FileName;

        try
        {
            var program = Compile(source, fileName);
            return AssetLoadResult<ShaderProgram>.Ok(program);
        }
        catch (InvalidOperationException ex)
        {
            return AssetLoadResult<ShaderProgram>.Fail(ex.Message);
        }
    }

    /// <summary>
    /// The names a built-in shader is compiled with beside its plain build where it mentions them,
    /// each for a capability some devices lack, a frame that needs less or a part of a shader's
    /// passes, <c>RAY_QUERY</c> for the GPU's own ray tracing, <c>SEEN_HITS</c> and
    /// <c>SEED_HITS</c> for the split cascades' kernels of the seen points' trace and of the
    /// seeds' and <c>GLOW_SHARES</c> for that of the glow lights' shares let through, which leave
    /// the other passes out, <c>NO_GLOW_LIGHTS</c> for the model pass's build for a frame with no
    /// glow lights, which leaves half its fragment stage out, and for the two traces' builds for a
    /// frame whose hits take none in closed form, <c>NO_BOUNCE</c> for its build for a frame
    /// without global illumination, which leaves it and the glow lights out, and
    /// <c>NO_LIGHT_THROUGH</c> for the probes' trace's build for a frame where no surface lets
    /// light through, which leaves the crossing of such a surface out, <c>EIGHT_OCCLUDERS</c> for
    /// the circular occluders' main pass at eight points a pixel where its plain build reads
    /// sixteen, <c>SWEEP_WALLS</c>, <c>SWEEP_STOPS</c>, <c>SWEEP_LAMPS</c>, <c>SWEEP_SEND</c>,
    /// <c>SWEEP_WAVE</c>, <c>SWEEP_READ</c> and <c>SWEEP_FILL</c> for the kernels of the light
    /// swept through the field (<see cref="Renderer.SweepKernels"/>), and <c>MOVING_COPIES</c>
    /// for the light in the voxels where it reads what moves, with <c>CELL_RAYS</c> and
    /// <c>CELL_PIXELS</c> for its kernels (<see cref="Renderer.VoxelLightKernels"/>).
    /// </summary>
    /// <remarks>
    /// A build's names are given in this order, since the cache keys a build by them as given.
    /// </remarks>
    internal static readonly string[] Variants = ["RAY_QUERY", "SEEN_HITS", "SEED_HITS", "GLOW_SHARES", "NO_GLOW_LIGHTS", "NO_BOUNCE", "NO_LIGHT_THROUGH", "EIGHT_OCCLUDERS",
        "SWEEP_WALLS", "SWEEP_STOPS", "SWEEP_LAMPS", "SWEEP_SEND", "SWEEP_WAVE", "SWEEP_READ", "SWEEP_FILL", "MOVING_COPIES", "CELL_RAYS", "CELL_PIXELS", "CELL_LAMPS"];

    /// <summary>
    /// The <see cref="Variants"/> built alone and never with another, since each leaves out all
    /// the others would change, as the model pass traces rays and marches to the glow lights only
    /// where global illumination is on, or is a kernel of its own.
    /// </summary>
    internal static readonly string[] Alone = ["NO_BOUNCE", "SWEEP_WALLS", "SWEEP_STOPS", "SWEEP_LAMPS", "SWEEP_SEND", "SWEEP_WAVE", "SWEEP_READ",
        "SWEEP_FILL"];

    /// <summary>
    /// The <see cref="Variants"/> of which a build holds one at most, each the kernel of a part of
    /// its shader's passes the others leave out.
    /// </summary>
    internal static readonly string[] Apart = ["SEEN_HITS", "SEED_HITS", "GLOW_SHARES", "CELL_RAYS", "CELL_PIXELS", "CELL_LAMPS"];

    /// <summary>
    /// The <see cref="Apart"/> whose kernels trace rays and light what they meet, beside one of
    /// which those built <see cref="BesideHits"/> are built.
    /// </summary>
    internal static readonly string[] Hits = ["SEEN_HITS", "SEED_HITS"];

    /// <summary>
    /// The <see cref="Variants"/> a shader that mentions any of <see cref="Apart"/> is built with
    /// only beside one of <see cref="Hits"/>, since the passes its other kernels hold read none of
    /// what each leaves out or nothing else.
    /// </summary>
    internal static readonly string[] BesideHits = ["NO_GLOW_LIGHTS"];

    /// <summary>The name of the fragment stage the shadow pass cuts a masked surface by, kept apart from the one that colors it.</summary>
    internal const string ShadowEntryPoint = "shadowMain";

    /// <summary>Compiles every entry point in <paramref name="source"/>.</summary>
    /// <param name="source">The Slang source.</param>
    /// <param name="fileName">The file's name, for messages and cache entries.</param>
    /// <param name="defines">Names defined for the source and every module it imports, none by default.</param>
    /// <returns>The compiled program.</returns>
    /// <exception cref="InvalidOperationException">The source has no entry points, or one failed to compile.</exception>
    public ShaderProgram Compile(string source, string fileName, IReadOnlyList<string>? defines = null)
    {
        var stages = new Dictionary<ShaderStage, byte[]>();
        var uniforms = new Dictionary<string, ShaderUniform>();
        var textures = new Dictionary<string, ShaderTexture>();
        var buffers = new Dictionary<string, ShaderTexture>();
        var images = new Dictionary<string, ShaderTexture>();
        var bindings = new Dictionary<(int Set, int Binding), (ShaderBinding Binding, ShaderStageFlags Stages)>();
        IReadOnlyList<ShaderInput> vertexInputs = [];
        byte[]? shadowFragment = null;
        foreach (var (entryPoint, stage) in EntryPoints(source))
        {
            var compiled = SlangCompiler.CompileStage(source, fileName, entryPoint, stage, CacheDirectory, ImportDirectory,
                SlangCompiler.CompilerPath, defines ?? [], ShippedDirectory);
            if (stage == ShaderStage.Fragment && entryPoint == ShadowEntryPoint) shadowFragment = compiled.Spirv;
            else stages[stage] = compiled.Spirv;
            if (stage == ShaderStage.Vertex) vertexInputs = compiled.Inputs ?? [];
            // Both stages see the same top-level uniforms, laid out the same.
            foreach (var uniform in compiled.Uniforms) uniforms[uniform.Name] = uniform;
            foreach (var texture in compiled.Textures ?? []) textures[texture.Name] = texture;
            foreach (var buffer in compiled.Buffers ?? []) buffers[buffer.Name] = buffer;
            foreach (var image in compiled.Images ?? []) images[image.Name] = image;
            // A descriptor both stages declare is read by both, so its layout names each.
            var flag = stage switch { ShaderStage.Vertex => ShaderStageFlags.Vertex, ShaderStage.Fragment => ShaderStageFlags.Fragment, _ => default };
            foreach (var binding in compiled.Bindings ?? [])
                bindings[(binding.Set, binding.Binding)] = bindings.TryGetValue((binding.Set, binding.Binding), out var seen)
                    ? (seen.Binding, seen.Stages | flag)
                    : (binding, flag);
        }

        if (stages.Count == 0)
            throw new InvalidOperationException(
                $"'{fileName}' has no function marked [shader(\"vertex\")], [shader(\"fragment\")] or [shader(\"compute\")].");

        return new ShaderProgram(fileName, stages, [.. uniforms.Values.OrderBy(u => u.Offset)], [.. textures.Values.OrderBy(t => t.Binding)],
            [.. buffers.Values.OrderBy(b => b.Binding)], [.. images.Values.OrderBy(i => i.Binding)], [.. bindings.Values], vertexInputs, shadowFragment);
    }

    /// <summary>
    /// Compiles every entry point of every shader in <paramref name="shaderDirectory"/> into
    /// <paramref name="cacheDirectory"/>, so a program that ships the cache beside those shaders
    /// loads them with no compiler. Files with no entry point, such as a module others import,
    /// are passed over.
    /// </summary>
    /// <remarks>
    /// A cache entry is keyed by the shader's source and every shader in the folder it imports
    /// from, so the cache serves a program whose shader folder holds the same files.
    /// </remarks>
    /// <returns>The names of the shaders compiled.</returns>
    /// <exception cref="InvalidOperationException">A shader failed to compile, or there is no compiler.</exception>
    public static IReadOnlyList<string> Precompile(string shaderDirectory, string cacheDirectory)
    {
        var loader = new SlangLoader(cacheDirectory, shaderDirectory);
        var compiled = new List<string>();
        foreach (var file in Directory.GetFiles(shaderDirectory, "*.slang").Order(StringComparer.Ordinal))
        {
            var source = File.ReadAllText(file);
            if (!EntryPoints(source).Any()) continue;
            loader.Compile(source, Path.GetFileName(file));
            // And its build for each set of the names it or a module it imports mentions, which a
            // device with the capability, or a frame that needs less, loads in its place.
            foreach (var build in BuildsOf(source, shaderDirectory))
                loader.Compile(source, Path.GetFileName(file), build);
            compiled.Add(Path.GetFileName(file));
        }
        return compiled;
    }

    /// <summary>
    /// Compiles every entry point of every shader in <see cref="ImportDirectory"/>, and of each of
    /// its builds <paramref name="wanted"/> keeps, that the caches lack, as many slangc processes at
    /// once as the machine has cores, each written to the cache as it ends, so the loads that follow
    /// read them. A stage that fails to compile is left for its load to say why.
    /// </summary>
    /// <remarks>
    /// Compiled one after another as each is loaded, a first start with no cache would wait on every
    /// stage in turn, where the machine's cores can compile them together.
    /// </remarks>
    /// <param name="wanted">Whether the build of a shader of the file's name with the names given is loaded, the plain build's none.</param>
    internal void CompileAhead(Func<string, string[], bool> wanted)
    {
        if (SlangCompiler.CompilerPath is not { } compiler || !Directory.Exists(ImportDirectory)) return;
        var stages = new List<(string Source, string File, string EntryPoint, ShaderStage Stage, string[] Defines)>();
        foreach (var file in Directory.GetFiles(ImportDirectory, "*.slang").Order(StringComparer.Ordinal))
        {
            var source = File.ReadAllText(file);
            var entryPoints = EntryPoints(source).ToArray();
            if (entryPoints.Length == 0) continue;
            var name = Path.GetFileName(file);
            foreach (var defines in BuildsOf(source, ImportDirectory).Prepend([]).Where(defines => wanted(name, defines)))
                foreach (var (entryPoint, stage) in entryPoints)
                    stages.Add((source, name, entryPoint, stage, defines));
        }
        Parallel.ForEach(stages, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, at =>
        {
            try
            {
                SlangCompiler.CompileStage(at.Source, at.File, at.EntryPoint, at.Stage, CacheDirectory, ImportDirectory, compiler, at.Defines, ShippedDirectory);
            }
            catch (InvalidOperationException)
            {
                // Its load compiles it again and says why it failed.
            }
        });
    }

    /// <summary>The names of <see cref="Variants"/> that <paramref name="source"/> or a module it imports from <paramref name="importDirectory"/> mentions.</summary>
    internal static IEnumerable<string> VariantsOf(string source, string importDirectory) =>
        Variants.Where(name => source.Contains(name, StringComparison.Ordinal)
            || SlangCompiler.ImportedFiles(source, importDirectory).Any(file => file.Bytes is { } bytes
                && System.Text.Encoding.UTF8.GetString(bytes).Contains(name, StringComparison.Ordinal)));

    /// <summary>
    /// The builds of <paramref name="source"/> beside its plain one, each set of the <see
    /// cref="Variants"/> it mentions holding one of those built <see cref="Apart"/> at most, and
    /// those built <see cref="BesideHits"/> only beside one of <see cref="Hits"/> where it mentions
    /// any, its names in their order, and each it mentions of those built <see cref="Alone"/> by
    /// itself.
    /// </summary>
    internal static IEnumerable<string[]> BuildsOf(string source, string importDirectory)
    {
        var named = VariantsOf(source, importDirectory).ToArray();
        var together = named.Except(Alone).ToArray();
        var parted = named.Any(Apart.Contains);
        for (int set = 1; set < 1 << together.Length; set++)
        {
            string[] build = [.. together.Where((_, i) => (set >> i & 1) != 0)];
            if (build.Count(Apart.Contains) <= 1 && (!parted || build.Any(Hits.Contains) || !build.Any(BesideHits.Contains)))
                yield return build;
        }
        foreach (var alone in named.Intersect(Alone))
            yield return [alone];
    }

    /// <summary>Finds the functions marked with a stage attribute, in the order they appear.</summary>
    /// <remarks>
    /// A pattern rather than a parse, because the attribute and the function name are all the
    /// loader needs, and <c>slangc</c> reports anything malformed when it compiles the entry point.
    /// </remarks>
    internal static IEnumerable<(string EntryPoint, ShaderStage Stage)> EntryPoints(string source)
    {
        foreach (Match match in EntryPointPattern().Matches(source))
        {
            var stage = match.Groups["stage"].Value switch
            {
                "vertex" => ShaderStage.Vertex,
                "fragment" or "pixel" => ShaderStage.Fragment,
                "compute" => ShaderStage.Compute,
                _ => (ShaderStage?)null,
            };
            if (stage is not null)
                yield return (match.Groups["name"].Value, stage.Value);
        }
    }

    [GeneratedRegex("""\[shader\("(?<stage>\w+)"\)\]\s*(?:\[[^\]]*\]\s*)*[\w<>,\s]+?\s(?<name>\w+)\s*\(""")]
    private static partial Regex EntryPointPattern();
}

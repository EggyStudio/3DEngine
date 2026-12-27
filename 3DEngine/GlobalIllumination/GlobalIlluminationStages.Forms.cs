using System.Diagnostics;
using RadianceCascades;
using Vortice.Vulkan;
using static Engine.GraphicsDevice;

namespace Engine;

internal sealed unsafe partial class GlobalIlluminationStages
{
    private static readonly ILogger Live = Log.Category("Engine.Live");

    /// <summary>
    /// The names the shaders give the constants C# holds too, the split's store's and the sweep's
    /// shapes, the changes a frame may bring, a new probe's frames and how the glow lights lie.
    /// </summary>
    internal static readonly string[] SharedNames = [.. ConstantsOf(typeof(SplitStoreShape), "Split"), .. ConstantsOf(typeof(SweepShape), "Sweep"),
        "MostSplitChanges", "SplitFreshFrames", "MostGlowLights", "GlowKeptVectors", "GlowLightsHead"];

    // A kernel compiled from a form, with its pipeline where the frames draw with one.
    private sealed record FormKernel(byte[] Spirv, ComputeStage? Stage);

    // A form's kernels by their stage, whether the sweep's, which no frame has asked for, are to
    // be loaded from it, and what the log says once a frame draws with them.
    private sealed record Form(Dictionary<int, FormKernel> Kernels, bool Sweep, long? Saved, string Said, string Rest);

    // The split's kernels the frames do not draw with whose pipelines are of a form before, each
    // with what it is to be made from once a frame does, and the first kernel of the build the
    // last frame drew with.
    private readonly Dictionary<int, byte[]> _behind = [];
    private volatile int _drawnFrom = SplitStage;

    // Held while the sweep's kernels are loaded from the form's folder and while a newer form's
    // takes its place.
    private readonly object _formGate = new();
    private string? _formFolder;
    // The files the last form laid over those the program was started with, which one that leaves
    // them out puts back.
    private IReadOnlyCollection<string> _formFiles = [];
    private Form? _form;

    // Every kernel global illumination is built with, its stage, its shader and the names it is
    // built with.
    private static IEnumerable<(int Stage, string File, string[] Names)> Kernels() =>
        [(GlowFacesStage, "glow_faces.slang", []),
            .. Renderer.SplitKernels.Select((names, kernel) => (SplitStage + kernel, "gi_split.slang", names)),
            .. Renderer.SplitKernels.Select((names, kernel) => (RaySplitStage + kernel, "gi_split.slang", (string[])["RAY_QUERY", .. names])),
            .. Renderer.SweepKernels.Select((names, kernel) => (SweepStage + kernel, "gi_sweep.slang", names))];

    /// <summary>
    /// Builds each kernel that holds one of <paramref name="files"/> changed since the form before
    /// with all of them laid over the shaders the program was started with, together on workers,
    /// for the next frame to draw with (<see cref="TakeForm"/>), off the frame's thread and one
    /// call at a time.
    /// </summary>
    /// <param name="files">
    /// Every file of the form by its name, those of the form before that it leaves out taken as the
    /// program was started with them.
    /// </param>
    /// <param name="saved">
    /// When they were saved, which the log's line counts from, or null for a form of a list.
    /// </param>
    /// <returns>
    /// Null, or why no kernel is changed, one that does not compile or that C# cannot fill.
    /// </returns>
    internal string? Lay(IReadOnlyDictionary<string, byte[]> files, long? saved)
    {
        if (_giSpirv is not { } given) return "The device draws no light that bounces.";
        var started = new SlangLoader();
        var folder = SlangCompiler.WorkFolder(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), SlangCompiler.WorkCache).FullName;
        var laid = false;
        try
        {
            KernelForm.Lay(started.ImportDirectory, folder, files);
            var before = _formFolder ?? started.ImportDirectory;
            var changed = files.Keys.Union(_formFiles).Where(name => !Alike(Path.Combine(before, name), Path.Combine(folder, name))).ToHashSet(StringComparer.Ordinal);
            if (changed.Count == 0) return null;
            foreach (var name in changed.Where(name => File.Exists(Path.Combine(started.ImportDirectory, name))))
                if (KernelForm.SharedChanged(File.ReadAllText(Path.Combine(started.ImportDirectory, name)), File.ReadAllText(Path.Combine(folder, name)), SharedNames) is { } shared)
                    return $"{shared} in {name} changes, which C# holds too.";

            var sweeps = _giStages[SweepStage].Pipeline.Handle != 0;
            var held = Kernels().Where(kernel => KernelForm.Holds(folder, kernel.File, changed)).ToArray();
            var asked = held.Where(kernel => kernel.Stage < SweepStage ? given[kernel.Stage].Length > 0 : sweeps).ToArray();
            var others = KernelForm.Holding(folder, changed).Except(Kernels().Select(kernel => kernel.File)).ToArray();
            if (held.Length == 0)
                return $"No kernel of the light holds {string.Join(" or ", changed)}{(others.Length > 0 ? $", which the next start gives to {string.Join(", ", others)}" : "")}.";

            var compiling = Stopwatch.GetTimestamp();
            var (compiled, refused) = (new byte[asked.Length][], new string?[asked.Length]);
            var loader = new SlangLoader(importDirectory: folder);
            Parallel.For(0, asked.Length, i => (compiled[i], refused[i]) = Compiled(started, loader, asked[i].File, asked[i].Names));
            if (Array.Find(refused, reason => reason is not null) is { } fault) return WorkFolderPattern().Replace(fault, "");
            var making = Stopwatch.GetTimestamp();
            // A list's form makes the build of the split the frames draw with alone, since the
            // driver's compiles are most of the wait and each form is drawn for some frames.
            var late = asked.Count(kernel => saved is null && Rests(kernel.Stage));
            var made = new ComputeStage?[asked.Length];
            try
            {
                Parallel.For(0, asked.Length, i =>
                    made[i] = _giStages[asked[i].Stage].Pipeline.Handle != 0 && (saved is not null || !Rests(asked[i].Stage)) ? Make(asked[i].Stage, compiled[i]) : null);
            }
            catch (AggregateException e)
            {
                Destroy(made.OfType<ComputeStage>());
                return $"The driver made no pipeline of it. {e.InnerExceptions[0].Message}";
            }

            lock (_formGate)
            {
                if (_formFolder is { } old) Directory.Delete(old, recursive: true);
                (_formFolder, _formFiles, laid) = (folder, [.. files.Keys], true);
            }
            var by = saved is null ? "as the list gives it" : "as saved";
            var said = string.Join(", ", changed.Order(StringComparer.Ordinal)) + (asked.Length == 0 ? $" {by} for the kernels no frame has asked for yet"
                    : $" {by} in {asked.Length} of the light's kernels, compiled in {Stopwatch.GetElapsedTime(compiling, making).TotalMilliseconds:0} ms "
                    + $"and made into pipelines in {Stopwatch.GetElapsedTime(making).TotalMilliseconds:0}{(late > 0 ? $", {late} of them once a frame draws with them" : "")}");
            var rest = others.Length > 0 ? $" The next start gives it to {string.Join(", ", others)} too." : "";
            Ready(new Form(asked.Select((kernel, i) => (kernel.Stage, Kernel: new FormKernel(compiled[i], made[i]))).ToDictionary(k => k.Stage, k => k.Kernel),
                !sweeps && held.Any(kernel => kernel.Stage >= SweepStage), saved, said, rest));
            return null;
        }
        finally
        {
            if (!laid) Directory.Delete(folder, recursive: true);
        }
    }

    // The constants a type holds by the names the shaders give them, each with a word before it
    // that tells the store's from the sweep's.
    private static IEnumerable<string> ConstantsOf(
        [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicFields
            | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicFields)] Type type, string word) =>
        type.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .Where(field => field.IsLiteral).Select(field => word + field.Name);

    // The folder of its own a compile runs in, which is gone by the time its reason is read.
    [System.Text.RegularExpressions.GeneratedRegex(@"\S*engine-slang-[^\\/\s]+[\\/]")]
    private static partial System.Text.RegularExpressions.Regex WorkFolderPattern();

    // Whether a file is the same in two folders, or in neither.
    private static bool Alike(string one, string other) =>
        File.Exists(one) && File.Exists(other) ? File.ReadAllBytes(one).AsSpan().SequenceEqual(File.ReadAllBytes(other)) : File.Exists(one) == File.Exists(other);

    // A kernel compiled from the form's folder, or why it cannot stand in for the one the program
    // was started with.
    private static (byte[] Spirv, string? Refused) Compiled(SlangLoader started, SlangLoader form, string file, string[] names)
    {
        var kernel = names.Length == 0 ? file : $"{file} with {string.Join(" and ", names)}";
        try
        {
            ShaderProgram Built(SlangLoader loader) => loader.Compile(File.ReadAllText(Path.Combine(loader.ImportDirectory, file)), file, names);
            var program = Built(form);
            return KernelForm.Refusal(Built(started), program) is { } refused ? ([], $"{kernel} is refused, since {refused}.") : (program.Compute, null);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException)
        {
            return ([], $"{kernel} does not compile. {e.Message}");
        }
    }

    // Hands a form to the next frame, with the kernels of one no frame has taken yet that it does
    // not build again.
    private void Ready(Form form)
    {
        if (Interlocked.Exchange(ref _form, null) is { } waiting)
        {
            foreach (var (stage, kernel) in waiting.Kernels)
                if (!form.Kernels.TryAdd(stage, kernel) && kernel.Stage is { } unused) Destroy([unused]);
            form = form with { Sweep = form.Sweep || waiting.Sweep };
        }
        Volatile.Write(ref _form, form);
    }

    /// <summary>
    /// Puts the kernels of a form built since the frame before in the place of those the frames
    /// drew with, all at once, before the frame records any pass of the light, and gives the old
    /// ones to be let go once no frame in flight reads them, or null where there is no form.
    /// </summary>
    internal IDisposable? TakeForm()
    {
        if (Volatile.Read(ref _form) is null || Interlocked.Exchange(ref _form, null) is not { } form || _giSpirv is not { } given) return null;
        var old = new List<ComputeStage>();
        foreach (var (stage, kernel) in form.Kernels)
        {
            if (stage < SweepStage) given[stage] = kernel.Spirv;
            _behind.Remove(stage);
            if (_giStages[stage].Pipeline.Handle != 0)
            {
                // A kernel of the split's with no pipeline keeps the one before until a frame
                // draws with it (TakeBehind).
                if (kernel.Stage is null && IsSplit(stage))
                {
                    _behind[stage] = kernel.Spirv;
                    continue;
                }
                old.Add(_giStages[stage]);
                _giStages[stage] = kernel.Stage ?? Make(stage, kernel.Spirv);
            }
            else if (kernel.Stage is { } unused) old.Add(unused);
        }
        if (form.Sweep && _sweepKernels is not null) _sweepKernels = SweepOfTheForm;
        Live.Info(form.Said + (form.Saved is { } saved ? $", shown {Stopwatch.GetElapsedTime(saved).TotalMilliseconds:0} ms after the save." : ".") + form.Rest);
        return new Replaced(this, old);
    }

    /// <summary>
    /// Makes the kernels of the split's build the frame is about to draw with that a form left
    /// behind, together, the frame waiting for them, and gives the old ones to be let go once no
    /// frame in flight reads them, or null where none is behind.
    /// </summary>
    /// <param name="meshes">Whether the frame's rays meet the meshes through the device's.</param>
    internal IDisposable? TakeBehind(bool meshes)
    {
        _drawnFrom = meshes ? RaySplitStage : SplitStage;
        if (_behind.Count == 0) return null;
        var waiting = _behind.Where(kernel => !Rests(kernel.Key)).ToArray();
        if (waiting.Length == 0) return null;
        var made = new ComputeStage?[waiting.Length];
        foreach (var (stage, _) in waiting) _behind.Remove(stage);
        try
        {
            Parallel.For(0, waiting.Length, i => made[i] = Make(waiting[i].Key, waiting[i].Value));
        }
        catch (AggregateException e)
        {
            Destroy(made.OfType<ComputeStage>());
            Live.Warn($"The driver made no pipeline of the form the light turns to, which keeps the one before. {e.InnerExceptions[0].Message}");
            return null;
        }
        var old = new List<ComputeStage>();
        for (int i = 0; i < waiting.Length; i++)
        {
            old.Add(_giStages[waiting[i].Key]);
            _giStages[waiting[i].Key] = made[i]!.Value;
        }
        return new Replaced(this, old);
    }

    private static bool IsSplit(int stage) => stage is >= SplitStage and < SweepStage;

    // Whether a kernel is one of the split's build the last frame did not draw with.
    private bool Rests(int stage) => IsSplit(stage) && (stage >= RaySplitStage) != (_drawnFrom == RaySplitStage);

    // The sweep's kernels as the last form has them, loaded the first time a frame sweeps the
    // light.
    private IReadOnlyList<byte[]?> SweepOfTheForm()
    {
        lock (_formGate)
        {
            var loader = new SlangLoader(importDirectory: _formFolder);
            return [.. Renderer.SweepKernels.Select(names => Compiled(new SlangLoader(), loader, "gi_sweep.slang", names).Spirv)];
        }
    }

    // Lets go of a form no frame took and of the folder the last lies in.
    private void ForgetForm()
    {
        _behind.Clear();
        if (Interlocked.Exchange(ref _form, null) is { } waiting) Destroy(waiting.Kernels.Values.Select(kernel => kernel.Stage).OfType<ComputeStage>());
        lock (_formGate)
        {
            if (_formFolder is { } folder) Directory.Delete(folder, recursive: true);
            _formFolder = null;
        }
    }

    private void Destroy(IEnumerable<ComputeStage> stages)
    {
        foreach (var (pipeline, layout, setLayout) in stages)
        {
            DeviceObjects.Gone(DeviceObjects.Kind.Pipeline);
            device.Api.vkDestroyPipeline(pipeline);
            device.Api.vkDestroyPipelineLayout(layout);
            device.Api.vkDestroyDescriptorSetLayout(setLayout);
        }
    }

    // The stages a form took the place of.
    private sealed class Replaced(GlobalIlluminationStages stages, List<ComputeStage> old) : IDisposable
    {
        public void Dispose()
        {
            stages.Destroy(old);
            old.Clear();
        }
    }
}

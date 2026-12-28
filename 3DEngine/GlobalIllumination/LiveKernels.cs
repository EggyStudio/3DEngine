using System.Diagnostics;

namespace Engine;

/// <summary>
/// The folders global illumination's kernels are written in, watched where the program is live
/// (<see cref="Config.Live"/>), so a kernel saved while the program runs, or a file it imports, is
/// built again and shown with no restart (<see cref="GlobalIlluminationStages.Lay"/>).
/// </summary>
/// <remarks>
/// <para>
/// A program in a checkout of the engine watches the checkout's shaders and the RadianceCascades
/// module's in it, and one started with <c>--kernels</c> the folder named there. A file saved is
/// laid over the kernels the program was started with, together with those saved before it, so a
/// checkout that has moved on since the program was built changes nothing but what is saved.
/// </para>
/// <para>
/// A save is built on a worker, one after another, those that arrive meanwhile taken together, and
/// the frames go on with the kernels they have.
/// </para>
/// </remarks>
internal sealed class LiveKernels : IDisposable
{
    private static readonly ILogger Logger = Log.Category("Engine.Live");

    /// <summary>
    /// How long the folders stay unchanged before what was saved is read, as for the other live
    /// files.
    /// </summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(150);

    private readonly object _gate = new();
    private readonly IReadOnlyList<string> _folders;
    private readonly Func<IReadOnlyDictionary<string, byte[]>, long?, string?> _lay;
    private readonly List<FileWatcher> _watchers = [];
    private readonly Dictionary<string, string> _changed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _saved = new(StringComparer.Ordinal);
    private (int Taken, string? Refused) _saves;
    private Task _work = Task.CompletedTask;
    private long _savedAt;
    private bool _working, _held, _disposed;

    /// <summary>
    /// Starts with <paramref name="folders"/> watched or not, <paramref name="lay"/> given every
    /// file saved since by its name, and when the last was, or a list's form and null, and
    /// answering why it took none of them or null where it did.
    /// </summary>
    internal LiveKernels(bool on, IReadOnlyList<string> folders, Func<IReadOnlyDictionary<string, byte[]>, long?, string?> lay)
    {
        (_folders, _lay) = (folders, lay);
        Turn(on);
    }

    /// <summary>The folders watched, none where the program is not live.</summary>
    internal IReadOnlyList<string> Watched
    {
        get { lock (_gate) return [.. _watchers.Select(watcher => watcher.Directory)]; }
    }

    /// <summary>
    /// How many saves were taken, built and shown or the same as what the frames draw with, and why
    /// the last was not, or null where it was or there was none.
    /// </summary>
    internal (int Taken, string? Refused) Saves
    {
        get { lock (_gate) return _saves; }
    }

    /// <summary>
    /// The list <c>gi.forms</c> reads last, which another list ends where the caller of the one
    /// before left it midway.
    /// </summary>
    internal IEnumerator<string?>? Forms { get; set; }

    /// <summary>
    /// The folders watched, <paramref name="named"/> where the start names one, or the engine's
    /// shaders and the module's in the checkout <paramref name="start"/> lies in where the user
    /// owns them, and none otherwise.
    /// </summary>
    internal static IReadOnlyList<string> Folders(string? named, string start)
    {
        if (named is not null)
        {
            if (Directory.Exists(named)) return [Path.GetFullPath(named)];
            Logger.Warn($"There is no folder {named} to load the kernels again from.");
            return [];
        }
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, SlangCompiler.SolutionFile)))
                return [.. new[] { Path.Combine("3DEngine", "Shaders"), Path.Combine("modules", "RadianceCascades", "RadianceCascades", "Shaders") }
                    .Select(folder => Path.Combine(directory.FullName, folder)).Where(folder => Directory.Exists(folder) && OwnFiles.IsOwn(folder))];
        return [];
    }

    /// <summary>Turns the watch on or off, what was saved so far standing either way.</summary>
    internal void Turn(bool on)
    {
        lock (_gate)
        {
            if (_disposed || on == _watchers.Count > 0) return;
            if (!on)
            {
                foreach (var watcher in _watchers) watcher.Dispose();
                _watchers.Clear();
                return;
            }
            foreach (var folder in _folders)
            {
                var watcher = new FileWatcher(folder).WithExtensions("*.slang").WithRecursive(false).WithDebounce(Quiet);
                watcher.Changed += events => Save([.. events.Select(e => e.FilePath)]);
                watcher.Start();
                _watchers.Add(watcher);
            }
        }
        if (_folders.Count > 0) Logger.Info($"The light's kernels are loaded again as they are saved in {string.Join(" and ", _folders)}.");
    }

    /// <summary>
    /// Takes <paramref name="paths"/> as saved, built on a worker once those before them are.
    /// </summary>
    internal void Save(IReadOnlyList<string> paths)
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var path in paths.Where(File.Exists)) _changed[Path.GetFileName(path)] = path;
            if (_changed.Count == 0) return;
            _savedAt = Stopwatch.GetTimestamp() - (long)(Quiet.TotalSeconds * Stopwatch.Frequency);
            if (!_held) Start();
        }
    }

    /// <summary>
    /// Builds <paramref name="files"/> alone over the kernels the program was started with, in the
    /// place of what was saved, once the build under way has ended. What is saved from then on
    /// waits for <see cref="Release"/>, and so does what was saved before and is not yet being
    /// built.
    /// </summary>
    /// <returns>Why the kernels stay as they are, or null once the next frame takes them.</returns>
    internal Task<string?> Lay(IReadOnlyDictionary<string, byte[]> files)
    {
        lock (_gate)
        {
            if (_disposed) return Task.FromResult<string?>("The program is ending.");
            _held = true;
            var laying = _work.ContinueWith(_ => Laid(files, null), TaskScheduler.Default);
            _work = laying;
            return laying;
        }
    }

    /// <summary>
    /// Puts what was saved back in the place of the files <see cref="Lay"/> gave, or the kernels
    /// the program was started with where nothing was, and builds what waited.
    /// </summary>
    internal void Release()
    {
        lock (_gate)
        {
            if (!_held || _disposed) return;
            _held = false;
            _work = _work.ContinueWith(_ => Laid(_saved, null), TaskScheduler.Default);
            if (_changed.Count > 0) Start();
        }
    }

    // Builds what was saved after what came before it, one save after another, the gate held.
    private void Start()
    {
        if (_working) return;
        _working = true;
        _work = _work.ContinueWith(_ => Work(), TaskScheduler.Default);
    }

    // Hands files on to be built, or says why they cannot be read or built.
    private string? Laid(IReadOnlyDictionary<string, byte[]> files, long? saved)
    {
        try
        {
            return _lay(files, saved);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return e.Message;
        }
    }

    /// <summary>Waits until nothing saved is left to build.</summary>
    internal void Finish()
    {
        Task work;
        lock (_gate) work = _work;
        work.Wait();
    }

    private void Work()
    {
        while (true)
        {
            KeyValuePair<string, string>[] changed;
            long saved;
            lock (_gate)
            {
                _working = _changed.Count > 0 && !_held && !_disposed;
                if (!_working) return;
                (changed, saved) = ([.. _changed], _savedAt);
                _changed.Clear();
            }
            string? refused;
            try
            {
                foreach (var (name, path) in changed) _saved[name] = File.ReadAllBytes(path);
                refused = Laid(_saved, saved);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                refused = e.Message;
            }
            lock (_gate) _saves = (_saves.Taken + (refused is null ? 1 : 0), refused);
            if (refused is not null)
                Logger.Warn($"{string.Join(", ", changed.Select(file => file.Key))} saved and not shown, the light keeping the kernels it has. {refused}");
        }
    }

    /// <summary>Stops the watch and waits for a build under way.</summary>
    public void Dispose()
    {
        Turn(false);
        lock (_gate)
        {
            _disposed = true;
            _changed.Clear();
        }
        Finish();
    }
}

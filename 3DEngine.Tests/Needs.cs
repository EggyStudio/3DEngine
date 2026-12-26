using System.Globalization;
using System.Reflection;

[assembly: Engine.Tests.RequiredDeviceAttribute]
[assembly: Engine.Tests.RaysOnTheCpuAttribute]

namespace Engine.Tests;

// Facts that need something of the machine report as skipped, with the reason, where it is
// missing, rather than pass by returning early, so a run's summary says how much of the suite ran.
// xUnit 2 decides a skip when it discovers the test, so each need is probed once per run, then.

/// <summary>Skipped where <c>slangc</c> is not found.</summary>
public sealed class NeedsSlangFactAttribute : FactAttribute
{
    public NeedsSlangFactAttribute()
    {
        if (!SlangCompiler.Available) Skip = "slangc was not found. Run build/fetch-slang.sh or set ENGINE_SLANGC.";
    }
}

/// <summary>Skipped where the <c>e3d</c> client was not built beside the tests (<see cref="Probes.Client"/>).</summary>
public sealed class NeedsClientFactAttribute : FactAttribute
{
    public NeedsClientFactAttribute()
    {
        if (Probes.Client.Value is null) Skip = "The e3d client was not built beside the tests. Build 3DEngine.slnx in the same configuration.";
    }
}

/// <summary>Skipped where <c>slangc</c> is not found or no Vulkan device starts offscreen.</summary>
public sealed class NeedsVulkanFactAttribute : FactAttribute
{
    public NeedsVulkanFactAttribute()
    {
        if (!SlangCompiler.Available) Skip = "slangc was not found. Run build/fetch-slang.sh or set ENGINE_SLANGC.";
        // CI sets E3D_REQUIRE_VULKAN where it installs a device, so a device that does not start
        // there fails the render tests rather than skipping them all to a green run.
        else if (!Probes.Vulkan.Value && Environment.GetEnvironmentVariable("E3D_REQUIRE_VULKAN") != "1")
            Skip = "No Vulkan device starts offscreen here. A software one, such as lavapipe, is enough.";
    }

    /// <inheritdoc cref="SplitOnTheCpu"/>
    public bool SplitAtWindowSize { get => _split; set => Skip ??= (_split = value) ? SplitOnTheCpu.Skip() : null; }

    /// <inheritdoc cref="SplitThroughTheField"/>
    public bool SplitAlongMeshes { get => _meshes; set => Skip ??= (_meshes = value) ? SplitThroughTheField.Skip() : null; }

    /// <summary>
    /// Whether the test runs in its whole form alone (<see cref="WholeForm"/>), for a test with no
    /// case its short form could leave out, skipped where that form would run.
    /// </summary>
    public bool WholeFormAlone { get => _whole; set => Skip ??= (_whole = value) ? WholeForm.Skip() : null; }

    private bool _split;
    private bool _meshes;
    private bool _whole;
}

/// <summary>
/// Fails a drawing test with the probe's own error where <c>E3D_REQUIRE_VULKAN</c> asks for a
/// device and none started, before the test runs.
/// </summary>
/// <remarks>
/// Run without a device, each drawing test failed for what it then did not find, a renderer or a
/// capture, and a Windows run had 117 failures that read as the app's where the cause was one, the
/// driver's answer to the probe. They now fail with that answer, which a run's page gives as one
/// cause.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class RequiredDeviceAttribute : Xunit.Sdk.BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest)
    {
        if (Environment.GetEnvironmentVariable("E3D_REQUIRE_VULKAN") != "1" || Probes.VulkanError.Value is not { } error) return;
        if (methodUnderTest.IsDefined(typeof(NeedsVulkanFactAttribute)) || methodUnderTest.IsDefined(typeof(NeedsVulkanTheoryAttribute))
            || methodUnderTest.IsDefined(typeof(NeedsSplitTraceFactAttribute)) || methodUnderTest.IsDefined(typeof(NeedsSplitTraceTheoryAttribute)))
            throw new InvalidOperationException($"No Vulkan device started, which E3D_REQUIRE_VULKAN requires. The probe's error: {error.GetType().Name}: {error.Message}", error);
    }
}

/// <summary>A theory skipped as <see cref="NeedsVulkanFactAttribute"/> is, where no Vulkan device starts.</summary>
public sealed class NeedsVulkanTheoryAttribute : TheoryAttribute
{
    public NeedsVulkanTheoryAttribute()
    {
        if (new NeedsVulkanFactAttribute().Skip is { } reason) Skip = reason;
    }

    /// <inheritdoc cref="SplitOnTheCpu"/>
    public bool SplitAtWindowSize { get => _split; set => Skip ??= (_split = value) ? SplitOnTheCpu.Skip() : null; }

    private bool _split;
}

/// <summary>
/// The skip of a drawing test whose frames draw the split cascades at a window's size, which
/// <c>SplitAtWindowSize</c> sets, on a device that draws on its CPU and runs the split's kernels,
/// as lavapipe of Mesa 26.3 in the Windows job does, where those frames take past the time the
/// build gives a test. Global illumination's tests measured short on lavapipe carry none, so the
/// jobs on a CPU still draw the split at small sizes and read the guard, the store and the kernels.
/// Lavapipe before Mesa 26.3 makes no split stage
/// (<see cref="GraphicsAdapterInfo.FaultsSplitTrace"/>) and runs these tests, but for those that
/// read the split's light (<see cref="NeedsSplitTraceFactAttribute"/>).
/// </summary>
internal static class SplitOnTheCpu
{
    /// <summary>
    /// The words of the cause by which <c>build/test.py</c> counts the cases so skipped.
    /// </summary>
    public const string Cause = "draws the split cascades on its CPU";

    public static string? Skip() => Probes.Adapter.Value is { DeviceType: GraphicsDeviceType.Cpu, FaultsSplitTrace: false } adapter
        ? $"The Vulkan device here, {adapter.Name}, {Cause}, where this test's frames at the size it draws take past the time the build gives a test."
        : null;
}

/// <summary>
/// The form a drawing test takes whose frames the split cascades lengthen on a device that draws
/// them on its CPU (<see cref="SplitOnTheCpu"/>). Its whole form runs on a device that draws on its
/// GPU, on lavapipe before Mesa 26.3, which makes no split stage, and wherever
/// RC_LADDER is set, as in the RadianceCascades module's ladder's run. Elsewhere, as in the
/// Windows job, it takes its short form, fewer of its cases, qualities or sizes, so the job keeps
/// within the time the build gives it. The times such a test gives for its two forms are of the
/// test alone in its process on lavapipe of Mesa 26.3 on four of a desktop's cores
/// (LP_NUM_THREADS=4 taskset -c 0,2,4,6 dotnet test 3DEngine.Tests --filter, with VK_DRIVER_FILES
/// naming lavapipe and RC_LADDER set for the whole form).
/// </summary>
internal static class WholeForm
{
    /// <summary>Whether the whole form runs here.</summary>
    public static bool Here => Skip() is null;

    /// <summary>
    /// The cases of <paramref name="whole"/> where the whole form runs here, else those of
    /// <paramref name="brief"/>.
    /// </summary>
    public static T[] Cases<T>(T[] whole, T[] brief) => Here ? whole : brief;

    /// <summary>
    /// The skip of a case the short form leaves out, whose cause <c>build/test.py</c> counts as it
    /// counts <see cref="SplitOnTheCpu"/>'s.
    /// </summary>
    public static string? Skip() => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RC_LADDER"))
                                    && Probes.Adapter.Value is { DeviceType: GraphicsDeviceType.Cpu, FaultsSplitTrace: false } adapter
        ? $"The Vulkan device here, {adapter.Name}, {SplitOnTheCpu.Cause}, where this case runs in its test's whole form alone, on a device that draws on its GPU or where RC_LADDER is set."
        : null;
}

/// <summary>
/// A theory's case that runs in its test's whole form alone (<see cref="WholeForm"/>), and is
/// skipped where the test takes its short form, as <see cref="InlineDataAttribute"/> gives it
/// otherwise, and held on a device whose split's rays march the scene field for the cause
/// <see cref="HeldWithoutRays"/> names, as <see cref="HeldWithoutRaysAttribute"/> holds a case.
/// </summary>
[Xunit.Sdk.DataDiscoverer("Xunit.Sdk.DataDiscoverer", "xunit.core")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class WholeDataAttribute : Xunit.Sdk.DataAttribute
{
    private readonly object[] _data;
    private string? _held;

    public WholeDataAttribute(params object[] data)
    {
        _data = data;
        Skip = WholeForm.Skip();
    }

    /// <summary>
    /// The cause, one of <c>SplitHolds</c>' reasons, the case reads over its bound for where the
    /// split's rays march the scene field (<see cref="SplitThroughTheField"/>).
    /// </summary>
    public string HeldWithoutRays
    {
        get => _held ?? "";
        set
        {
            _held = value;
            Skip ??= SplitThroughTheField.Held(value);
        }
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [_data];
}

/// <summary>
/// The skip of a drawing test that reads what the split cascades' rays meet of the window's
/// meshes, which <c>SplitAlongMeshes</c> sets, on a device that makes a split stage and traces no
/// rays from a shader, as MoltenVK does, where the split's rays march the scene field and their
/// hits by a wall's foot take the store's probes' bounce as the hits on the wall above it do, so
/// the foot read against the wall tells nothing of the probes under the floor.
/// </summary>
internal static class SplitThroughTheField
{
    public static string? Skip() => Held("The split's hits by a wall's foot take the store's probes' bounce as the hits on the wall above it do, "
                                         + "and the foot reads within a level of the wall.");

    /// <summary>
    /// The skip of a case held on a device whose split's rays march the scene field, for
    /// <paramref name="cause"/>, the reason the case reads over its bound there.
    /// </summary>
    public static string? Held(string cause) => Probes.Adapter.Value is { FaultsSplitTrace: false } adapter && !Probes.RayQuery.Value
        ? $"The Vulkan device here, {adapter.Name}, traces no rays from a shader, so the split cascades' rays march the scene field. {cause}"
        : null;
}

/// <summary>
/// A theory's case held on a device whose split's rays march the scene field
/// (<see cref="SplitThroughTheField"/>), as a GPU that traces no rays from a shader and lavapipe
/// do, for the cause given, one of <c>SplitHolds</c>' reasons, and run as
/// <see cref="InlineDataAttribute"/> gives it on a device that traces the split's rays.
/// </summary>
[Xunit.Sdk.DataDiscoverer("Xunit.Sdk.DataDiscoverer", "xunit.core")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class HeldWithoutRaysAttribute : Xunit.Sdk.DataAttribute
{
    private readonly object[] _data;

    public HeldWithoutRaysAttribute(string cause, params object[] data)
    {
        _data = data;
        Skip = SplitThroughTheField.Held(cause);
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [_data];
}

/// <summary>Skipped as <see cref="NeedsVulkanFactAttribute"/> is, and where the device traces no rays from a shader.</summary>
public sealed class NeedsRayQueryFactAttribute : FactAttribute
{
    public NeedsRayQueryFactAttribute()
    {
        if (new NeedsVulkanFactAttribute().Skip is { } skip) Skip = skip;
        else if (!Probes.RayQuery.Value)
            Skip = "The Vulkan device here traces no rays from a shader. It lacks VK_KHR_ray_query or VK_KHR_acceleration_structure, "
                   + "or draws on its CPU, where the engine leaves them off.";
    }

    /// <inheritdoc cref="RaysOnTheCpuAttribute"/>
    public bool OnTheCpu { get => _cpu; set => Skip = (_cpu = value) && RaysOnTheCpuAttribute.Asked.Value ? null : Skip; }

    private bool _cpu;
}

/// <summary>Skipped as <see cref="NeedsRayQueryFactAttribute"/> is, for a theory.</summary>
public sealed class NeedsRayQueryTheoryAttribute : TheoryAttribute
{
    public NeedsRayQueryTheoryAttribute()
    {
        if (new NeedsRayQueryFactAttribute().Skip is { } reason) Skip = reason;
    }

    /// <inheritdoc cref="RaysOnTheCpuAttribute"/>
    public bool OnTheCpu { get => _cpu; set => Skip = (_cpu = value) && RaysOnTheCpuAttribute.Asked.Value ? null : Skip; }

    private bool _cpu;
}

/// <summary>
/// Turns the rays on for a test of the ray scene that <c>OnTheCpu</c> marks, on a device that draws
/// on its CPU, where <c>E3D_CPU_RAYS</c> is 1 as in the Linux job that runs the suite in order.
/// </summary>
/// <remarks>
/// The engine leaves such a device's rays off (<see cref="GraphicsDevice.CanQueryRays"/>), and
/// they are on for as long as a marked test runs, so every other test there reads the light the
/// field's march finds. The tests marked are those short enough on a CPU.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class RaysOnTheCpuAttribute : Xunit.Sdk.BeforeAfterTestAttribute
{
    // Whether the device draws on its CPU and runs the split's kernels, and the build asks.
    internal static readonly Lazy<bool> Asked = new(() => Environment.GetEnvironmentVariable("E3D_CPU_RAYS") == "1"
        && Probes.Adapter.Value is { DeviceType: GraphicsDeviceType.Cpu, FaultsSplitTrace: false });

    public override void Before(MethodInfo methodUnderTest)
    {
        if (!Marked(methodUnderTest) || !Asked.Value) return;
        // Read first, so the probe holds what every other test's device does.
        _ = Probes.RayQuery.Value;
        GraphicsDevice.RaysOnCpu = true;
    }

    public override void After(MethodInfo methodUnderTest)
    {
        if (Marked(methodUnderTest)) GraphicsDevice.RaysOnCpu = false;
    }

    private static bool Marked(MethodInfo test) =>
        test.GetCustomAttribute<NeedsRayQueryFactAttribute>() is { OnTheCpu: true }
        || test.GetCustomAttribute<NeedsRayQueryTheoryAttribute>() is { OnTheCpu: true };
}

/// <summary>
/// Skipped as <see cref="NeedsVulkanFactAttribute"/> is, and on lavapipe before Mesa 26.3, whose
/// compiled shader of the split cascades' kernel ends the process, so the engine makes no split
/// stage there (<see cref="GraphicsAdapterInfo.FaultsSplitTrace"/>) and draws no indirect light. A
/// drawing test that reads the split's light takes it, so such a device skips the test where it
/// would read none.
/// </summary>
public sealed class NeedsSplitTraceFactAttribute : FactAttribute
{
    public NeedsSplitTraceFactAttribute()
    {
        if (new NeedsVulkanFactAttribute().Skip is { } skip) Skip = skip;
        else if (Probes.Adapter.Value is { FaultsSplitTrace: true } adapter)
            Skip = $"The Vulkan device here, {adapter.Name} of Mesa {adapter.Driver}, ends the process in the split cascades' kernel, "
                   + "its compiled shader reading a buffer's descriptor through a null address, as lavapipe before Mesa 26.3 does, "
                   + "so the engine makes no split stage there and draws none of the indirect light this test reads.";
    }

    /// <inheritdoc cref="SplitOnTheCpu"/>
    public bool SplitAtWindowSize { get => _split; set => Skip ??= (_split = value) ? SplitOnTheCpu.Skip() : null; }

    /// <inheritdoc cref="SplitThroughTheField"/>
    public bool SplitAlongMeshes { get => _meshes; set => Skip ??= (_meshes = value) ? SplitThroughTheField.Skip() : null; }

    /// <summary>
    /// The cause the test is held for on a device whose split's rays march the scene field
    /// (<see cref="SplitThroughTheField.Held"/>), one of <c>SplitHolds</c>' reasons.
    /// </summary>
    public string? HeldWithoutRays { get => _held; set => Skip ??= (_held = value) is { } cause ? SplitThroughTheField.Held(cause) : null; }

    private bool _split;
    private bool _meshes;
    private string? _held;
}

/// <summary>Skipped as <see cref="NeedsSplitTraceFactAttribute"/> is, for a theory.</summary>
public sealed class NeedsSplitTraceTheoryAttribute : TheoryAttribute
{
    public NeedsSplitTraceTheoryAttribute()
    {
        if (new NeedsSplitTraceFactAttribute().Skip is { } reason) Skip = reason;
    }

    /// <inheritdoc cref="SplitOnTheCpu"/>
    public bool SplitAtWindowSize { get => _split; set => Skip ??= (_split = value) ? SplitOnTheCpu.Skip() : null; }

    private bool _split;
}

/// <summary>
/// Skipped as <see cref="NeedsVulkanFactAttribute"/> is, and on a device that draws on its CPU,
/// where the frames the test reads take past the time the build gives a test. Lavapipe, whose
/// driver before Mesa 26.3 ends the process in the split cascades' kernel, is such a device.
/// </summary>
public sealed class NeedsGpuFactAttribute : FactAttribute
{
    public NeedsGpuFactAttribute()
    {
        if (new NeedsVulkanFactAttribute().Skip is { } skip) Skip = skip;
        else if (Probes.Adapter.Value is { DeviceType: GraphicsDeviceType.Cpu } adapter)
            Skip = $"The Vulkan device here, {adapter.Name}, draws on its CPU, where the frames this test reads take past the time the build gives a test.";
    }
}

/// <summary>A theory skipped as <see cref="NeedsGpuFactAttribute"/> is.</summary>
public sealed class NeedsGpuTheoryAttribute : TheoryAttribute
{
    public NeedsGpuTheoryAttribute()
    {
        if (new NeedsGpuFactAttribute().Skip is { } reason) Skip = reason;
    }
}

/// <summary>Skipped where SDL opens no audio device, not even its dummy driver's.</summary>
public sealed class NeedsAudioDeviceFactAttribute : FactAttribute
{
    public NeedsAudioDeviceFactAttribute()
    {
        if (!Probes.Audio.Value) Skip = "SDL opens no audio device here, not even its dummy driver's.";
    }
}

/// <summary>
/// A theory skipped where the files the process has open cannot be told. Linux lists them under
/// <c>/proc/self/fd</c> and Windows refuses a file open elsewhere to one opened alone, and macOS
/// does neither.
/// </summary>
public sealed class NeedsOpenFilesTheoryAttribute : TheoryAttribute
{
    public NeedsOpenFilesTheoryAttribute()
    {
        if (NeedsOpenFilesFactAttribute.Missing() is { } reason) Skip = reason;
    }
}

/// <summary>Skipped as <see cref="NeedsOpenFilesTheoryAttribute"/> is, and where <c>slangc</c> is not found when the constructor is told it is needed.</summary>
public sealed class NeedsOpenFilesFactAttribute : FactAttribute
{
    public NeedsOpenFilesFactAttribute(bool slang = false)
    {
        if (Missing() is { } reason) Skip = reason;
        else if (slang && !SlangCompiler.Available) Skip = "slangc was not found. Run build/fetch-slang.sh or set ENGINE_SLANGC.";
    }

    internal static string? Missing() =>
        OperatingSystem.IsWindows() || Directory.Exists("/proc/self/fd")
            ? null
            : "This system neither lists a process's open files under /proc/self/fd nor refuses an open file to one opened alone.";
}

/// <summary>
/// Skipped where the checkout does not hold the commit a test reads, as a copy of the files alone or
/// a checkout of the last commit only, which the workflow makes. With no commit named it is the one
/// N 7.2 reads the messages from.
/// </summary>
public sealed class NeedsHistoryFactAttribute : FactAttribute
{
    public NeedsHistoryFactAttribute() : this(NormTests.MessagesFrom, "from which N 7.2 reads the messages")
    {
    }

    /// <summary>Skipped where the checkout does not hold <paramref name="commit"/>, the skip saying what the test reads from it in <paramref name="read"/>.</summary>
    public NeedsHistoryFactAttribute(string commit, string read)
    {
        try
        {
            NormTests.Git("rev-parse", "--verify", "--quiet", commit + "^{commit}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Skip = $"This checkout does not hold commit {commit}, {read}, or git is not on PATH.";
        }
    }
}

internal static class Probes
{
    // Why no Vulkan device started, the probe's own exception, or null where one did.
    public static readonly Lazy<Exception?> VulkanError = new(() =>
    {
        try
        {
            using var device = new GraphicsDevice();
            device.Initialize(new OffscreenSurface(1, 1), "probe");
            return device.IsInitialized ? null : new InvalidOperationException("The device did not initialize, and said nothing of why.");
        }
        catch (Exception ex)
        {
            return ex;
        }
    });

    public static readonly Lazy<bool> Vulkan = new(() => VulkanError.Value is null);

    // Whether the device traces rays from a shader, which its probe says once it has started.
    public static readonly Lazy<bool> RayQuery = new(() =>
    {
        if (!Vulkan.Value) return false;
        using var device = new GraphicsDevice();
        device.Initialize(new OffscreenSurface(1, 1), "probe");
        return device.CanQueryRays;
    });

    // The device's adapter, its name, kind and driver's version, or null where none started.
    public static readonly Lazy<GraphicsAdapterInfo?> Adapter = new(() =>
    {
        if (!Vulkan.Value) return null;
        using var device = new GraphicsDevice();
        device.Initialize(new OffscreenSurface(1, 1), "probe");
        return device.AdapterInfo;
    });

    // The name Python runs by, python3 where it is, as on Linux and macOS, and python on Windows.
    public static readonly Lazy<string?> Python = new(() =>
    {
        foreach (var name in new[] { "python3", "python" })
        {
            try
            {
                using var python = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(name, "--version") { RedirectStandardOutput = true, RedirectStandardError = true });
                if (python is null) continue;
                python.WaitForExit(10_000);
                if (python.HasExited && python.ExitCode == 0) return name;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Not on PATH.
            }
        }
        return null;
    });

    // Whether the Python found has Pillow, which build/animate.py writes with where it is installed.
    public static readonly Lazy<bool> Pillow = new(() =>
    {
        if (Python.Value is not { } python) return false;
        using var check = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(python, "-c \"import PIL\"") { RedirectStandardOutput = true, RedirectStandardError = true });
        if (check is null) return false;
        if (check.WaitForExit(60_000)) return check.ExitCode == 0;
        check.Kill(entireProcessTree: true);
        return false;
    });

    // The e3d client the suite's own build made in the suite's configuration, or null where there is
    // none, which build/animate.py runs in place of building one. The tests run from
    // 3DEngine.Tests/bin/<configuration>/<framework>, and the client is built beside them in the same two.
    public static readonly Lazy<string?> Client = new(() =>
    {
        var framework = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var client = Path.Combine(Api.CheatsheetTests.RepoRoot(), "3DEngine.Cli", "bin", framework.Parent!.Name, framework.Name, OperatingSystem.IsWindows() ? "e3d.exe" : "e3d");
        return File.Exists(client) ? client : null;
    });

    // Which of cwebp and ImageMagick build/webp.sh finds, cwebp first as it takes it, or null for neither.
    public static readonly Lazy<string?> WebP = new(() =>
    {
        try
        {
            using var shell = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("bash", "-c \"command -v cwebp || command -v magick || command -v convert\"")
                { RedirectStandardOutput = true, RedirectStandardError = true });
            if (shell is null) return null;
            var found = shell.StandardOutput.ReadToEnd().Trim();
            shell.WaitForExit(10_000);
            return found.Length > 0 ? Path.GetFileName(found.Split('\n')[0]) : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    });

    public static readonly Lazy<bool> Audio = new(() =>
    {
        using var backend = new SdlAudioBackend();
        backend.Initialize();
        return backend.IsInitialized;
    });
}

/// <summary>Skipped where build/package holds no engine package, unless <c>E3D_REQUIRE_PACKAGE</c> is set.</summary>
public sealed class NeedsPackageFactAttribute : FactAttribute
{
    public NeedsPackageFactAttribute()
    {
        // The pack workflow sets it after build/pack.sh, so a package that was not made fails there.
        if (Package.PackageContentsTests.Newest() is null && Environment.GetEnvironmentVariable("E3D_REQUIRE_PACKAGE") != "1")
            Skip = "build/package holds no 3DEngine package. build/pack.sh makes one.";
    }
}

/// <summary>
/// Skipped where build/package holds no engine package, unless <c>E3D_REQUIRE_PACKAGE</c> is set, or
/// where neither <c>python3</c> nor <c>python</c> runs, for a script that builds against the package.
/// </summary>
public sealed class NeedsPackageAndPythonFactAttribute : FactAttribute
{
    public NeedsPackageAndPythonFactAttribute()
    {
        if (Package.PackageContentsTests.Newest() is null && Environment.GetEnvironmentVariable("E3D_REQUIRE_PACKAGE") != "1")
            Skip = "build/package holds no 3DEngine package. build/pack.sh makes one.";
        else if (Probes.Python.Value is null)
            Skip = "Neither python3 nor python runs here.";
    }
}

/// <summary>
/// Skipped on Windows, whose jobs encode no picture, or where neither cwebp nor ImageMagick is on
/// PATH, for a test of <c>build/webp.sh</c>.
/// </summary>
public sealed class NeedsWebPFactAttribute : FactAttribute
{
    public NeedsWebPFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "No job encodes a picture on Windows.";
        else if (Probes.WebP.Value is null) Skip = "Neither cwebp nor ImageMagick is on PATH.";
    }
}

/// <summary>Skipped where neither <c>python3</c> nor <c>python</c> runs, which the workflow's runners all have.</summary>
public sealed class NeedsPythonFactAttribute : FactAttribute
{
    public NeedsPythonFactAttribute()
    {
        if (Probes.Python.Value is null) Skip = "Neither python3 nor python runs here.";
    }
}

/// <summary>
/// Skipped where neither <c>python3</c> nor <c>python</c> runs, or where the writer a test of
/// <c>build/animate.py</c> asks for is not there, the engine's through the client the suite's build
/// made or Pillow.
/// </summary>
public sealed class NeedsAnimateTheoryAttribute : TheoryAttribute
{
    public NeedsAnimateTheoryAttribute(bool pillow = false)
    {
        if (Probes.Python.Value is null) Skip = "Neither python3 nor python runs here.";
        else if (pillow && !Probes.Pillow.Value) Skip = "Pillow is not installed for build/animate.py to write with.";
        else if (!pillow && Probes.Client.Value is null) Skip = "No e3d client is built beside the suite, which the build of the solution makes.";
    }
}

/// <inheritdoc cref="NeedsAnimateTheoryAttribute"/>
public sealed class NeedsAnimateFactAttribute : FactAttribute
{
    public NeedsAnimateFactAttribute(bool pillow = false)
    {
        if (Probes.Python.Value is null) Skip = "Neither python3 nor python runs here.";
        else if (pillow && !Probes.Pillow.Value) Skip = "Pillow is not installed for build/animate.py to write with.";
        else if (!pillow && Probes.Client.Value is null) Skip = "No e3d client is built beside the suite, which the build of the solution makes.";
    }
}

/// <summary>Skipped where neither <c>python3</c> nor <c>python</c> runs.</summary>
public sealed class NeedsPythonTheoryAttribute : TheoryAttribute
{
    public NeedsPythonTheoryAttribute()
    {
        if (Probes.Python.Value is null) Skip = "Neither python3 nor python runs here.";
    }
}

/// <summary>
/// Skipped on Windows, or where neither <c>python3</c> nor <c>python</c> runs, for a script that
/// runs a step in bash, which only the Linux jobs do.
/// </summary>
/// <remarks>The <c>bash</c> a Windows runner finds first may be WSL's, which runs no step here.</remarks>
public sealed class NeedsPythonAndBashFactAttribute : FactAttribute
{
    public NeedsPythonAndBashFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "The steps build/step.py runs are run on Linux alone.";
        else if (Probes.Python.Value is null) Skip = "Neither python3 nor python runs here.";
    }
}

/// <summary>
/// Skipped on Windows, for a script the pack job runs in bash on Linux alone, which a test drives
/// with git and curl.
/// </summary>
/// <remarks>The <c>bash</c> a Windows runner finds first may be WSL's, which has no git of the checkout's.</remarks>
public sealed class NeedsBashFactAttribute : FactAttribute
{
    public NeedsBashFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "The pack job runs its scripts on Linux alone.";
    }
}

/// <summary>
/// Skipped where no Vulkan device starts, or off Linux, for a test that opens a window on SDL's
/// offscreen video driver, which draws through <c>VK_EXT_headless_surface</c>.
/// </summary>
/// <remarks>
/// Mesa's lavapipe, which the Linux jobs draw on, offers the extension, and the Windows and macOS
/// jobs' devices are not known to.
/// </remarks>
public sealed class NeedsHeadlessWindowFactAttribute : FactAttribute
{
    public NeedsHeadlessWindowFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "A window on SDL's offscreen driver draws through VK_EXT_headless_surface, which the Linux jobs' device offers.";
        else if (new NeedsVulkanFactAttribute().Skip is { } reason) Skip = reason;
    }
}

/// <summary>
/// Skipped on Windows, whose files carry no Unix owner, and where the tests run as the superuser,
/// who owns every file a test would hold for another user's.
/// </summary>
public sealed class NeedsUnixUserFactAttribute : FactAttribute
{
    public NeedsUnixUserFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "A file on Windows carries no Unix owner.";
        else if (OwnFiles.UserId == 0) Skip = "Run as the superuser, every file a test reads is the user's own.";
    }
}

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace Engine.Tests.Scripts;

/// <summary>
/// <c>build/test.py</c>, which runs the suite in the workflow and on a contributor's machine, writes a
/// page within its limits whatever the run held, and says a process that is lost and runs the suite
/// again in parts after it.
/// </summary>
/// <remarks>
/// The path taken after a loss runs on no day the suite passes, so these tests keep it working. A
/// stand-in for <c>dotnet</c> (<c>dotnet_standin.py</c>) hangs, grows or dies where the suite would
/// run whole and passes its parts, so they need no <c>dotnet</c> and no suite.
/// </remarks>
[Trait("Category", "Unit")]
public sealed class TestScriptTests : IDisposable
{
    private static readonly string Root = Api.CheatsheetTests.RepoRoot();
    private readonly TestFolder _folder = new("engine-test-script-");

    public void Dispose() => _folder.Dispose();

    private static readonly string[] Causes =
        ["alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliett", "kilo", "lima"];

    [NeedsPythonFact]
    public void A_Page_Of_500_Failures_Of_12_Causes_Beside_100000_Lines_Of_Output_Keeps_To_Its_Limits()
    {
        // The most frequent cause first, the last two past the ten a page shows.
        int[] counts = [100, 80, 70, 60, 50, 40, 30, 25, 20, 12, 8, 5];
        var results = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>");
        int test = 0;
        for (int cause = 0; cause < Causes.Length; cause++)
            for (int i = 0; i < counts[cause]; i++, test++)
                results.Append($"<UnitTestResult testName=\"Engine.Tests.Area.Class{test % 7}.Test_{test}\" outcome=\"Failed\"><Output><ErrorInfo>")
                    .Append($"<Message>System.InvalidOperationException : the {Causes[cause]} system broke on frame {test} reading /tmp/run{test}/state.bin")
                    .Append(string.Concat(Enumerable.Range(1, 7).Select(line => $"\n  a place it names, {line} of 7")))
                    .Append("</Message>")
                    .Append($"<StackTrace>   at Engine.{char.ToUpperInvariant(Causes[cause][0])}{Causes[cause][1..]}System.Run(Int32 frame) in /src/Systems/Run.cs:line {test}\n")
                    .Append($"   at Engine.Tests.Area.Class{test % 7}.Test_{test}() in /src/Tests/Class.cs:line 12</StackTrace>")
                    .Append("</ErrorInfo></Output></UnitTestResult>");
        results.Append("</Results></TestRun>");
        File.WriteAllText(_folder.File("results.trx"), results.ToString());

        // Each line ended as on Windows, whose output the page is read from as well.
        var output = new StringBuilder();
        for (int i = 0; i < 100_000; i++)
            output.Append(i % 5 < 3 ? $"[ {i * 0.016:0.0000}s] [ERROR] [Engine.Schedule] A system threw on frame {i}" : $"[INFO ] read asset {i} of the level").Append("\r\n");
        File.WriteAllText(_folder.File("output.txt"), output.ToString());

        var (exit, _) = Script("--read", _folder.Path);

        exit.Should().Be(1, "tests failed");
        var page = File.ReadAllLines(_folder.File("digest.md"));
        page.Length.Should().BeLessThanOrEqualTo(200);
        page.Should().OnlyContain(line => line.Length <= 240);
        var text = string.Join("\n", page);
        text.Should().Contain("500 failed, of 12 causes");
        foreach (var cause in Causes[..10]) text.Should().Contain($"the {cause} system broke", "each of the first ten causes is named");
        text.Should().NotContain("the kilo system").And.NotContain("the lima system");
        text.Should().Contain("**100 × System.InvalidOperationException** at `Engine.AlphaSystem.Run`", "a cause counts the tests it failed, with the engine's first frame");
        text.Should().Contain("60,000 ×", "a line the output repeats with its numbers changing is one line with its count");
        text.Should().Contain("a place it names, 4 of 7").And.NotContain("a place it names, 5 of 7").And.Contain("(3 lines more)",
            "a cause shows the first five lines of its message and counts the rest");
        File.Exists(_folder.File("digest.json")).Should().BeTrue();

        // As a run on GitHub gives them, where the annotations are all a reader who is not signed
        // in sees, ten errors, each a cause whole, and a notice with the head and the repeated lines.
        var (_, annotated) = Script(new Dictionary<string, string> { ["GITHUB_ACTIONS"] = "true", ["GITHUB_STEP_SUMMARY"] = _folder.File("summary.md") }, "--read", _folder.Path);
        var lines = Lines(annotated);
        var errors = lines.Where(line => line.StartsWith("::error ", StringComparison.Ordinal)).ToList();
        errors.Should().HaveCount(10);
        errors.Should().OnlyContain(line => line.Contains("%0Aat Engine.", StringComparison.Ordinal) && line.Contains("`Engine.Tests.Area.Class", StringComparison.Ordinal),
            "each carries its cause's frames and tests");
        lines.Should().ContainSingle(line => line.StartsWith("::notice ", StringComparison.Ordinal) && line.Contains("500 failed") && line.Contains("60,000 ×"));
        File.ReadAllText(_folder.File("summary.md")).Should().Contain("500 failed, of 12 causes", "the page is the job's summary");
    }

    [NeedsPythonFact]
    public void The_Repeated_Lines_Are_Warnings_Errors_And_Lines_Of_No_Level_And_None_Leaves_The_Section_Out()
    {
        File.WriteAllText(_folder.File("results.trx"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
            + "<UnitTestResult testName=\"Engine.Tests.Area.Class.Test\" outcome=\"Passed\" /></Results></TestRun>");
        // The engine's banner, as each app's start logs it, and an info line of no use repeated.
        var banners = new StringBuilder();
        for (int i = 0; i < 2190; i++)
            banners.AppendLine($"[ {i * 0.016:0.0000}s] [INFO ] [Engine] {new string('=', 56)}")
                .AppendLine($"[ {i * 0.016:0.0000}s] [DEBUG] [Engine.Assets] read asset {i} of the level");
        File.WriteAllText(_folder.File("output.txt"), banners.ToString());

        Script("--read", _folder.Path);
        File.ReadAllText(_folder.File("digest.md")).Should().NotContain("Repeated most", "no line logged as a warning or an error repeated");

        var errors = new StringBuilder(banners.ToString());
        for (int frame = 0; frame < 3; frame++)
            errors.AppendLine($"[ {frame * 0.016:0.0000}s] [ERROR] [Engine.Schedule] System 'Spin' from Game threw on frame {frame}")
                .AppendLine("System.InvalidOperationException: the spin has no wheel");
        File.WriteAllText(_folder.File("output.txt"), errors.ToString());

        Script("--read", _folder.Path);
        var page = File.ReadAllText(_folder.File("digest.md"));
        // Each repeated line shown as the last of its kind, so one that counts as it goes says how
        // far it got.
        page.Should().Contain("### Repeated most in the output")
            .And.Contain("- 3 × `[ 0.0320s] [ERROR] [Engine.Schedule] System 'Spin' from Game threw on frame 2`")
            .And.Contain("- 3 × `System.InvalidOperationException: the spin has no wheel`", "a line with no level, as an exception's, counts as well")
            .And.NotContain("====").And.NotContain("read asset");
    }

    /// <summary>
    /// Two cases of a theory whose arguments are cut to the same name are both counted, as the
    /// suite's own tally counts them, and the same cases read again from a part are not, so a run
    /// cut short of one cannot pass for a whole one.
    /// </summary>
    [NeedsPythonFact]
    public void Two_Cases_Of_A_Theory_Cut_To_One_Name_Are_Counted_Apart()
    {
        // The three middle dots end a theory case's name cut short in a results file, quoted as the
        // file holds them.
        const string cut = "Engine.Tests.Scripts.ScriptTests.Compiles(script: &quot;[Behavior] public partial struct&quot;···)";
        var cases = $"<UnitTestResult testName=\"{cut}\" outcome=\"Passed\" /><UnitTestResult testName=\"{cut}\" outcome=\"Passed\" />";
        foreach (var file in new[] { "results-the-suite.trx", "results-ScriptTests.trx" })
            File.WriteAllText(_folder.File(file),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
                + cases + "</Results></TestRun>");

        Script("--read", _folder.Path);
        File.ReadAllLines(_folder.File("digest.md"))[0].Should().Contain("2 passed, 0 failed, 0 skipped");
    }

    /// <summary>
    /// The head counts among the skipped the cases skipped where the device draws the split
    /// cascades on its CPU, so a job on lavapipe says on its page and in its notice how many it
    /// left out.
    /// </summary>
    [NeedsPythonFact]
    public void The_Head_Counts_The_Cases_Skipped_For_The_Split_Cascades_Drawn_On_The_Devices_CPU()
    {
        static string Skipped(string test, string cause) =>
            $"<UnitTestResult testName=\"Engine.Tests.Area.Class.{test}\" outcome=\"NotExecuted\"><Output><ErrorInfo>"
            + $"<Message>{cause}</Message></ErrorInfo></Output></UnitTestResult>";
        var split = $"The Vulkan device here, llvmpipe (LLVM 20.1.8, 256 bits), {SplitOnTheCpu.Cause}, where this test's frames take long.";
        File.WriteAllText(_folder.File("results.trx"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
            + "<UnitTestResult testName=\"Engine.Tests.Area.Class.Drawn\" outcome=\"Passed\" />"
            + Skipped("Wide", split) + Skipped("Wider", split) + Skipped("Heard", "SDL opens no audio device here, not even its dummy driver's.")
            + "</Results></TestRun>");

        Script("--read", _folder.Path);
        File.ReadAllLines(_folder.File("digest.md"))[0].Should()
            .Contain("1 passed, 0 failed, 3 skipped, 2 of them for the split cascades drawn on the device's CPU, 0 without a result");

        var (_, annotated) = Script(new Dictionary<string, string> { ["GITHUB_ACTIONS"] = "true", ["GITHUB_STEP_SUMMARY"] = _folder.File("summary.md") }, "--read", _folder.Path);
        Lines(annotated).Should().ContainSingle(line => line.StartsWith("::notice ", StringComparison.Ordinal)
            && line.Contains("3 skipped, 2 of them for the split cascades drawn on the device's CPU"), "the job's notice carries the head");
    }

    [NeedsPythonTheory]
    [InlineData("hang", "ended at its time limit")]
    [InlineData("grow", "ended at its memory limit")]
    [InlineData("die", "lost to a crash")]
    [InlineData("die-unsaid", "lost to a crash")]
    public void A_Lost_Process_Is_Said_First_And_The_Suite_Runs_Again_In_Parts(string mode, string said)
    {
        // dotnet-dump's stand-in reads the minidump a death leaves. The growing stand-in is given a
        // minute rather than the six seconds the hang is given, since on a slow runner it may not
        // reach the memory limit within six seconds, and the page then says the time limit, so the
        // memory limit comes first on any runner.
        var minutes = mode == "grow" ? "1" : "0.1";
        var (exit, log) = Script(new Dictionary<string, string> { ["E3D_DOTNET_DUMP"] = $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_dump_standin.py" },
            mode, "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py",
            "--results", _folder.Path, "--timeout-minutes", minutes, "--memory-mb", "200");

        exit.Should().Be(mode == "hang" ? 0 : 1, mode == "hang" ? "the parts gave every test of a run lost to its time a result" : "a process was lost to a fault");
        var page = File.ReadAllLines(_folder.File("digest.md"));
        page[0].Should().Contain("80 passed, 0 failed, 0 skipped, 0 without a result", "the parts ran every test the suite lists");
        page.First(line => line.StartsWith("### ", StringComparison.Ordinal)).Should().StartWith($"### Lost: the suite, {said}");
        page.Should().Contain(line => line.StartsWith("- Api: 34 passed", StringComparison.Ordinal), "the part runs the tests the whole run gave no result")
            .And.Contain(line => line.StartsWith("- Rendering: 40 passed", StringComparison.Ordinal))
            .And.Contain(line => line.StartsWith("- everything else: 5 passed", StringComparison.Ordinal));
        log.TrimEnd().Should().EndWith("end of the page " + new string('=', 30), "the page ends the log");
        if (mode == "grow")
            page.Should().Contain(line => line.Contains(" MB at most after `Engine.Tests.Api.Calls.Answers_0`"),
                "the test the process had ended last when it held the most is named beside it");
        if (mode == "die")
        {
            // createdump says the thread the crash came on and its signal, which the dump is read at.
            page.Should().Contain("    dotnet-dump read `testhost-4242.dmp`, its crash on thread OS id 0x1a2e on signal 11, SIGSEGV, a read or write of memory not mapped, "
                    + "as createdump said, a thread the runtime does not run, as a driver's or a native library's",
                    "the thread createdump names is read, not the one dotnet-dump marks current")
                .And.Contain("    at libMoltenVK.dylib!MVKBuffer::flushToDevice")
                .And.Contain("    at libMoltenVK.dylib!MVKQueueSubmission::execute", "with its native frames and their modules");
            File.ReadAllText(Path.Combine(_folder.Path, "dumps", "testhost-4242.dmp.txt")).Should().Contain("> setthread --tid 6702 ; clrstack -f");
        }
        if (mode == "die-unsaid")
        {
            page.Should().Contain("The test had got as far as `[leak test] app 37 of 100`", "a test's own progress says where a crash came")
                .And.Contain("It left the minidump `testhost-4242.dmp` among the results, under `dumps`");
            page.Should().Contain("    dotnet-dump read `testhost-4242.dmp`, written for thread 1, OS id 0x1a2c, a thread the runtime does not run, as a driver's or a native library's",
                    "with no word from createdump the dump is read at the thread it was written for")
                .And.Contain("    It holds no managed frames, and the threads that do were in")
                .And.Contain("      0x1a2b: 3DEngine.dll!Engine.GraphicsDevice.DestroyLogicalDevice() in GraphicsDevice.Device.cs:204"
                    + " < 3DEngine.dll!Engine.GraphicsDevice.Dispose() in GraphicsDevice.cs:202 < 3DEngine.dll!Engine.Renderer.Dispose()",
                    "a fault on a thread of no managed code says what each managed thread was in");
            page.Should().NotContain(line => line.Contains("0x1a2d:"), "a thread with no frames of its own is left out");
            File.ReadAllText(Path.Combine(_folder.Path, "dumps", "testhost-4242.dmp.txt")).Should().Contain("> clrstack -all -f",
                "and the whole of what it read is kept beside the dump");
        }
    }

    [NeedsPythonFact]
    public void A_Whole_Run_Lost_Near_Its_End_Runs_Again_Only_The_Parts_Holding_Tests_It_Gave_No_Result()
    {
        // A whole run that ends every test of Api, each in under a millisecond, and of NormTests,
        // one of them failing, and ten of Rendering's forty, before its time runs out, as a runner
        // of a slow processor may run out its hour near the end, and every part run again from the
        // start takes the job past its limit with no page written. Rendering runs its thirty left
        // rather than all forty again.
        var (exit, log) = Script("most", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py",
            "--results", _folder.Path, "--timeout-minutes", "0.1");

        exit.Should().Be(1, "a process was lost and a test failed");
        var page = File.ReadAllLines(_folder.File("digest.md"));
        page[0].Should().Contain("79 passed, 1 failed, 0 skipped, 0 without a result", "the tests that ended in the whole run count as they ended");
        Lines(log).Should().Contain("Api: every test ended in the whole run, so it is not run again", "a test that ended in under a millisecond has its result")
            .And.Contain("everything else: every test ended in the whole run, so it is not run again")
            .And.Contain("Rendering: 30 of its 40 tests had no result in the whole run, so those alone run again");
        page.Should().Contain(line => line.StartsWith("- Rendering: 30 passed", StringComparison.Ordinal), "the part holding tests without a result runs those again")
            .And.NotContain(line => line.StartsWith("- Api:", StringComparison.Ordinal));
        page.SkipWhile(line => line != "Its slowest tests that ended:").Skip(1).Take(5).Should().Equal(
            "    `Engine.Tests.Rendering.Drawing.Draws_9` 1 m 3 s", "    `Engine.Tests.Rendering.Drawing.Draws_8` 56 s",
            "    `Engine.Tests.Rendering.Drawing.Draws_7` 49 s", "    `Engine.Tests.Rendering.Drawing.Draws_6` 42 s",
            "    `Engine.Tests.Rendering.Drawing.Draws_5` 35 s");
        string.Join("\n", page).Should().Contain("1 failed, of 1 cause").And.Contain("Expected the rule to hold, but it did not.",
            "a failure the whole run printed is counted with its message");
    }

    [NeedsPythonFact]
    public void The_Tests_That_Failed_After_A_Failed_Compile_Run_Again_In_A_Process_Of_Their_Own()
    {
        // Metal's compiler may fail one kernel and die with its process, every pipeline after it
        // failing to be made, so the tests that failed after it run again where the compiler is
        // whole, and the test whose compile failed and one that failed before it keep their causes.
        var (exit, log) = Script(new Dictionary<string, string> { ["GITHUB_ACTIONS"] = "true", ["GITHUB_STEP_SUMMARY"] = _folder.File("summary.md") },
            "compile", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path);

        exit.Should().Be(1, "two tests failed");
        var page = File.ReadAllLines(_folder.File("digest.md"));
        page[0].Should().Contain("78 passed, 2 failed, 0 skipped, 0 without a result", "the tests after the failed compile passed in a process of their own");
        Lines(log).Should().Contain("the suite: 36 tests failed after `Engine.Tests.Rendering.Drawing.Draws_3` failed its compile, so they run again in a process of their own")
            .And.Contain(line => line.StartsWith("the suite after a failed compile: 36 passed, 0 failed", StringComparison.Ordinal), "Rendering's tests after it run alone");
        page.Should().Contain("- `Engine.Tests.Rendering.Drawing.Draws_3` failed its compile, and the 36 tests that failed after it in the suite "
            + "ran again in a process of their own, 36 of them passing");
        string.Join("\n", page).Should().Contain("Compute pipeline compile failed").And.Contain("Expected the floor to be lit, but it was dark.")
            .And.NotContain("ErrorInitializationFailed", "no test that failed after the compile keeps that failure");
    }

    [NeedsPythonFact]
    public void A_Class_Named_In_A_Split_Runs_In_A_Process_Of_Its_Own_And_The_Rest_Are_Dealt_Without_It()
    {
        // Global illumination's one class takes most of the time of the part it falls in, and no
        // deal of the classes by name keeps it apart.
        var (exit, log) = Script("--parts", "--split", "Rendering=2+Lighting", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py",
            "--results", _folder.Path);

        exit.Should().Be(0);
        File.ReadAllLines(_folder.File("digest.md"))[0].Should().Contain("80 passed, 0 failed, 0 skipped, 0 without a result", "each test runs in one process");
        Lines(log).Should().Contain(line => line.StartsWith("Rendering Lighting: 5 passed", StringComparison.Ordinal), "the class named runs alone")
            .And.Contain(line => line.StartsWith("Rendering 1: 5 passed", StringComparison.Ordinal), "the rest are dealt by their names, Shadows to the first")
            .And.Contain(line => line.StartsWith("Rendering 2: 30 passed", StringComparison.Ordinal), "and the last takes what the others leave but the class named");
    }

    [NeedsPythonFact]
    public void A_Class_Added_To_A_Split_Part_Moves_No_Other_To_Another_Process()
    {
        // Dealt in turn, a class added would move every class named after it, and two slow classes
        // could come to share a process and run out its time.
        var before = Processes(null);
        before.Select(p => p.Class).Should().BeEquivalentTo(["Drawing", "Lighting", "Shadows"], "each class runs in one process");
        before.Select(p => p.Process).Distinct().Should().HaveCount(2, "the part runs in two");
        foreach (var added in new[] { "Ambient", "Fog", "Zoom" })
            Processes(added).Where(p => p.Class != added).Should().BeEquivalentTo(before, $"{added} takes its own process by its name and leaves the others theirs");

        // The process each of the part's classes ran in, by the results file that holds its tests.
        (string Class, string Process)[] Processes(string? added)
        {
            var results = Path.Combine(_folder.Path, added ?? "before");
            var environment = new Dictionary<string, string>();
            if (added is not null) environment["E3D_STANDIN_ADDED"] = added;
            var (exit, log) = Script(environment, "--parts", "--split", "Rendering=2",
                "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", results);
            exit.Should().Be(0, log);
            return [.. Directory.GetFiles(results, "results-Rendering-*.trx").SelectMany(file => Regex.Matches(File.ReadAllText(file), @"testName=""Engine\.Tests\.Rendering\.(\w+)\.")
                .Select(test => (test.Groups[1].Value, Path.GetFileName(file)))).Distinct()];
        }
    }

    [NeedsPythonFact]
    public void A_Class_Dealt_To_Processes_By_Its_Methods_Is_Reported_As_The_One_Class_Its_Times_Added()
    {
        // Global illumination's class can run out a part's time limit alone, so its methods are
        // dealt to processes in turn, and its time in them is reported added, to be read against
        // the class's time in one.
        var (_, log) = Script(new Dictionary<string, string> { ["E3D_STANDIN_HANG"] = "Drawing" }, "--parts", "--split", "Rendering=2+Drawing/2",
            "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path, "--timeout-minutes", "0.05");

        Lines(log).Should().Contain(line => line.StartsWith("Rendering Drawing 1: 15 passed", StringComparison.Ordinal), "the class's methods are dealt in turn")
            .And.Contain(line => line.StartsWith("Rendering Drawing 2: 15 passed", StringComparison.Ordinal), "and the last takes the rest");
        var processes = JsonDocument.Parse(File.ReadAllText(_folder.File("digest.json"))).RootElement.GetProperty("processes").EnumerateArray()
            .Where(p => p.GetProperty("label").GetString()!.Contains("Drawing", StringComparison.Ordinal)).ToList();
        processes.Should().ContainSingle("the page reports the class as one").Which.GetProperty("label").GetString().Should().Be("Rendering Drawing");
        processes[0].GetProperty("seconds").GetInt32().Should().BeGreaterThanOrEqualTo(6, "its time is its two processes' added, each held to its 3 seconds");
        var page = File.ReadAllLines(_folder.File("digest.md"));
        page.Should().ContainSingle(line => line.StartsWith("### Lost: Rendering Drawing,", StringComparison.Ordinal));
        page.SkipWhile(line => line != "Its slowest tests that ended:").Skip(1).Take(5).Should().Equal(
            "    `Engine.Tests.Rendering.Drawing.Draws_29` 3 m 23 s", "    `Engine.Tests.Rendering.Drawing.Draws_28` 3 m 16 s",
            "    `Engine.Tests.Rendering.Drawing.Draws_27` 3 m 9 s", "    `Engine.Tests.Rendering.Drawing.Draws_26` 3 m 2 s",
            "    `Engine.Tests.Rendering.Drawing.Draws_25` 2 m 55 s");
    }

    [NeedsPythonFact]
    public void A_Whole_Run_Lost_To_Its_Time_Whose_Parts_Give_Every_Test_A_Passing_Result_Passes_With_A_Notice()
    {
        // A whole run may run out its hour and its parts then pass every test, where an exit code
        // of 1 would skip the pack job on a suite with nothing failing.
        var (exit, log) = Script(new Dictionary<string, string> { ["GITHUB_ACTIONS"] = "true", ["GITHUB_STEP_SUMMARY"] = _folder.File("summary.md") },
            "hang", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path, "--timeout-minutes", "0.1");

        exit.Should().Be(0, "every test has a result and none failed");
        var lines = Lines(log);
        lines.Should().NotContain(line => line.StartsWith("::error ", StringComparison.Ordinal), "a run lost to its time alone is no failure");
        lines.Should().ContainSingle(line => line.StartsWith("::notice title=Lost to its time", StringComparison.Ordinal)).Which.Should()
            .Contain("the suite").And.Contain("ended at its time limit", "the loss is said with its figures");
    }

    [NeedsPythonFact]
    public void A_Suite_Run_Again_Shuffled_By_A_Seed_Names_The_Seed_Where_It_Fails()
    {
        var (exit, log) = Script(new Dictionary<string, string> { ["GITHUB_ACTIONS"] = "true", ["GITHUB_STEP_SUMMARY"] = _folder.File("summary.md") },
            "shuffle-fails", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path, "--shuffle-seed", "20261020");

        exit.Should().Be(1, "the shuffled run failed a test");
        File.ReadAllLines(_folder.File("digest.md"))[0].Should().Contain("80 passed, 0 failed", "the run in the order systems were added passed");
        var page = File.ReadAllLines(Path.Combine(_folder.Path, "shuffled", "digest.md"));
        page[0].Should().StartWith("## Tests on").And.Contain("shuffled by the seed 20261020").And.Contain("79 passed, 1 failed");
        page.Should().Contain("Each stage's systems were shuffled by the seed 20261020, and `build/test.py --shuffle-seed 20261020` runs the suite in the same order again.");
        Lines(log).Should().Contain(line => line.StartsWith("::error title=Shuffled by the seed 20261020::", StringComparison.Ordinal)
            && line.Contains("build/test.py --shuffle-seed 20261020"), "the annotation names the seed to run again");
    }

    [NeedsPythonFact]
    public void The_Shuffled_Run_Alone_Runs_No_Suite_In_Order_And_Needs_Its_Seed()
    {
        // As the Linux job shuffled by the day's seed runs it, beside the job in order.
        var (exit, _) = Script(new Dictionary<string, string>(),
            "shuffle-fails", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path, "--shuffle-seed", "20261020", "--shuffled-only");
        exit.Should().Be(1, "the shuffled run failed a test");
        File.Exists(_folder.File("digest.md")).Should().BeFalse("no suite ran in the order systems were added");
        File.ReadAllLines(Path.Combine(_folder.Path, "shuffled", "digest.md"))[0].Should().Contain("shuffled by the seed 20261020").And.Contain("79 passed, 1 failed");

        var (refused, log) = Script(new Dictionary<string, string>(),
            "shuffle-fails", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path, "--shuffled-only");
        refused.Should().Be(2, "the shuffled run alone needs a seed");
        log.Should().Contain("--shuffled-only runs the suite shuffled by --shuffle-seed");
    }

    [NeedsPythonFact]
    public void A_Seed_From_Outside_Leaves_The_Plain_Run_Plain_And_The_Flag_s_Seed_Shuffles_The_Second()
    {
        // As the shuffled run of the suite runs this test, under a seed of its own in the environment,
        // which reached the plain run of the script the test ran and failed it there.
        var (exit, log) = Script(new Dictionary<string, string> { ["E3D_SCHEDULE_SHUFFLE_SEED"] = "99" },
            "shuffle-fails", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path, "--shuffle-seed", "7");

        exit.Should().Be(1, "the shuffled run failed a test");
        File.ReadAllLines(_folder.File("digest.md"))[0].Should().Contain("80 passed, 0 failed", "the plain run ran without the seed from outside");
        File.ReadAllLines(Path.Combine(_folder.Path, "shuffled", "digest.md"))[0].Should().Contain("shuffled by the seed 7").And.Contain("79 passed, 1 failed");
        Lines(log).Should().Contain(line => line.Contains("seed 7 broke it", StringComparison.Ordinal) || line.Contains("--shuffle-seed 7", StringComparison.Ordinal));
    }

    /// <summary>
    /// A run that passes keeps each process's slowest tests in its digest, read from its results
    /// file, so a test's time on a system is read from a run that went green.
    /// </summary>
    [NeedsPythonFact]
    public void A_Run_That_Passes_Keeps_Each_Process_s_Slowest_Tests_In_Its_Digest()
    {
        var (exit, _) = Script("pass", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path);

        exit.Should().Be(0, "every test passed");
        var process = JsonDocument.Parse(File.ReadAllText(_folder.File("digest.json"))).RootElement.GetProperty("processes").EnumerateArray().Single();
        process.GetProperty("slowest").EnumerateArray().Select(test => test.GetString()).Should().Equal(
            ["`Engine.Tests.NormTests.N_1_4` 9 m 13 s", "`Engine.Tests.NormTests.N_1_3` 9 m 6 s", "`Engine.Tests.NormTests.N_1_2` 8 m 59 s",
             "`Engine.Tests.NormTests.N_1_1` 8 m 52 s", "`Engine.Tests.NormTests.N_1_0` 8 m 45 s"],
            "the stand-in gives each test seven seconds for each place it stands at in its list");
    }

    [NeedsPythonFact]
    public void A_Run_Names_The_Test_It_Was_In_When_It_Held_The_Most_Memory()
    {
        var (exit, _) = Script("large", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py", "--results", _folder.Path);

        exit.Should().Be(0, "every test passed");
        var process = JsonDocument.Parse(File.ReadAllText(_folder.File("digest.json"))).RootElement.GetProperty("processes").EnumerateArray().Single();
        process.GetProperty("summary").GetString().Should().Contain(" MB at most in `Engine.Tests.NormTests.N_1_2`",
            "the stand-in holds a hundred megabytes while that test runs");
    }

    /// <summary>
    /// The page and the page of every system name each test that took more than half the time a
    /// test is given before it is called hung, the slowest first, so a test that has grown toward
    /// the bound is named in a run that passes, before a run is lost to it.
    /// </summary>
    [NeedsPythonFact]
    public void The_Tests_Past_Half_The_Bound_A_Test_Is_Given_Are_Named_The_Slowest_First()
    {
        File.WriteAllText(_folder.File("results.trx"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>"
            + "<UnitTestResult testName=\"Engine.Tests.Area.Class.Slow\" outcome=\"Passed\" duration=\"00:04:00.0000000\" />"
            + "<UnitTestResult testName=\"Engine.Tests.Area.Class.Slower\" outcome=\"Passed\" duration=\"00:05:30.2000000\" />"
            + "<UnitTestResult testName=\"Engine.Tests.Area.Class.Slowest\" outcome=\"Passed\" duration=\"00:09:00.0000000\" />"
            + "</Results></TestRun>");

        var (exit, _) = Script("--read", _folder.Path, "--hang-minutes", "10");

        exit.Should().Be(0, "every test passed");
        var page = File.ReadAllLines(_folder.File("digest.md"));
        page.Should().ContainInConsecutiveOrder(
            "### 2 tests past half the bound of 10 m 0 s a test is given",
            "- `Engine.Tests.Area.Class.Slowest` 9 m 0 s",
            "- `Engine.Tests.Area.Class.Slower` 5 m 30 s");
        page.Should().NotContain(line => line.Contains("Class.Slow`"), "four minutes is less than half of ten");

        var (_, log) = Script("--digest", _folder.Path);
        Lines(log).Should().Contain(line => line.StartsWith("- Past half the bound of 10 m 0 s on ", StringComparison.Ordinal)
            && line.EndsWith(": `Engine.Tests.Area.Class.Slowest` 9 m 0 s, `Engine.Tests.Area.Class.Slower` 5 m 30 s", StringComparison.Ordinal));
    }

    [NeedsPythonFact]
    public void A_Suite_That_Failed_In_The_Order_Added_Is_Not_Run_Again_Shuffled()
    {
        var (exit, log) = Script("most", "--dotnet", $"{Probes.Python.Value} 3DEngine.Tests/Scripts/dotnet_standin.py",
            "--results", _folder.Path, "--timeout-minutes", "0.1", "--shuffle-seed", "7");

        exit.Should().Be(1);
        Lines(log).Should().Contain("The suite failed in the order its systems were added, so it is not run again shuffled by the seed 7.");
        Directory.Exists(Path.Combine(_folder.Path, "shuffled")).Should().BeFalse();
    }

    // Runs build/test.py with the arguments given, the first being E3D_STANDIN's value where it
    // is not an option, and returns its exit code and what it printed.
    private static (int Exit, string Log) Script(params string[] arguments) => Script(new Dictionary<string, string>(), arguments);

    private static (int Exit, string Log) Script(Dictionary<string, string> environment, params string[] arguments)
    {
        var start = Utf8(new ProcessStartInfo(Probes.Python.Value!) { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true });
        start.ArgumentList.Add(Path.Combine("build", "test.py"));
        var rest = arguments.AsSpan();
        if (!arguments[0].StartsWith("--", StringComparison.Ordinal))
        {
            start.Environment["E3D_STANDIN"] = arguments[0];
            rest = rest[1..];
        }
        foreach (var argument in rest) start.ArgumentList.Add(argument);
        start.Environment.Remove("GITHUB_ACTIONS");
        start.Environment.Remove("GITHUB_STEP_SUMMARY");
        // A shuffled run of the suite runs this test under its seed, which a case means only where
        // it sets it, so the script is run without it otherwise.
        start.Environment.Remove("E3D_SCHEDULE_SHUFFLE_SEED");
        foreach (var (name, value) in environment) start.Environment[name] = value;

        using var script = Process.Start(start)!;
        var log = script.StandardOutput.ReadToEndAsync();
        var errors = script.StandardError.ReadToEndAsync();
        script.WaitForExit(120_000).Should().BeTrue("the script ends its processes at their limits");
        return (script.ExitCode, log.Result + errors.Result);
    }

    /// <summary>
    /// A Python script's output read as the UTF-8 the scripts write, where a Windows console's own
    /// code page would read the page's "×" as other characters.
    /// </summary>
    internal static ProcessStartInfo Utf8(ProcessStartInfo start)
    {
        start.StandardOutputEncoding = start.StandardErrorEncoding = new UTF8Encoding(false);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        return start;
    }

    /// <summary>A script's output as lines, each without the carriage return Windows ends it with.</summary>
    internal static string[] Lines(string output) => output.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
}

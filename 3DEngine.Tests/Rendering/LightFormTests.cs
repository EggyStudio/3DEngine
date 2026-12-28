using System.Text;
using FluentAssertions;

namespace Engine.Tests.Rendering;

/// <summary>
/// The lines of a list <c>gi.forms</c> reads, with no GPU, and the saves that wait while one is
/// read.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Unit")]
public sealed class LightFormTests : IDisposable
{
    private const string Kernel = """
        // SplitFreshRays = 4u is told of here alone.
        public static const uint SplitFreshRays = 4u;
        static const uint Twice = 1u;
        static const uint Twice = 2u;
        """;

    private readonly TestFolder _folder = new("engine-light-form-test-");

    public LightFormTests()
    {
        Directory.CreateDirectory(_folder.File("shaders"));
        File.WriteAllText(_folder.File("shaders/rays.slang"), Kernel);
    }

    public void Dispose() => _folder.Dispose();

    private LightForm? Read(string line, out string? refused) => LightForm.Read(line, _folder.Path, _folder.File("shaders"), out refused);

    [Fact]
    public void A_Line_Holds_Settings_A_Folders_Files_And_Constants_Laid_Over_Them()
    {
        Directory.CreateDirectory(_folder.File("tried"));
        File.WriteAllText(_folder.File("tried/rays.slang"), "static const float Reach = 1.0;\n");
        File.WriteAllText(_folder.File("tried/notes.txt"), "no kernel");

        var form = Read("gi.split_rest=on rays.slang:Reach=2.5 tried", out var refused)!;

        refused.Should().BeNull();
        form.Settings.Should().Equal(("gi.split_rest", "on"));
        form.Files.Keys.Should().Equal("rays.slang");
        Encoding.UTF8.GetString(form.Files["rays.slang"]).Should().Be("static const float Reach = 2.5;\n");
        LightForm.Lines("# the rays\n\n rays.slang:SplitFreshRays=8 \ngi.rays=off\n").Should().Equal("rays.slang:SplitFreshRays=8", "gi.rays=off");
    }

    [Fact]
    public void A_Constant_Is_Laid_Over_Where_Its_File_Declares_It_Once_And_Refused_Otherwise()
    {
        Encoding.UTF8.GetString(Read("rays.slang:SplitFreshRays=8", out _)!.Files["rays.slang"])
            .Should().Be(Kernel.Replace("SplitFreshRays = 4u;", "SplitFreshRays = 8;"), "what a comment says of it stays");

        Read("rays.slang:SplitFreshRay=8", out var refused).Should().BeNull();
        refused.Should().Be("The constant SplitFreshRay is not declared in rays.slang.");
        Read("rays.slang:Twice=3", out refused).Should().BeNull();
        refused.Should().Be("The constant Twice is declared 2 times in rays.slang.");
        Read("ray.slang:SplitFreshRays=8", out refused).Should().BeNull();
        refused.Should().Be("There is no kernel's file ray.slang.");
        Read("nowhere", out refused).Should().BeNull();
        refused.Should().StartWith(_folder.File("nowhere"));
    }

    [Fact]
    public async Task What_Is_Saved_While_A_List_Is_Read_Waits_And_Is_Laid_Over_After_It()
    {
        var laid = new List<string>();
        using var kernels = new LiveKernels(on: false, [_folder.Path], (files, saved) =>
        {
            laid.Add(Named(files, saved));
            return files.ContainsKey("refused.slang") ? "its bindings change" : null;
        });

        Save(kernels, "one.slang");
        // Built before the list is given, since a save whose build has not begun waits as well.
        kernels.Finish();
        (await kernels.Lay(new Dictionary<string, byte[]> { ["tried.slang"] = [] })).Should().BeNull();
        Save(kernels, "two.slang");
        (await kernels.Lay(new Dictionary<string, byte[]> { ["refused.slang"] = [] })).Should().Be("its bindings change");
        kernels.Finish();
        laid.Should().Equal("one.slang saved", "tried.slang of a list", "refused.slang of a list");

        kernels.Release();
        kernels.Finish();
        laid.Skip(3).Should().Equal("one.slang of a list", "one.slang, two.slang saved");
        kernels.Saves.Should().Be((2, null));
    }

    [Fact]
    public async Task What_Is_Saved_Before_A_List_And_Not_Yet_Built_Waits_And_Is_Laid_Over_After_It()
    {
        var laid = new List<string>();
        using var begun = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        using var kernels = new LiveKernels(on: false, [_folder.Path], (files, saved) =>
        {
            laid.Add(Named(files, saved));
            begun.Set();
            let.Wait(TimeSpan.FromSeconds(30));
            return null;
        });

        // The first save's build is held until the second save and the list are both given, so the
        // second save's build cannot begin before the list.
        Save(kernels, "one.slang");
        begun.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the first save is built on a worker");
        Save(kernels, "two.slang");
        var laying = kernels.Lay(new Dictionary<string, byte[]> { ["tried.slang"] = [] });
        let.Set();
        (await laying).Should().BeNull();
        kernels.Finish();
        laid.Should().Equal("one.slang saved", "tried.slang of a list");

        kernels.Release();
        kernels.Finish();
        laid.Skip(2).Should().Equal("one.slang of a list", "one.slang, two.slang saved");
        kernels.Saves.Should().Be((2, null));
    }

    private void Save(LiveKernels kernels, string name)
    {
        File.WriteAllText(_folder.File(name), "saved");
        kernels.Save([_folder.File(name)]);
    }

    private static string Named(IReadOnlyDictionary<string, byte[]> files, long? saved) =>
        $"{string.Join(", ", files.Keys.Order(StringComparer.Ordinal))} {(saved is null ? "of a list" : "saved")}";
}

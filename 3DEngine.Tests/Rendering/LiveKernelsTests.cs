using FluentAssertions;

namespace Engine.Tests.Rendering;

/// <summary>
/// The folders global illumination's kernels are written in, watched where the program is live,
/// with no GPU, each save handed on to what builds it.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Unit")]
public sealed class LiveKernelsTests : IDisposable
{
    private readonly TestFolder _folder = new("engine-live-kernels-test-");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_Program_That_Is_Not_Live_Watches_No_Kernels_Until_It_Is_Turned_On()
    {
        using var told = new ManualResetEventSlim();
        IReadOnlyList<string> laid = [];
        using var kernels = new LiveKernels(on: false, [_folder.Path], (files, _) =>
        {
            laid = [.. files.Keys];
            told.Set();
            return null;
        });
        kernels.Watched.Should().BeEmpty();
        File.WriteAllText(_folder.File("one.slang"), "saved");

        // The first file was saved while nothing watched, so the second is the one told.
        kernels.Turn(true);
        kernels.Watched.Should().Equal(_folder.Path);
        File.WriteAllText(_folder.File("two.slang"), "saved");
        told.Wait(TimeSpan.FromSeconds(60)).Should().BeTrue("the system tells of a save in a folder watched");
        laid.Should().Equal("two.slang");

        kernels.Turn(false);
        kernels.Watched.Should().BeEmpty();
    }

    [Fact]
    public void Each_Save_Is_Laid_Over_With_Those_Before_It_And_One_Refused_Is_Kept_With_Its_Reason()
    {
        var laid = new List<string>();
        using var kernels = new LiveKernels(on: false, [_folder.Path], (files, _) =>
        {
            laid.Add(string.Join(", ", files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key} {System.Text.Encoding.UTF8.GetString(file.Value)}")));
            return files.Values.Any(bytes => bytes.AsSpan().SequenceEqual("broken"u8)) ? "it does not compile" : null;
        });
        void Save(string name, string text)
        {
            File.WriteAllText(_folder.File(name), text);
            kernels.Save([_folder.File(name)]);
            kernels.Finish();
        }

        Save("one.slang", "first");
        kernels.Saves.Should().Be((1, null));
        Save("two.slang", "broken");
        kernels.Saves.Should().Be((1, "it does not compile"));
        Save("two.slang", "mended");
        kernels.Saves.Should().Be((2, null), "the save after the mend took");
        laid.Should().Equal("one.slang first", "one.slang first, two.slang broken", "one.slang first, two.slang mended");
    }

    [Fact]
    public void The_Folders_Are_The_One_The_Start_Names_Or_The_Two_Of_The_Checkout_The_Program_Runs_In()
    {
        var program = _folder.File("Game/bin/Debug");
        var shaders = new[] { _folder.File("3DEngine/Shaders"), _folder.File("modules/RadianceCascades/RadianceCascades/Shaders") };
        foreach (var made in (string[])[program, .. shaders]) Directory.CreateDirectory(made);
        LiveKernels.Folders(null, program).Should().BeEmpty("no folder above the program is a checkout of the engine");

        File.WriteAllText(_folder.File("3DEngine.slnx"), "<Solution />");
        LiveKernels.Folders(null, program).Select(Path.GetFullPath).Should().Equal(shaders.Select(Path.GetFullPath));
        LiveKernels.Folders(program, program).Should().Equal(Path.GetFullPath(program));
        LiveKernels.Folders(_folder.File("none"), program).Should().BeEmpty("a folder that is not there is not taken for the checkout's");
    }

    [Fact]
    public void The_Command_Line_And_The_Environment_Name_The_Folder()
    {
        var (arguments, variable) = (RunMode.Arguments, RunMode.Variable);
        try
        {
            (RunMode.Arguments, RunMode.Variable) = (() => ["game"], _ => null);
            RunMode.Kernels().Should().BeNull();
            RunMode.Variable = name => name == "E3D_KERNELS" ? "of the environment" : null;
            RunMode.Kernels().Should().Be("of the environment");
            RunMode.Arguments = () => ["game", "--kernels", "of the line"];
            RunMode.Kernels().Should().Be("of the line", "the command line says it over the environment");
        }
        finally
        {
            (RunMode.Arguments, RunMode.Variable) = (arguments, variable);
        }
    }
}

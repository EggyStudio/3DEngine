using System.Numerics;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// A list of forms of the light read by <c>gi.forms</c> in a running program, into one table with
/// a picture of each, and the light as it was after it.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class LightFormsDrawTests(ITestOutputHelper output) : IDisposable
{
    private readonly TestFolder _folder = new("engine-light-forms-draw-test-");

    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
        _folder.Dispose();
    }

    [NeedsSplitTraceFact]
    public void A_List_Is_Read_Into_One_Table_With_A_Picture_Of_Each_Form_And_The_Light_Is_Put_Back()
    {
        const string file = "gi_split.slang", taken = "float4(taken / Pi,";
        var staged = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "source", "shaders", file));
        staged.Should().Contain(taken, "the kernel writes each surface's light there");
        // The light that reaches every surface by a bounce written with one added to it, two forms
        // that are refused, and a setting.
        string[] forms = ["bright", $"{file}:MostSplitChanges=8u", $"{file}:NotThere=1u", "gi.split_rest=on"];
        Directory.CreateDirectory(_folder.File("bright"));
        File.WriteAllText(_folder.File($"bright/{file}"), staged.Replace(taken, "float4(taken / Pi + 1.0,", StringComparison.Ordinal));
        File.WriteAllLines(_folder.File("forms.txt"), forms);

        // A program that is not live reads a list too, since it watches no file for it.
        var app = new App(Config.Default.WithWindow("light forms", 96, 64) with { Headless = true, Offscreen = true, Samples = 1, Live = false });
        app.AddPlugins(new DefaultPlugins());
        UseApp(app);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        var light = CreatePointLight(new Vector3(0, 3, 2), Color.White, 2);
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        // The first read of the screen starts the keeping of the frames after it.
        UnloadImage(LoadImageFromScreen());
        Draw(block, SceneFieldPlan.SettleFrames + 24);
        var started = Light(LoadImageFromScreen());

        var lit = app.World.Resource<Engine.Renderer>().RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
        var store = lit.Split;
        store.Should().NotBeNull();

        var said = Read(app, block, $"gi.forms {_folder.File("forms.txt")} 8 {_folder.File("read")}");
        output.WriteLine(said);
        said.Should().Contain("01 bright, ").And.Contain($"02 {forms[1]}, refused.").And.Contain("the light's passes at 96 by 64");

        var table = File.ReadAllLines(_folder.File("read/forms.tsv")).Select(line => line.Split('\t')).ToArray();
        table.Select(line => line[0]).Should().Equal(["form", "as started", .. forms]);
        table[0][1..3].Should().Equal("the light's passes at 96 by 64 ms", "all the GPU's passes ms");
        table.Skip(1).Select(line => line[^1]).Should().SatisfyRespectively(
            first => first.Should().BeEmpty(), second => second.Should().BeEmpty(),
            third => third.Should().StartWith($"MostSplitChanges in {file} changes"),
            fourth => fourth.Should().Be($"The constant NotThere is not declared in {file}."),
            fifth => fifth.Should().BeEmpty());

        double Pictured(int form) => Light(LoadImage(_folder.File($"read/{form:00}.png")));
        output.WriteLine($"started {started:0.000}, pictures {Pictured(0):0.000}, {Pictured(1):0.000}, {Pictured(4):0.000}");
        Pictured(1).Should().BeGreaterThan(Pictured(0) * 1.2, "the form's frames hold the light it adds");
        Pictured(4).Should().BeApproximately(Pictured(0), Pictured(0) * 0.02, "the setting's line draws with the kernels as started");
        File.Exists(_folder.File("read/02.png")).Should().BeFalse("a form that is refused draws nothing");

        var settings = app.World.Resource<GlobalIlluminationSettings>();
        (settings.PassesTimed, settings.SplitRest).Should().Be((false, false), "the settings are as they were");
        Draw(block, 48);
        Light(LoadImageFromScreen()).Should().BeApproximately(started, started * 0.01, "the light fills anew by the kernels as started");
        lit.Split.Should().BeSameAs(store, "each form fills the store that stood, emptied, and none stands beside it");
        UnloadLight(light);
        UnloadModel(block);
    }

    // Runs a command that answers frames later, a frame drawn before each time it is asked and the
    // kernels it has built since waited for, and gives its answer.
    private static string Read(App app, Model block, string line)
    {
        Func<string?> later;
        using (ConsoleHost.Lend(app.World, app))
        {
            ConsoleHost.Run(line).Text.Should().StartWith("reading 5 forms into ");
            later = ConsoleHost.Pending!;
        }
        for (int frame = 0; frame < 400; frame++)
        {
            Draw(block, 1);
            using (ConsoleHost.Lend(app.World, app))
                if (later() is { } said) return said;
            app.World.Resource<LiveKernels>().Finish();
        }
        return "nothing within its frames";
    }

    // Draws a lit block on a floor for some frames.
    private static void Draw(Model block, int frames)
    {
        var camera = new Camera3D(new Vector3(0, 2, 5), Vector3.Zero, Vector3.UnitY, 50);
        for (int frame = 0; frame < frames; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawModel(block, Vector3.Zero, 1, new Color(200, 80, 60));
            DrawModelEx(block, new Vector3(0, -0.6f, 0), Vector3.UnitY, 0, new Vector3(6, 0.2f, 6), Color.Gray);
            EndMode3D();
            EndDrawing();
        }
    }

    // The mean of a picture's colors, which it lets go.
    private static double Light(Image picture)
    {
        var sum = Enumerable.Range(0, 96 * 64).Select(i => GetImageColor(picture, i % 96, i / 96)).Average(color => color.R + color.G + color.B);
        UnloadImage(picture);
        return sum;
    }
}

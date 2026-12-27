using System.Numerics;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// A kernel of the light saved while the program runs, drawn with from a frame on with no restart,
/// and a save that is refused, which leaves the picture as it is.
/// </summary>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed class LiveKernelsDrawTests(ITestOutputHelper output) : IDisposable
{
    private readonly TestFolder _folder = new("engine-live-kernels-draw-test-");
    private readonly (Func<string[]> Arguments, Func<string, string?> Variable) _run = (RunMode.Arguments, RunMode.Variable);

    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
        (RunMode.Arguments, RunMode.Variable) = _run;
        _folder.Dispose();
    }

    [NeedsSplitTraceFact]
    public void A_Kernel_Saved_Shows_With_No_Restart_And_One_That_Is_Refused_Keeps_The_Picture()
    {
        const string file = "gi_split.slang", taken = "float4(taken / Pi,";
        var staged = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "source", "shaders", file));
        staged.Should().Contain(taken, "the kernel writes each surface's light there");
        RunMode.Arguments = () => ["game", "--kernels", _folder.Path];

        var app = new App(Config.Default.WithWindow("live kernels", 96, 64) with { Headless = true, Offscreen = true, Samples = 1, Live = true });
        app.AddPlugins(new DefaultPlugins());
        UseApp(app);
        SetGlobalIllumination(GlobalIllumination.High);
        SetAmbientLight(Color.Black, 0);
        var light = CreatePointLight(new Vector3(0, 3, 2), Color.White, 2);
        var block = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        // The first read of the screen starts the keeping of the frames after it.
        UnloadImage(LoadImageFromScreen());
        var started = Light(block, SceneFieldPlan.SettleFrames + 24);
        var kernels = app.World.Resource<LiveKernels>();
        kernels.Watched.Should().Equal(Path.GetFullPath(_folder.Path));

        output.WriteLine($"as started, light {started:0.000}");

        // The light that reaches every surface by a bounce written with one added to it.
        var bright = Saved(kernels, block, file, staged.Replace(taken, "float4(taken / Pi + 1.0,", StringComparison.Ordinal));
        kernels.Saves.Should().Be((1, null));
        bright.Should().BeGreaterThan(started * 1.2, "the frames after the save hold the light added");

        Saved(kernels, block, file, staged.Replace(taken, "float4(nothing of this name,", StringComparison.Ordinal)).Should().BeApproximately(bright, bright * 0.001);
        kernels.Saves.Refused.Should().Contain("does not compile").And.Contain($" {file}:", "slangc's reason names the line of the file, with no folder that is gone");
        Saved(kernels, block, file, staged.Replace("MostSplitChanges = 16u", "MostSplitChanges = 8u", StringComparison.Ordinal)).Should().BeApproximately(bright, bright * 0.001);
        kernels.Saves.Refused.Should().StartWith("MostSplitChanges in gi_split.slang changes");

        Saved(kernels, block, file, staged).Should().BeApproximately(started, started * 0.005, "the file as it was brings the light back");
        kernels.Saves.Should().Be((2, null));
        UnloadLight(light);
        UnloadModel(block);
    }

    // The frames' mean light once a save was built or refused, a frame drawn meanwhile and a few
    // since.
    private double Saved(LiveKernels kernels, Model block, string file, string text)
    {
        // Saved beside the folder watched and told by hand, so the count of saves is the row's own.
        var saved = Path.Combine(Directory.CreateDirectory(_folder.File("saved")).FullName, file);
        File.WriteAllText(saved, text);
        kernels.Save([saved]);
        Light(block, 1);
        kernels.Finish();
        var light = Light(block, 6);
        output.WriteLine($"light {light:0.000}, {kernels.Saves}");
        return light;
    }

    // Draws a lit block on a floor for some frames and gives the mean of the last one's colors.
    private static double Light(Model block, int frames)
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
        if (frames == 1) return 0;
        var shot = LoadImageFromScreen();
        var sum = Enumerable.Range(0, 96 * 64).Select(i => GetImageColor(shot, i % 96, i / 96)).Average(color => color.R + color.G + color.B);
        UnloadImage(shot);
        return sum;
    }
}

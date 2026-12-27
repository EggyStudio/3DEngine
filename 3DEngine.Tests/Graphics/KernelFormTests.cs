using System.Text.RegularExpressions;
using FluentAssertions;

namespace Engine.Tests.Graphics;

/// <summary>
/// The engine's kernels with some files laid over those the program was started with, which
/// kernels a file belongs to and which changes C# could not fill, with no GPU.
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelFormTests : IDisposable
{
    private readonly TestFolder _folder = new("engine-kernel-form-test-");

    public void Dispose() => _folder.Dispose();

    private static string Staged => Path.Combine(AppContext.BaseDirectory, "source", "shaders");

    private static HashSet<string> Files(params string[] names) => new(names, StringComparer.Ordinal);

    [Fact]
    public void A_File_Belongs_To_The_Kernels_That_Import_It_By_Themselves_Or_Through_Another()
    {
        const string stage = "[shader(\"compute\")]\n[numthreads(1, 1, 1)]\nvoid computeMain() { }\n";
        File.WriteAllText(_folder.File("far.slang"), "module far;\n");
        File.WriteAllText(_folder.File("near.slang"), "module near;\nimport far;\n");
        File.WriteAllText(_folder.File("one.slang"), "import near;\n" + stage);
        File.WriteAllText(_folder.File("two.slang"), "import far;\n" + stage);
        File.WriteAllText(_folder.File("three.slang"), stage);

        KernelForm.Holding(_folder.Path, Files("far.slang")).Should().Equal(["one.slang", "two.slang"], "one reaches it through the file between");
        KernelForm.Holding(_folder.Path, Files("near.slang")).Should().Equal("one.slang");
        KernelForm.Holding(_folder.Path, Files("three.slang")).Should().Equal(["three.slang"], "a kernel holds its own file");
        KernelForm.Holding(_folder.Path, Files("near.slang", "three.slang")).Should().Equal("one.slang", "three.slang");
    }

    [Fact]
    public void The_Splits_File_Belongs_To_The_Splits_Kernels_And_The_Glow_Faces_Belong_To_Neither()
    {
        KernelForm.Holds(Staged, "gi_split.slang", Files("rc_split.slang")).Should().BeTrue("the split's kernels run the module's cascades");
        KernelForm.Holds(Staged, "glow_faces.slang", Files("rc_split.slang")).Should().BeFalse("the faces are read from the field alone");
        KernelForm.Holds(Staged, "gi_split.slang", Files("glow_faces.slang")).Should().BeFalse();
    }

    [Fact]
    public void Files_Laid_Over_The_Shaders_Stand_In_For_Theirs_And_The_Rest_Stay()
    {
        Directory.CreateDirectory(_folder.File("under/deep"));
        foreach (var name in new[] { "one.slang", "two.slang", "deep/three.slang" }) File.WriteAllText(_folder.File("under/" + name), "started");

        KernelForm.Lay(_folder.File("under"), _folder.File("form"), new Dictionary<string, byte[]> { ["two.slang"] = "saved"u8.ToArray(), ["new.slang"] = "saved"u8.ToArray() });

        string Read(string name) => File.ReadAllText(_folder.File("form/" + name));
        new[] { Read("one.slang"), Read("two.slang"), Read("deep/three.slang"), Read("new.slang") }.Should().Equal("started", "saved", "started", "saved");
        File.ReadAllText(_folder.File("under/two.slang")).Should().Be("started", "the program's own shaders are not written");
    }

    [Fact]
    public void A_Changed_Constant_That_CSharp_Holds_Too_Is_Named_And_One_The_Shader_Alone_Holds_Is_Not()
    {
        var split = File.ReadAllText(Path.Combine(Staged, "rc_split.slang"));
        string With(string name) => Regex.Replace(split, $@"(static const uint {name} = )[^;]+;", "${1}7u;");

        With("SplitEntryUints").Should().NotBe(split);
        KernelForm.SharedChanged(split, With("SplitEntryUints"), GlobalIlluminationStages.SharedNames).Should().Be("SplitEntryUints", "the store is made as large as C# says");
        With("SplitLetGoFrames").Should().NotBe(split);
        KernelForm.SharedChanged(split, With("SplitLetGoFrames"), GlobalIlluminationStages.SharedNames).Should().BeNull("the shader alone counts the frames");
        KernelForm.SharedChanged(split, Regex.Replace(split, @"(?m)^.*SplitBaseWays = .*\n", ""), GlobalIlluminationStages.SharedNames)
            .Should().Be("SplitBaseWays", "a constant taken out is changed too");
    }

    [NeedsSlangFact]
    public void A_Kernel_Whose_Bindings_Or_Push_Constants_Change_Is_Refused_And_One_Whose_Work_Changes_Is_Not()
    {
        ShaderProgram Built(string bindings, string push, string work) => new SlangLoader(_folder.Path, _folder.Path).Compile(
            $"{bindings}\nstruct Push {{ {push} }};\n[[vk::push_constant]] ConstantBuffer<Push> push;\n"
            + $"[shader(\"compute\")]\n[numthreads(1, 1, 1)]\nvoid computeMain(uint3 id : SV_DispatchThreadID) {{ {work} }}\n", "form.slang", []);
        const string sums = "RWStructuredBuffer<uint> sums;", at = "uint4 at; float share;", work = "sums[id.x] = push.at.x + uint(push.share);";
        var started = Built(sums, at, work);

        KernelForm.PushOf(started.Compute).Should().NotBeEmpty("the kernel has push constants");
        KernelForm.Refusal(started, Built(sums, at, "sums[id.x] = push.at.y * 2u + uint(push.share);")).Should().BeNull("C# fills it as before");
        KernelForm.Refusal(started, Built(sums + " Texture2D<float4> more;", at, work + " sums[1] = uint(more[id.xy].x);"))
            .Should().StartWith("its bindings change").And.Contain("SampledImage at 1 of set 0");
        KernelForm.Refusal(started, Built(sums, "uint4 at; float between; float share;", work)).Should().StartWith("its push constants change");
        KernelForm.Refusal(started, Built(sums, "uint4 at; uint share;", work)).Should().StartWith("its push constants change", "a field of another type reads other bits");
    }
}

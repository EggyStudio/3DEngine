using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Engine;

/// <summary>
/// A form of the engine's kernels, some files laid over those the program was started with, so a
/// kernel that holds one of them is compiled again from the folder both lie in.
/// </summary>
/// <remarks>
/// What C# holds of a kernel stays as it was built, so a form that moves one of the kernel's
/// bindings, what its push constants hold or a constant C# has too is refused with that reason
/// (<see cref="Refusal"/>, <see cref="SharedChanged"/>). What a buffer holds is not read, so a
/// form that lays a buffer's fields out anew is taken and reads them wrong.
/// </remarks>
internal static partial class KernelForm
{
    /// <summary>
    /// Copies every shader under <paramref name="under"/> into <paramref name="folder"/>, those of
    /// <paramref name="files"/> as given there, by their paths from the folder.
    /// </summary>
    internal static void Lay(string under, string folder, IReadOnlyDictionary<string, byte[]> files)
    {
        foreach (var shader in Directory.EnumerateFiles(under, "*.slang", SearchOption.AllDirectories))
        {
            var to = Path.Combine(folder, Path.GetRelativePath(under, shader));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(shader, to, overwrite: true);
        }
        foreach (var (name, bytes) in files) File.WriteAllBytes(Path.Combine(folder, name), bytes);
    }

    /// <summary>
    /// Whether <paramref name="kernel"/> in <paramref name="folder"/> is one of
    /// <paramref name="files"/> or imports one, by itself or through another, as the key of its
    /// entry in the shader cache follows them.
    /// </summary>
    internal static bool Holds(string folder, string kernel, IReadOnlySet<string> files)
    {
        var path = Path.Combine(folder, kernel);
        return files.Contains(kernel)
            || File.Exists(path) && SlangCompiler.ImportedFiles(File.ReadAllText(path), folder).Any(file => files.Contains(file.Path));
    }

    /// <summary>
    /// The shaders of <paramref name="folder"/> with a stage of their own that hold one of
    /// <paramref name="files"/>, by name.
    /// </summary>
    internal static IReadOnlyList<string> Holding(string folder, IReadOnlySet<string> files) =>
        [.. Directory.EnumerateFiles(folder, "*.slang").Where(path => SlangLoader.EntryPoints(File.ReadAllText(path)).Any())
            .Select(path => Path.GetFileName(path)).Where(name => Holds(folder, name, files)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Why a kernel built as <paramref name="after"/> cannot stand in for the one built as
    /// <paramref name="before"/>, whose bindings and push constants C# fills, or null where it can.
    /// </summary>
    internal static string? Refusal(ShaderProgram before, ShaderProgram after)
    {
        static string[] Bound(ShaderProgram program) =>
            [.. program.Bindings.Select(at => $"{at.Binding.Type} at {at.Binding.Binding} of set {at.Binding.Set}").Order(StringComparer.Ordinal)];
        var (was, bound) = (Bound(before), Bound(after));
        if (!was.SequenceEqual(bound))
            return $"its bindings change, {string.Join(", ", bound.Except(was).Concat(was.Except(bound)))}, and C# binds those it was started with";
        return PushOf(before.Compute ?? []) == PushOf(after.Compute ?? []) ? null
            : "its push constants change, and C# pushes those it was started with";
    }

    /// <summary>
    /// The first of <paramref name="names"/> whose value in <paramref name="after"/> is not the one
    /// it has in <paramref name="before"/>, two texts of one shader, or null where each is the same
    /// or stands in neither.
    /// </summary>
    internal static string? SharedChanged(string before, string after, IEnumerable<string> names)
    {
        var (was, stands) = (Constants(before), Constants(after));
        return names.FirstOrDefault(name => was.GetValueOrDefault(name) != stands.GetValueOrDefault(name));
    }

    /// <summary>
    /// <paramref name="source"/> with the constant <paramref name="name"/> given
    /// <paramref name="value"/> in the place of its own, where it declares it exactly once.
    /// </summary>
    /// <param name="source">A shader's text.</param>
    /// <param name="name">The constant's name.</param>
    /// <param name="value">The value, as the shader would write it.</param>
    /// <param name="refused">How often it is declared where that is not once, or null.</param>
    /// <returns>The text, or null where the constant is not declared once.</returns>
    /// <remarks>A name mistyped would otherwise read as a value that changes nothing.</remarks>
    internal static string? WithConstant(string source, string name, string value, out string? refused)
    {
        var declared = ConstantPattern().Matches(source).Where(match => match.Groups["name"].Value == name).ToArray();
        refused = declared.Length switch
        {
            1 => null,
            0 => $"The constant {name} is not declared",
            var times => $"The constant {name} is declared {times} times",
        };
        if (refused is not null) return null;
        var held = declared[0].Groups["value"];
        return $"{source[..held.Index]} {value}{source[(held.Index + held.Length)..]}";
    }

    // Each constant a shader declares with the text of its value.
    private static Dictionary<string, string> Constants(string source)
    {
        var constants = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in ConstantPattern().Matches(source)) constants[match.Groups["name"].Value] = match.Groups["value"].Value.Trim();
        return constants;
    }

    [GeneratedRegex(@"^[ \t]*(?:public[ \t]+)?static[ \t]+const[ \t]+\w+[ \t]+(?<name>\w+)[ \t]*=(?<value>[^;]+);", RegexOptions.Multiline)]
    private static partial Regex ConstantPattern();

    /// <summary>
    /// What a kernel's push constants hold, each field's type and offset, read from its SPIR-V, or
    /// nothing where it has none, since slangc's reflection as it is kept names bindings alone.
    /// </summary>
    internal static string PushOf(ReadOnlySpan<byte> spirv)
    {
        const uint opTypeInt = 21, opTypeFloat = 22, opTypeVector = 23, opTypeMatrix = 24, opTypeArray = 28, opTypeStruct = 30, opTypePointer = 32,
            opConstant = 43, opVariable = 59, opMemberDecorate = 72, offset = 35, pushConstant = 9;
        const int header = 20;
        var known = new Dictionary<uint, uint[]>();
        var pointed = new Dictionary<uint, uint>();
        var offsets = new Dictionary<(uint Struct, uint Member), uint>();
        uint pushed = 0;
        for (int at = header; at + 4 <= spirv.Length;)
        {
            var first = BinaryPrimitives.ReadUInt32LittleEndian(spirv[at..]);
            var length = (int)(first >> 16);
            if (length == 0 || at + 4 * length > spirv.Length) break;
            var given = new uint[length - 1];
            for (int i = 0; i < given.Length; i++) given[i] = BinaryPrimitives.ReadUInt32LittleEndian(spirv[(at + 4 * (i + 1))..]);
            var op = first & 0xFFFF;
            if (op is opTypeInt or opTypeFloat or opTypeVector or opTypeMatrix or opTypeArray or opTypeStruct) known[given[0]] = [op, .. given[1..]];
            else if (op == opConstant) known[given[1]] = [op, .. given[2..]];
            else if (op == opTypePointer) pointed[given[0]] = given[2];
            // The one variable of the push constants, whose parts have pointers of their own.
            else if (op == opVariable && given[2] == pushConstant) pushed = pointed.GetValueOrDefault(given[0]);
            else if (op == opMemberDecorate && given.Length > 3 && given[2] == offset) offsets[(given[0], given[1])] = given[3];
            at += 4 * length;
        }

        var said = new StringBuilder();
        Say(pushed);
        return said.ToString();

        void Say(uint id)
        {
            if (!known.TryGetValue(id, out var type)) return;
            said.Append(CultureInfo.InvariantCulture, $"{type[0]}(");
            for (int i = 1; i < type.Length; i++)
            {
                if (type[0] == opTypeStruct) said.Append(CultureInfo.InvariantCulture, $"{offsets.GetValueOrDefault((id, (uint)(i - 1)))}:");
                // A struct's members, an array's element and length and a vector's or a matrix's
                // part are types and constants of their own, the rest numbers.
                if (type[0] is opTypeStruct or opTypeArray || i == 1 && type[0] is opTypeVector or opTypeMatrix) Say(type[i]);
                else said.Append(CultureInfo.InvariantCulture, $"{type[i]} ");
            }
            said.Append(')');
        }
    }
}

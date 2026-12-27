using System.Text;

namespace Engine;

/// <summary>
/// One line of a list <c>gi.forms</c> reads, the settings it gives and the files it lays over the
/// kernels the program was started with.
/// </summary>
/// <param name="Line">The line as the list writes it.</param>
/// <param name="Settings">Each setting by its name with the text it is given.</param>
/// <param name="Files">Each file by its name, whole.</param>
internal sealed record LightForm(string Line, IReadOnlyList<(string Name, string Value)> Settings, IReadOnlyDictionary<string, byte[]> Files)
{
    /// <summary>The light as the program was started, which every table reads first.</summary>
    internal static LightForm AsStarted { get; } = new("as started", [], new Dictionary<string, byte[]>());

    /// <summary>
    /// The lines of a list that hold a form, all but the empty and those begun with #.
    /// </summary>
    internal static IReadOnlyList<string> Lines(string list) =>
        [.. list.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#')];

    /// <summary>
    /// Reads a line, its words each a setting as <c>gi.split_rest=on</c>, a constant of a kernel as
    /// <c>rc_split.slang:SplitFreshRays=8</c> or a folder of files, the constants laid over the
    /// files whichever comes first.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="beside">The folder the line's folders are named from.</param>
    /// <param name="shaders">The shaders the program was started with.</param>
    /// <param name="refused">Why the line holds no form, or null.</param>
    /// <returns>The form, or null where a word of the line cannot be read.</returns>
    internal static LightForm? Read(string line, string beside, string shaders, out string? refused)
    {
        var settings = new List<(string, string)>();
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var constants = new List<(string File, string Name, string Value)>();
        foreach (var word in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = word.IndexOf('=');
            var colon = equals < 0 ? -1 : word.LastIndexOf(':', equals);
            if (colon >= 0) constants.Add((word[..colon], word[(colon + 1)..equals], word[(equals + 1)..]));
            else if (equals >= 0) settings.Add((word[..equals], word[(equals + 1)..]));
            else
            {
                var folder = Path.GetFullPath(word, beside);
                var held = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.slang") : [];
                if (held.Length == 0)
                {
                    refused = $"{folder} holds no kernel's file.";
                    return null;
                }
                foreach (var file in held) files[Path.GetFileName(file)] = File.ReadAllBytes(file);
            }
        }
        foreach (var (file, name, value) in constants)
        {
            var started = Path.Combine(shaders, file);
            if (!files.TryGetValue(file, out var bytes) && !File.Exists(started))
            {
                refused = $"There is no kernel's file {file}.";
                return null;
            }
            if (KernelForm.WithConstant(Encoding.UTF8.GetString(bytes ?? File.ReadAllBytes(started)), name, value, out refused) is not { } laid)
            {
                refused = $"{refused} in {file}.";
                return null;
            }
            files[file] = Encoding.UTF8.GetBytes(laid);
        }
        refused = null;
        return new LightForm(line, settings, files);
    }
}

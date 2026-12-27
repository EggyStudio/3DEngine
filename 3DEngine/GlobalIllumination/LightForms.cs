using System.Globalization;
using System.Text;
using Diagnostics;

namespace Engine;

/// <summary>
/// Reads the forms of a list one after another in a running program, the light as it was started
/// first, each from an empty store after the same number of frames, into one table with a line a
/// form, a picture of each beside it.
/// </summary>
/// <remarks>
/// A line holds the time of the light's passes together, of all the GPU's passes and of each of the
/// light's over the last <see cref="Timed"/> frames, how far two frames after one another lie
/// apart, and how far the light lies from the reference by region where the folder holds one. A
/// line that is refused holds the reason alone, and the others are read. The settings and the
/// kernels are as they were once the list is read.
/// </remarks>
internal sealed class LightForms(World world, LiveKernels kernels, GlobalIlluminationSettings settings, FrameProfile profile,
    IReadOnlyList<(string Line, LightForm? Form, string? Refused)> forms, int frames, string folder)
{
    /// <summary>
    /// The frames at the end of each form's that its passes are timed over, at most.
    /// </summary>
    internal const int Timed = 120;

    /// <summary>
    /// The reference of <c>gi.reference</c> in the folder of the table that each form is read
    /// against, which is left out where there is none.
    /// </summary>
    internal const string Reference = "reference.png";

    /// <summary>The table, in the folder.</summary>
    internal const string Table = "forms.tsv";

    private readonly List<Row> _rows = [];

    // A form as it was read, the times in milliseconds, the frame's that of all the GPU's passes,
    // which holds nothing of how fast the CPU runs. The light's error is by region, in shares of
    // the reference.
    private sealed record Row(string Line, string? Refused, IReadOnlyDictionary<string, double> Times, double Frame, IReadOnlyDictionary<string, double> Regions, double? Apart);

    // The region that stands for the whole view.
    private const string Whole = "every region";

    // The window's size in pixels, which the times are of, once a form was read.
    private (int Width, int Height)? _size;

    /// <summary>
    /// Goes a frame further each time it is moved, holding null until the last form is read and
    /// then what the command answers. Disposing it puts the settings and the kernels back.
    /// </summary>
    internal IEnumerator<string?> Read()
    {
        var before = new Dictionary<Setting, string>();
        var timed = settings.PassesTimed;
        try
        {
            for (int i = 0; i < forms.Count; i++)
            {
                var (line, form, refused) = forms[i];
                PutBack(before);
                settings.PassesTimed = true;
                refused ??= Give(form!, before);
                if (refused is null)
                {
                    // Two frames with the settings first, so the kernels made are of the build
                    // they have the frames draw with.
                    yield return null;
                    yield return null;
                    var laying = kernels.Lay(form!.Files);
                    while (!laying.IsCompleted) yield return null;
                    refused = laying.Result;
                }
                if (refused is not null)
                {
                    Keep(new Row(line, refused, new Dictionary<string, double>(), 0, new Dictionary<string, double>(), null));
                    continue;
                }

                // The frame that takes the kernels empties the store too.
                settings.SplitEmptied = true;
                for (int frame = 0; frame < frames; frame++)
                {
                    if (frame == Math.Max(0, frames - Timed)) profile.Reset();
                    yield return null;
                }
                var (times, whole) = Times();
                var first = BounceReference.FrameLight(world);
                if (first is { } drawn) _size = (drawn.Width, drawn.Height);
                yield return null;
                var apart = Apart(first, BounceReference.FrameLight(world));
                var name = i.ToString("00", CultureInfo.InvariantCulture);
                var regions = BounceReference.Measure(world, Path.Combine(folder, Reference), out _, out _, Path.Combine(folder, name + "-difference.png"));
                var written = false;
                if (Screenshots.Request(world, Path.Combine(folder, name + ".png"), _ => written = true) is null)
                    while (!written) yield return null;
                Keep(new Row(line, null, times, whole, (regions ?? []).GroupBy(region => region.Name).ToDictionary(named => named.Key, named => (double)named.First().Share), apart));
            }
        }
        finally
        {
            PutBack(before);
            settings.PassesTimed = timed;
            settings.SplitEmptied = true;
            kernels.Release();
        }
        yield return Said();
    }

    // Gives a form's settings, what each held before kept, or says which cannot be given.
    private static string? Give(LightForm form, Dictionary<Setting, string> before)
    {
        foreach (var (name, value) in form.Settings)
        {
            if (ConsoleHost.Registry.FindSetting(name) is not { } setting) return $"There is no setting {name}.";
            var held = setting.Text;
            var answer = setting.TrySet(value);
            if (!answer.Done) return answer.Text;
            before.TryAdd(setting, held);
        }
        return null;
    }

    private static void PutBack(Dictionary<Setting, string> before)
    {
        foreach (var (setting, text) in before) setting.TrySet(text);
        before.Clear();
    }

    // The light's passes by their names and all of the GPU's together, in milliseconds.
    private (Dictionary<string, double> Light, double Frame) Times()
    {
        var passes = profile.Snapshot().Groups.Where(group => group.Group == "gpu").SelectMany(group => group.Averages).ToArray();
        return (passes.Where(pass => pass.Name.StartsWith("gpu.gi_", StringComparison.Ordinal) || pass.Name == "gpu.global_illumination")
            .ToDictionary(pass => pass.Name["gpu.".Length..], pass => pass.Milliseconds), passes.Sum(pass => pass.Milliseconds));
    }

    // The mean of the pixels' differences between two frames, as a share of the first's light.
    private static double? Apart((float[] Light, int Width, int Height)? first, (float[] Light, int Width, int Height)? second)
    {
        if (first is not { } a || second is not { } b || a.Light.Length != b.Light.Length) return null;
        double light = 0, apart = 0;
        for (int i = 0; i + 3 < a.Light.Length; i += 4)
            for (int part = 0; part < 3; part++)
            {
                if (!float.IsFinite(a.Light[i + part] + b.Light[i + part])) continue;
                light += a.Light[i + part];
                apart += Math.Abs(b.Light[i + part] - a.Light[i + part]);
            }
        return light > 0 ? apart / light : null;
    }

    // Writes the table anew with every form read so far, so a list stopped midway keeps its lines.
    private void Keep(Row row)
    {
        _rows.Add(row);
        var passes = _rows.SelectMany(r => r.Times.Keys).Distinct().Order(StringComparer.Ordinal).ToArray();
        var regions = _rows.SelectMany(r => r.Regions.Keys).Distinct().OrderBy(region => region != Whole).ToArray();
        var text = new StringBuilder();
        text.AppendJoin('\t', ["form", $"the light's passes{At} ms", "all the GPU's passes ms", .. passes.Select(pass => pass + " ms"), "two frames apart %", .. regions.Select(region => region + " %"), "refused"]).Append('\n');
        foreach (var r in _rows)
            text.AppendJoin('\t', [r.Line, r.Refused is null ? Ms(r.Times.Values.Sum()) : "", r.Refused is null ? Ms(r.Frame) : "", .. passes.Select(pass => r.Times.TryGetValue(pass, out var ms) ? Ms(ms) : ""),
                r.Apart is { } apart ? Share(apart, "0.000") : "", .. regions.Select(region => r.Regions.TryGetValue(region, out var off) ? Share(off, "+0.0;-0.0;0.0") : ""),
                r.Refused?.ReplaceLineEndings(" ").Replace('\t', ' ') ?? ""]).Append('\n');
        File.WriteAllText(Path.Combine(folder, Table), text.ToString());
    }

    private string At => _size is { } size ? string.Create(CultureInfo.InvariantCulture, $" at {size.Width} by {size.Height}") : "";

    private static string Ms(double ms) => ms.ToString("0.000", CultureInfo.InvariantCulture);

    private static string Share(double share, string format) => (100 * share).ToString(format, CultureInfo.InvariantCulture);

    // Each form in a line of the answer, the light's passes together and its light over the whole
    // view, and once what the times are of beside all the GPU's passes.
    private string Said()
    {
        var lines = _rows.Select((row, i) => row.Refused is { } refused ? $"{i:00} {row.Line}, refused. {refused}"
            : $"{i:00} {row.Line}, {Ms(row.Times.Values.Sum())} ms"
                + (row.Regions.TryGetValue(Whole, out var off) ? $", {Share(off, "+0.0;-0.0;0.0")}% from the reference" : "")
                + (row.Apart is { } apart ? $", two frames {Share(apart, "0.000")}% apart" : ""));
        var frame = _rows.FirstOrDefault(row => row.Refused is null) is { } read ? $", of {Ms(read.Frame)} ms in all the GPU's in the first line read" : "";
        return string.Join("\n", [.. lines, $"the times are of the light's passes{At}{frame}", $"the table in {Path.Combine(folder, Table)}, a picture of each beside it"]);
    }
}

using System.Globalization;
using Diagnostics;
using RadianceCascades;

namespace Engine;

/// <summary>
/// Commands that say what global illumination works out and holds, trace a path-traced reference
/// of the window to read it against and draw the window against such a reference,
/// so its light can be read while the program runs beside the <c>gi.</c> settings, which draw what
/// it holds over the window and leave its parts out.
/// </summary>
internal static class GlobalIlluminationCommands
{
    [Command("gi.state", "How much global illumination is worked out, with the quality, the split cascades and the GPU memory their store takes, the device's rays, and the small emitters carried as lights")]
    internal static string IlluminationState() => IlluminationState(ConsoleHost.World!);

    // What gi.state says, which the global illumination window and the overlay show too.
    internal static string IlluminationState(World from)
    {
        if (!from.TryGetResource<Renderer>(out var renderer)
            || renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>() is not { } gi
            || renderer.RenderWorld.TryGet<GlobalIlluminationSettings>() is not { Quality: not GlobalIllumination.Off } settings)
            return "global illumination is off";
        var quality = settings.Quality;
        var shape = GlobalIlluminationRenderer.SplitShape;
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture,
                $"{quality}: {shape.Cascades} split cascades from a spacing of {shape.Spacing} in {shape.Slots} slots, reaching {GpuSplitStore.Reach(shape)} from the eye"),
            gi.Split is not null ? $"split store {shape.Bytes / 1024.0 / 1024.0:0.00} MB"
                : renderer.Context.Graphics is GraphicsDevice device && !GlobalIlluminationStages.Of(device).SplitsCascades
                    ? "the split cascades are not made on this device, whose frames take the light from all around alone"
                    : "the split cascades take their store once the scene's field is whole",
        };
        if (!gi.GlowAtHits)
            lines.Add(settings.PointsOff
                ? "a split ray's hit takes every glow light by its own form"
                : "a split ray's hit takes a glow light giving it under a 32nd of the largest before it as one point");
        lines.Add("a glossy surface reflects the light from all around, and the light gathered at it where its mirror way meets the scene");
        if (gi.Rays is { } traced)
            lines.Add($"the split's rays meet the meshes' triangles through the device's rays, {traced.Count} copies of {traced.Meshes.Count} meshes in {traced.Bytes / 1024.0 / 1024.0:0.00} MB");
        else if (quality == GlobalIllumination.High)
            lines.Add(settings.RaysLeftOff is { } why ? $"the device's rays left off since its memory did not hold their structures, the field tracing what they would, {why}"
                : settings.RaysOff ? "the device's rays off by gi.rays, the field tracing what they would"
                : "the device traces no rays, the field tracing what they would");
        // The emitters carried as glow lights, of which those that send the most about the eye are
        // lit and marched to and the rest light nothing the split's rays meet. With gi.march off,
        // where the split's rays meet the window's meshes, they take every carried emitter's light
        // where they meet it.
        var (carried, lit) = gi.Glow;
        lines.Add(gi.GlowAtHits ? $"{carried} small emitters carried as lights, their light taken where the split's rays meet them"
            : $"{carried} small emitters carried as lights, the {lit} sending the most about the eye lit and marched to");
        return string.Join("\n", lines);
    }

    [Command("gi.reference", "Path traces the window's picture through the device's rays, which global illumination at High holds the meshes for, as the reference global illumination is measured by, into a PNG with its linear light, what each pixel shows and the names of those regions beside it, each path bouncing as many times as given or until it ends, -1 for that, with specular the first face reflecting the indirect light by its specular share too, and with gloss every face a path meets doing so: gi.reference <png> <samples> [bounces] [specular|gloss]")]
    internal static string Reference(string path, int samples, int bounces = -1, string ways = "") =>
        ways switch
        {
            "" => BounceReference.Trace(ConsoleHost.World!, path, samples, bounces),
            "specular" => BounceReference.Trace(ConsoleHost.World!, path, samples, bounces, ReferenceGloss.First),
            "gloss" => BounceReference.Trace(ConsoleHost.World!, path, samples, bounces, ReferenceGloss.Every),
            _ => "The last word is specular, gloss or nothing.",
        };

    [Command("gi.split_cause", "What the gather of each point of the window's depth, two pixels apart, from the split cascades is read by, its weights by the share its probes let through toward its point and by their trilinear weights alone with the share of the first lent from behind its plane into <path>-weights.pfm, and the frames since its youngest probe was taken into <path>-age.pfm, with how many of the points seen gather nothing, take their probes by their trilinear weights alone, hold a probe younger than 16 frames or are lent half or more from behind their plane: gi.split_cause <path>")]
    internal static string SplitCause(string path)
    {
        var world = ConsoleHost.World!;
        if (!world.TryGetResource<GlobalIlluminationSettings>(out var settings) || settings.Quality == GlobalIllumination.Off)
            return "global illumination is off, and SetGlobalIllumination turns it on";
        if (!world.TryGetResource<Renderer>(out var renderer) || renderer.Context.Graphics is not GraphicsDevice device)
            return "the window has no device";
        // The causes are read in the frames from the next on, once the gather is made again to hold
        // them, and read back once the frames in flight that might not have written them have
        // finished.
        settings.SplitCauseRead = true;
        var from = ConsoleHost.Time.FrameCount;
        ConsoleHost.Later(() =>
        {
            var surface = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()?.Surface;
            var waited = ConsoleHost.Time.FrameCount - from;
            if (waited < 4 || surface?.Causes is null && waited < 120) return null;
            settings.SplitCauseRead = false;
            if (surface?.Causes is null) return "the split cascades gathered no frame in 120, which they do once the scene's field is whole";
            return SplitCauses.Write(path, GlobalIlluminationStages.Of(device).ReadSplitCauses(surface), (int)surface.Width, (int)surface.Height);
        });
        return $"reading the split gather's causes into {path}";
    }

    [Command("gi.compare", "The window's linear light against a reference gi.reference wrote, the mean of each channel and its error over each region of the view, and a picture of the difference beside it: gi.compare <png>")]
    internal static string Compare(string path) => BounceReference.Compare(ConsoleHost.World!, path);

    [Command("gi.difference", "Draws the frame over the window against a reference gi.reference wrote, red where it is brighter and blue where it is darker, until gi.show draws another view: gi.difference <png>")]
    internal static string Difference(string path)
    {
        if (!ConsoleHost.World!.TryGetResource<GlobalIlluminationSettings>(out var settings) || settings.Quality == GlobalIllumination.Off)
            return "global illumination is off, and SetGlobalIllumination turns it on";
        if (GiveReference(settings, path) is { } why) return why;
        settings.Shown = BounceView.Difference;
        return Shown(settings);
    }

    [Command("gi.voxels", "Takes the window's bounced light from the still world kept as voxels in place of the split cascades, or gives it back to them, or with no word says which lights it: gi.voxels [on|off]")]
    internal static string Voxels(string on = "")
    {
        if (!ConsoleHost.World!.TryGetResource<GlobalIlluminationSettings>(out var settings) || settings.Quality == GlobalIllumination.Off)
            return "global illumination is off, and SetGlobalIllumination turns it on";
        if (on is not ("on" or "off" or "")) return "The word is on, off or nothing.";
        if (on.Length > 0) settings.VoxelLight = on == "on";
        return settings.VoxelLight ? "the window's bounced light is taken from the voxels" : "the window's bounced light is taken from the split cascades";
    }

    [Command("gi.split_empty", "Empties the split cascades' store, so its light fills anew from the next frame on, or with a word turns whether each save of a kernel does too: gi.split_empty [on|off]")]
    internal static string SplitEmpty(string saves = "")
    {
        if (!ConsoleHost.World!.TryGetResource<GlobalIlluminationSettings>(out var settings) || settings.Quality == GlobalIllumination.Off)
            return "global illumination is off, and SetGlobalIllumination turns it on";
        if (saves.Length == 0)
        {
            settings.SplitEmptied = true;
            return "the split cascades' store is let go and filled anew";
        }
        if (saves is not ("on" or "off")) return "The word is on, off or nothing.";
        settings.SplitEmptiesAtSaves = saves == "on";
        return settings.SplitEmptiesAtSaves ? "each kernel saved empties the split cascades' store" : "a kernel saved leaves the split cascades' store as it is";
    }

    [Command("gi.forms", "Reads forms of the light one after another into one table, the light as started first, a line of the list a form of settings, constants of a kernel and folders of files, each from an empty store after so many frames, with its passes' times, its error against reference.png in the folder and a picture: gi.forms <list> <frames> <folder>")]
    internal static string Forms(string list, int frames, string folder)
    {
        var world = ConsoleHost.World!;
        if (!world.TryGetResource<GlobalIlluminationSettings>(out var settings) || settings.Quality == GlobalIllumination.Off)
            return "global illumination is off, and SetGlobalIllumination turns it on";
        if (!world.TryGetResource<LiveKernels>(out var kernels) || !world.TryGetResource<FrameProfile>(out var profile)) return "the window has no device";
        if (!File.Exists(list)) return $"There is no list {Path.GetFullPath(list)}.";
        if (frames < 1) return "A form takes one frame or more.";
        var (beside, into) = (Path.GetDirectoryName(Path.GetFullPath(list))!, Directory.CreateDirectory(folder).FullName);
        var shaders = new SlangLoader().ImportDirectory;
        var forms = new List<(string, LightForm?, string?)> { (LightForm.AsStarted.Line, LightForm.AsStarted, null) };
        foreach (var line in LightForm.Lines(File.ReadAllText(list))) forms.Add((line, LightForm.Read(line, beside, shaders, out var refused), refused));
        kernels.Forms?.Dispose();
        var reading = kernels.Forms = new LightForms(world, kernels, settings, profile, forms, frames, into).Read();
        ConsoleHost.Later(() =>
        {
            if (!reading.MoveNext()) return "another list is read in the place of this one";
            if (reading.Current is not { } said) return null;
            reading.Dispose();
            return said;
        }, uint.MaxValue);
        return $"reading {forms.Count} forms into {into}";
    }

    // Reads the reference at path for the difference to be drawn against, or says why it cannot.
    internal static string? GiveReference(GlobalIlluminationSettings settings, string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full + ".pfm")) return $"no reference at {full}, which gi.reference writes";
        var (width, height, light) = BounceReference.ReadPfm(full + ".pfm");
        settings.Reference = (light, width, height, (settings.Reference?.Version ?? 0) + 1);
        return null;
    }

    // What gi.difference and the global illumination window say is shown.
    internal static string Shown(GlobalIlluminationSettings settings) => settings.Shown switch
    {
        BounceView.None => "showing the window as it is",
        _ => settings.Reference is { } given
            ? $"showing the frame against the reference of {given.Width} by {given.Height}, red where it is brighter and blue where it is darker"
            : "showing nothing until a reference is given",
    };

    // The parts of global illumination left out, as its window says them.
    internal static string Switches(GlobalIlluminationSettings settings)
    {
        var off = new List<string>();
        if (settings.AgainOff) off.Add("the light past the first bounce");
        if (settings.GlowOff) off.Add("the glow lights");
        if (!settings.GlowMarched) off.Add("the glow lights' marches, the split's rays taking the carried emitters' light where they trace the window's meshes");
        if (settings.AlbedoOff) off.Add("the surfaces' colors");
        if (settings.SpecularOff) off.Add("the surfaces' reflection of the indirect light");
        if (settings.NormalMapsOff) off.Add("the surfaces' normal maps");
        if (settings.PointsOff) off.Add("the faint glow lights at a hit taken as one point");
        var said = off.Count == 0 ? "every part of global illumination is on" : $"{string.Join(", ", off)} left out";
        if (settings.SplitRest) said += ", the split probes at rest once their light has settled";
        if (settings.Quality != GlobalIllumination.High) return said;
        var device = ConsoleHost.World is { } world && world.TryGetResource<Renderer>(out var renderer) && renderer.Context.Graphics is GraphicsDevice { CanQueryRays: true };
        return settings.RaysLeftOff is not null ? $"{said}, the split's rays traced through the field, the device's rays left off since its memory did not hold their structures"
            : settings.RaysOff ? $"{said}, the split's rays traced through the field, the device's rays off by gi.rays"
            : !device ? $"{said}, the split's rays traced through the field, the device tracing no rays"
            : $"{said}, the split's rays traced through the meshes";
    }
}

using System.Text;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Speakers;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Presets;

/// <summary>The explicitly selected presets will be saved and published one by one, with no attempt to overwrite existing targets. In case of failure, the output will be cleared, and it does not constitute a multi-file atomic transaction.</summary>
public static class PresetBatchExporter
{
    private const int MAXIMUM_STEM_BYTES = 180;

    /// <summary>For each selected style, an independent .aegistyles file containing the specific style and all associated fonts will be generated.</summary>
    public static Task ExportStylesAsync(IEnumerable<CapturedSubtitleStyle> presets, string directory,
        CancellationToken cancellationToken = default)
    {
        return ExportStylesAsync(presets, directory, null, cancellationToken);
    }

    /// <summary>Stages every selected style before entering a non-cancellable publication phase.</summary>
    public static async Task ExportStylesAsync(IEnumerable<CapturedSubtitleStyle> presets, string directory, Action? beforePublish,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        cancellationToken.ThrowIfCancellationRequested();
        var selection = presets.ToArray();
        if (selection.Length == 0)
        {
            return;
        }

        var identities = new HashSet<Guid>();
        var entries = new List<(Guid Id, string Stem, Func<string, CancellationToken, Task> Write)>();
        foreach (var captured in selection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var preset = captured.Preset;
            SubtitleStylePresetValidator.Validate(preset);
            if (!identities.Add(preset.Id))
            {
                throw new InvalidDataException("The preset identifiers for the styles to be exported are duplicated.");
            }

            entries.Add((preset.Id, SafeStem(preset.Name), (path, token) =>
                SubtitleStylePresetStore.SaveAsync(new() { Styles = new() { Presets = [preset] }, FontFamilies = captured.FontFamilies }, path, token)));
        }

        await ExportAsync(entries, directory, ".aegistyles", beforePublish, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Each selected built-in or personal script will be named after its script identifier, and a separate .aegifx file will be generated.</summary>
    public static Task ExportEffectsAsync(IEnumerable<EffectScriptPreset> presets, string directory,
        CancellationToken cancellationToken = default)
    {
        return ExportEffectsAsync(presets, directory, null, cancellationToken);
    }

    /// <summary>Stages every selected effect script before entering a non-cancellable publication phase.</summary>
    public static async Task ExportEffectsAsync(IEnumerable<EffectScriptPreset> presets, string directory, Action? beforePublish,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        cancellationToken.ThrowIfCancellationRequested();
        var selection = presets.ToArray();
        if (selection.Length == 0)
        {
            return;
        }

        var identities = new HashSet<Guid>();
        var entries = new List<(Guid Id, string Stem, Func<string, CancellationToken, Task> Write)>();
        foreach (var preset in selection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(preset);
            var script = EffectScriptParser.Parse(preset.Source);
            if (preset.Id == Guid.Empty || !identities.Add(preset.Id))
            {
                throw new InvalidDataException("The identifiers of the effect templates to be exported are invalid or duplicate.");
            }

            entries.Add((preset.Id, SafeStem(script.Id), (path, token) =>
                EffectScriptPresetStore.WriteScriptAsync(preset.Source, path, token)));
        }

        await ExportAsync(entries, directory, ".aegifx", beforePublish, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the exact style destinations used by a frozen batch selection.</summary>
    public static IReadOnlyList<string> GetStyleDestinations(IEnumerable<SubtitleStylePreset> presets, string directory)
    {
        ArgumentNullException.ThrowIfNull(presets);
        var entries = presets.Select(preset =>
        {
            ArgumentNullException.ThrowIfNull(preset);
            return (preset.Id, SafeStem(preset.Name));
        }).ToArray();
        return GetDestinations(entries, directory, ".aegistyles");
    }

    /// <summary>Returns the exact effect destinations used by a frozen batch selection.</summary>
    public static IReadOnlyList<string> GetEffectDestinations(IEnumerable<EffectScriptPreset> presets, string directory)
    {
        ArgumentNullException.ThrowIfNull(presets);
        var entries = presets.Select(preset =>
        {
            ArgumentNullException.ThrowIfNull(preset);
            return (preset.Id, SafeStem(EffectScriptParser.Parse(preset.Source).Id));
        }).ToArray();
        return GetDestinations(entries, directory, ".aegifx");
    }

    internal static IReadOnlyList<string> GetVoiceDestinations(IEnumerable<SpeakerVoiceProfile> voices, string directory)
    {
        var entries = voices.Select(voice =>
        {
            ArgumentNullException.ThrowIfNull(voice);
            voice.Speaker.Validate();
            return (voice.Speaker.Id, SafeStem(voice.Speaker.Name));
        }).ToArray();
        return GetDestinations(entries, directory, ".aegivoice");
    }

    internal static IReadOnlyList<string> GetExportPresetDestinations(IEnumerable<VideoExportPreset> presets, string directory)
    {
        var entries = presets.Select(preset =>
        {
            ArgumentNullException.ThrowIfNull(preset);
            return (preset.Id, SafeStem(preset.Name));
        }).ToArray();
        return GetDestinations(entries, directory, ".aegiexports");
    }

    internal static IReadOnlyList<string> GetBlockDestinations(IEnumerable<EffectBlock> blocks, string directory)
    {
        var entries = blocks.Select(block => (block.Id, SafeStem(block.Name))).ToArray();
        return GetDestinations(entries, directory, ".aegiblock");
    }

    private static string[] GetDestinations((Guid Id, string Stem)[] entries, string directory, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var identities = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            if (entry.Id == Guid.Empty || !identities.Add(entry.Id))
            {
                throw new InvalidDataException("The identifier of the preset to be exported must be non-empty and unique.");
            }
        }

        var destination = Path.GetFullPath(directory);
        return ResolveFilenames(entries, extension).Select(filename => Path.Combine(destination, filename)).ToArray();
    }

    private static async Task ExportAsync(List<(Guid Id, string Stem, Func<string, CancellationToken, Task> Write)> entries,
        string directory, string extension, Action? beforePublish, CancellationToken cancellationToken)
    {
        var destination = Path.GetFullPath(directory);
        var filenames = ResolveFilenames(entries.Select(entry => (entry.Id, entry.Stem)).ToArray(), extension);
        var paths = filenames.Select(filename => Path.Combine(destination, filename)).ToArray();
        foreach (var path in paths)
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                throw new IOException($"The target for export already exists. No files will be overwritten: {path}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(destination);
        var stagingDirectory = Path.Combine(destination, $".aeginext-export-{Guid.NewGuid():N}");
        var published = new List<string>();
        try
        {
            Directory.CreateDirectory(stagingDirectory);
            for (var index = 0; index < entries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await entries[index].Write(Path.Combine(stagingDirectory, filenames[index]), cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            beforePublish?.Invoke();
            var publicationToken = beforePublish is null ? cancellationToken : CancellationToken.None;
            for (var index = 0; index < entries.Count; index++)
            {
                publicationToken.ThrowIfCancellationRequested();
                File.Move(Path.Combine(stagingDirectory, filenames[index]), paths[index]);
                published.Add(paths[index]);
            }

            Directory.Delete(stagingDirectory);
        }
        catch (Exception failure)
        {
            var cleanupErrors = Cleanup(published, stagingDirectory);
            if (cleanupErrors.Count != 0)
            {
                throw new AggregateException("The batch export failed. Some items were not cleared during this process.", [failure, .. cleanupErrors]);
            }

            throw;
        }
    }

    private static string[] ResolveFilenames((Guid Id, string Stem)[] entries, string extension)
    {
        var suffixed = new HashSet<Guid>();
        while (true)
        {
            var candidates = entries.Select(entry => entry.Stem + (suffixed.Contains(entry.Id) ? $"-{entry.Id:N}" : string.Empty)).ToArray();
            var conflicts = candidates.Select((candidate, index) => (candidate, entries[index].Id))
                .GroupBy(item => item.candidate, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).ToArray();
            if (conflicts.Length == 0)
            {
                return candidates.Select(candidate => candidate + extension).ToArray();
            }

            foreach (var conflict in conflicts)
            {
                foreach (var entry in conflict)
                {
                    suffixed.Add(entry.Id);
                }
            }
        }
    }

    private static string SafeStem(string name)
    {
        var cleaned = new string(name.Select(character => char.IsControl(character) || "/\\:<>\"|?*".Contains(character, StringComparison.Ordinal)
            ? '_' : character).ToArray()).Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var rune in cleaned.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MAXIMUM_STEM_BYTES)
            {
                break;
            }

            builder.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }

        var stem = builder.ToString().TrimEnd(' ', '.');
        if (stem.Length == 0)
        {
            stem = "preset";
        }

        var deviceStem = stem.Split('.')[0];
        if (deviceStem.Equals("CON", StringComparison.OrdinalIgnoreCase) || deviceStem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            deviceStem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || deviceStem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            deviceStem.Length == 4 && deviceStem[3] is >= '1' and <= '9' &&
            (deviceStem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || deviceStem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)))
        {
            stem = "_" + stem;
        }

        return stem;
    }

    private static List<Exception> Cleanup(List<string> published, string stagingDirectory)
    {
        var errors = new List<Exception>();
        foreach (var path in published.AsEnumerable().Reverse())
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                errors.Add(error);
            }
        }

        try
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            errors.Add(error);
        }

        return errors;
    }
}

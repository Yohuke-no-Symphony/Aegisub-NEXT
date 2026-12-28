using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Fonts;
using AegiNext.Application.Fonts;
using AegiNext.Application.Speakers;
using AegiNext.Export.Presets;
using AegiNext.SubtitleFormats;

namespace AegiNext.Application.Presets;

/// <summary>Frozen effect library exchange input. Analyze conflicts and merge atoms based on user selection. Does not own any host repositories.</summary>
public sealed class EffectLibraryTransferService
{
    private readonly EffectLibraryRepository repository;
    private readonly IFontFamilySource fontSource;
    private readonly IFontFamilyValidator fontValidator;
    private readonly ImmutableArray<FontFamilyBundle> frozenFontFamilies;

    /// <summary>Use a shared effect library repository that is unique to the application.</summary>
    public EffectLibraryTransferService(EffectLibraryRepository repository, IFontFamilySource fontSource, IFontFamilyValidator fontValidator,
        ImmutableArray<FontFamilyBundle> frozenFontFamilies = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(fontSource);
        ArgumentNullException.ThrowIfNull(fontValidator);
        this.repository = repository;
        this.fontSource = fontSource;
        this.fontValidator = fontValidator;
        this.frozenFontFamilies = frozenFontFamilies;
    }

    /// <summary>Read multiple independent files and packages to generate a complete conflict preview that is bound to the current revision. No imported content will be committed.</summary>
    public async Task<EffectLibraryImportPlan> AnalyzeImportAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default,
        IAssFontSizeResolver? assFontSizeResolver = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var inputs = paths.ToArray();
        await repository.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var captured = repository.Snapshot;
        var entries = new List<EffectLibraryImportEntry>();
        long inputBytes = 0;
        var inputFonts = new Dictionary<string, FontFamilyBundle>(StringComparer.OrdinalIgnoreCase);
        var inputFontData = new Dictionary<string, ImmutableArray<byte>>(StringComparer.Ordinal);
        var voiceImport = new EffectLibraryVoiceImport(captured.Voices);
        foreach (var path in inputs)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            cancellationToken.ThrowIfCancellationRequested();
            var sourceName = Path.GetFileName(path);
            var extension = Path.GetExtension(path).ToLowerInvariant();
            switch (extension)
            {
                case ".ass":
                    var assStyles = await AssStylePresetImporter.LoadAsync(path, assFontSizeResolver, cancellationToken).ConfigureAwait(false);
                    foreach (var entry in assStyles)
                    {
                        AddInput(entries, entry, ref inputBytes);
                    }
                    break;
                case ".aegistyles":
                    var collection = await SubtitleStylePresetStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
                    RegisterFamilies(collection.FontFamilies, inputFonts, inputFontData);
                    foreach (var preset in collection.Styles.Presets)
                    {
                        AddInput(entries, StyleEntry(preset, collection.FontFamilies.Select(family => inputFonts[family.FamilyName]), sourceName), ref inputBytes);
                    }
                    break;
                case ".aegiexports":
                    var exports = await VideoExportPresetStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
                    foreach (var preset in exports.Presets)
                    {
                        AddInput(entries, ExportPresetEntry(preset, sourceName), ref inputBytes);
                    }
                    break;
                case ".aegiblock":
                    var definition = await EffectBlockStore.ReadAsync(path, cancellationToken).ConfigureAwait(false);
                    AddInput(entries, BlockEntry(definition, sourceName), ref inputBytes);
                    break;
                case ".aegieffect":
                    var complete = await EffectScriptPresetStore.ReadPresetAsync(path, cancellationToken).ConfigureAwait(false);
                    AddInput(entries, EffectEntry(complete, true, sourceName), ref inputBytes);
                    break;
                case ".aegifx":
                    var script = await EffectScriptPresetStore.ReadScriptAsync(path, cancellationToken).ConfigureAwait(false);
                    AddInput(entries, new()
                    {
                        Kind = EffectLibraryItemKind.EFFECT,
                        Effect = new(Guid.NewGuid(), script.Script.Id, script.Source),
                        DslId = script.Script.Id,
                        SourceName = sourceName
                    }, ref inputBytes);
                    break;
                case ".aegilibrary":
                case ".aegivoice":
                    var kind = extension == ".aegivoice" ? EffectLibraryArchiveKind.VOICE : EffectLibraryArchiveKind.LIBRARY;
                    var package = await EffectLibraryPackageStore.LoadCoreAsync(path, kind, cancellationToken).ConfigureAwait(false);
                    RegisterFamilies(package.FontFamilies, inputFonts, inputFontData);
                    foreach (var preset in package.Styles.Presets)
                    {
                        AddInput(entries, StyleEntry(preset, package.FontFamilies.Select(family => inputFonts[family.FamilyName]), sourceName), ref inputBytes);
                    }
                    foreach (var preset in package.Effects.Presets)
                    {
                        AddInput(entries, EffectEntry(preset, true, sourceName), ref inputBytes);
                    }
                    foreach (var block in package.Blocks)
                    {
                        AddInput(entries, BlockEntry(block, sourceName), ref inputBytes);
                    }
                    foreach (var voice in package.Voices)
                    {
                        foreach (var entry in voiceImport.Capture(voice, sourceName, ref inputBytes))
                        {
                            AddInput(entries, entry, ref inputBytes);
                        }
                    }
                    foreach (var preset in package.ExportPresets.Presets)
                    {
                        AddInput(entries, ExportPresetEntry(preset, sourceName), ref inputBytes);
                    }
                    break;
                default:
                    throw new InvalidDataException("Select an ASS subtitle file, style, effect, block, script, voice, video export preset, or resource package.");
            }
            PrivateFontFiles.ValidateInputBudget(inputFonts.Values, inputBytes);
        }
        var frozen = entries.ToImmutableArray();
        var rows = frozen.Select((entry, index) => AnalyzeRow(entry, index, captured)).ToArray();
        GroupInputVersions(frozen, rows);
        cancellationToken.ThrowIfCancellationRequested();
        return new(repository, captured.Revision, rows.ToImmutableArray(), frozen);
    }

    /// <summary>Select the user to be frozen according to the row number. Merging will only occur when the revisions are still valid. A conflict group can accept at most one version at a time.</summary>
    public Task CommitImportAsync(EffectLibraryImportPlan plan, IReadOnlyDictionary<int, EffectLibraryImportDecision> decisions,
        Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(decisions);
        if (!ReferenceEquals(plan.Owner, repository))
        {
            throw new ArgumentException("The preview function is associated with another effect library.", nameof(plan));
        }
        var frozen = decisions.ToDictionary(pair => pair.Key, pair => pair.Value);
        if (frozen.Any(pair => pair.Key < 0 || pair.Key >= plan.Rows.Length || !Enum.IsDefined(pair.Value)))
        {
            throw new InvalidDataException("The imported files contain invalid entries or errors in their structure.");
        }
        var choices = plan.Rows.Select(row => frozen.GetValueOrDefault(row.Index, DefaultDecision(row))).ToArray();
        foreach (var row in plan.Rows)
        {
            var decision = choices[row.Index];
            if (decision == EffectLibraryImportDecision.IMPORT && !row.CanImport ||
                decision == EffectLibraryImportDecision.REPLACE && !row.CanReplace ||
                decision == EffectLibraryImportDecision.MERGE_PROFILE && !row.CanMergeProfile ||
                decision == EffectLibraryImportDecision.AS_NEW_VERSION && !row.CanImportAsNewVersion)
            {
                throw new InvalidDataException("The selected operation is not allowed for this import operation.");
            }
        }
        if (plan.Rows.Where(row => row.ConflictGroupId.HasValue && choices[row.Index] != EffectLibraryImportDecision.SKIP)
            .GroupBy(row => row.ConflictGroupId).Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("Only one import version can be selected for the same conflict group.");
        }
        return repository.UpdateAsync(plan.ExpectedRevision, current => Merge(current, plan, choices), beforeCommit, cancellationToken);
    }

    /// <summary>Export a style, with the complete font family included by default. You can also export only the original style parameters.</summary>
    public Task ExportStyleAsync(SubtitleStylePreset preset, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default, bool includeFonts = true)
    {
        return ExportStylesAsync(new() { Presets = [preset] }, path, beforeCommit, cancellationToken, includeFonts);
    }

    /// <summary>When selecting the exported frozen styles, they will only be written to the target after all font families have been collected.</summary>
    public async Task ExportStylesAsync(SubtitleStylePresetCollection styles, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default, bool includeFonts = true)
    {
        RequireExportPath(path);
        var prepared = await CaptureExportFamiliesAsync(styles.Presets, repository.Snapshot.FontFamilies, cancellationToken, includeFonts).ConfigureAwait(false);
        await SubtitleStylePresetStore.SaveAsync(new()
        {
            Styles = styles with { Presets = prepared.Styles }, IncludesFonts = includeFonts, FontFamilies = prepared.Families
        }, path, beforeCommit, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Exports a reusable block with its nested content and exposed inputs.</summary>
    public Task ExportBlockAsync(EffectBlock block, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default)
    {
        RequireExportPath(path);
        return EffectBlockStore.WriteAsync(block, path, beforeCommit, cancellationToken);
    }

    /// <summary>Export a complete personal effect, retaining the existing library identity, display name, and source text.</summary>
    public Task ExportEffectAsync(EffectScriptPreset preset, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default)
    {
        RequireExportPath(path);
        return EffectScriptPresetStore.WritePresetAsync(preset, path, beforeCommit, cancellationToken);
    }

    /// <summary>Export an independent .aegivoice file containing a role and its selected voice samples and model versions.</summary>
    public Task ExportVoiceAsync(SpeakerVoiceProfile voice, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(voice);
        RequireExportPath(path);
        return EffectLibraryPackageStore.SaveCoreAsync(new() { Voices = [voice], IncludesFonts = false },
            path, EffectLibraryArchiveKind.VOICE, beforeCommit, cancellationToken);
    }

    /// <summary>Export a frozen video export preset as a standalone .aegiexports file.</summary>
    public Task ExportPresetAsync(VideoExportPreset preset, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        RequireExportPath(path);
        return VideoExportPresetStore.SaveAsync(new() { Presets = [preset] }, path, beforeCommit, cancellationToken);
    }

    /// <summary>Export the original .aegifx source text containing built-in or personal effects.</summary>
    public Task ExportEffectSourceAsync(EffectScriptPreset preset, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        RequireExportPath(path);
        return EffectScriptPresetStore.WriteScriptAsync(preset.Source, path, beforeCommit, cancellationToken);
    }

    /// <summary>Returns the target path that is consistent with the export of a complete independent file, for the host to declare task resources and freeze the target.</summary>
    public IReadOnlyList<string> GetIndependentDestinations(IEnumerable<SubtitleStylePreset> styles,
        IEnumerable<EffectScriptPreset> effects, string directory, IEnumerable<SpeakerVoiceProfile>? voices = null,
        IEnumerable<VideoExportPreset>? exportPresets = null, IEnumerable<EffectBlock>? blocks = null)
    {
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(effects);
        RequireExportPath(directory);
        var stylePaths = PresetBatchExporter.GetStyleDestinations(styles, directory);
        var effectPaths = PresetBatchExporter.GetEffectDestinations(effects, directory).Select(path => Path.ChangeExtension(path, ".aegieffect"));
        var voicePaths = PresetBatchExporter.GetVoiceDestinations(voices ?? [], directory);
        var exportPaths = PresetBatchExporter.GetExportPresetDestinations(exportPresets ?? [], directory);
        var blockPaths = PresetBatchExporter.GetBlockDestinations(blocks ?? [], directory);
        var destinations = stylePaths.Concat(effectPaths).Concat(voicePaths).Concat(exportPaths).Concat(blockPaths).ToArray();
        foreach (var path in destinations)
        {
            RequireExportPath(path);
        }
        return destinations;
    }

    /// <summary>All individual options are saved temporarily first, and then each individual file is published separately. Overwriting existing targets is not allowed. If there is a failure, the current output will be cleared.</summary>
    public async Task ExportIndependentAsync(IEnumerable<SubtitleStylePreset> styles, IEnumerable<EffectScriptPreset> effects,
        string directory, Action? beforeCommit = null, CancellationToken cancellationToken = default, bool includeFonts = true,
        IEnumerable<SpeakerVoiceProfile>? voices = null, IEnumerable<VideoExportPreset>? exportPresets = null, IEnumerable<EffectBlock>? blocks = null)
    {
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(effects);
        var selectedStyles = styles.ToImmutableArray();
        var selectedEffects = effects.ToImmutableArray();
        var selectedVoices = voices?.ToImmutableArray() ?? [];
        var selectedExports = exportPresets?.ToImmutableArray() ?? [];
        var selectedBlocks = blocks?.ToImmutableArray() ?? [];
        cancellationToken.ThrowIfCancellationRequested();
        _ = SubtitleStylePresetMetadataStore.Serialize(new() { Presets = selectedStyles });
        _ = EffectScriptPresetStore.Serialize(new() { Presets = selectedEffects });
        VideoExportPresetValidator.Validate(new VideoExportPresetCollection { Presets = selectedExports });
        RequireExportPath(directory);
        var destinations = GetIndependentDestinations(selectedStyles, selectedEffects, directory, selectedVoices, selectedExports, selectedBlocks);
        if (destinations.Count == 0)
        {
            return;
        }
        foreach (var path in destinations)
        {
            RequireExportPath(path);
            if (File.Exists(path) || Directory.Exists(path))
            {
                throw new IOException($"The target for export already exists. No files will be overwritten: {path}");
            }
        }
        var prepared = await CaptureExportFamiliesAsync(selectedStyles, repository.Snapshot.FontFamilies, cancellationToken, includeFonts).ConfigureAwait(false);
        selectedStyles = prepared.Styles;
        var families = prepared.Families;
        var destination = Path.GetFullPath(directory);
        Directory.CreateDirectory(destination);
        var staging = Path.Combine(destination, $".aeginext-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        var published = new List<string>();
        try
        {
            for (var index = 0; index < destinations.Count; index++)
            {
                var stagedPath = Path.Combine(staging, Path.GetFileName(destinations[index]));
                if (index < selectedStyles.Length)
                {
                    var preset = selectedStyles[index];
                    await SubtitleStylePresetStore.SaveAsync(new()
                    {
                        Styles = new() { Presets = [preset] },
                        IncludesFonts = includeFonts,
                        FontFamilies = families.Where(family => string.Equals(family.FamilyName, preset.Style.FontFamily, StringComparison.OrdinalIgnoreCase)).ToImmutableArray()
                    }, stagedPath, cancellationToken).ConfigureAwait(false);
                }
                else if (index < selectedStyles.Length + selectedEffects.Length)
                {
                    await EffectScriptPresetStore.WritePresetAsync(selectedEffects[index - selectedStyles.Length], stagedPath, cancellationToken).ConfigureAwait(false);
                }
                else if (index < selectedStyles.Length + selectedEffects.Length + selectedVoices.Length)
                {
                    var voice = selectedVoices[index - selectedStyles.Length - selectedEffects.Length];
                    await ExportVoiceAsync(voice, stagedPath, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                else if (index < destinations.Count - selectedBlocks.Length)
                {
                    var preset = selectedExports[index - selectedStyles.Length - selectedEffects.Length - selectedVoices.Length];
                    await ExportPresetAsync(preset, stagedPath, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    var block = selectedBlocks[index - (destinations.Count - selectedBlocks.Length)];
                    await ExportBlockAsync(block, stagedPath, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            var publicationToken = beforeCommit is null ? cancellationToken : CancellationToken.None;
            foreach (var path in destinations)
            {
                publicationToken.ThrowIfCancellationRequested();
                RequireExportPath(path);
                File.Move(Path.Combine(staging, Path.GetFileName(path)), path);
                published.Add(path);
            }
            Directory.Delete(staging);
        }
        catch (Exception failure)
        {
            var errors = CleanupExport(published, staging);
            if (errors.Count != 0)
            {
                throw new AggregateException("The export of the independent file failed. Some of the output items were not cleared.", [failure, .. errors]);
            }
            throw;
        }
    }

    /// <summary>The selected fonts will be frozen and packed together. By default, all available fonts will be included in the package. If no font is specified, the original font identity will be retained.</summary>
    public Task ExportPackageAsync(IEnumerable<SubtitleStylePreset> styles, IEnumerable<EffectScriptPreset> effects,
        string path, Action? beforeCommit = null, CancellationToken cancellationToken = default, bool includeFonts = true,
        IEnumerable<SpeakerVoiceProfile>? voices = null, IEnumerable<VideoExportPreset>? exportPresets = null, IEnumerable<EffectBlock>? blocks = null)
    {
        return ExportPackageCoreAsync(styles, effects, voices ?? [], exportPresets ?? [], blocks ?? [], repository.Snapshot.FontFamilies,
            path, beforeCommit, cancellationToken, includeFonts);
    }

    /// <summary>Freeze the entire personal effect library and export it.</summary>
    public async Task ExportAllPackageAsync(string path, Action? beforeCommit = null, CancellationToken cancellationToken = default,
        bool includeFonts = true)
    {
        await repository.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await ExportAllPackageAsync(repository.Snapshot, path, beforeCommit, cancellationToken, includeFonts).ConfigureAwait(false);
    }

    /// <summary>Export the snapshot of the personal effects library that is frozen in front of the selector.</summary>
    public Task ExportAllPackageAsync(EffectLibrarySnapshot snapshot, string path, Action? beforeCommit = null,
        CancellationToken cancellationToken = default, bool includeFonts = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return ExportPackageCoreAsync(snapshot.Styles.Presets, snapshot.Effects.Presets, snapshot.Voices, snapshot.ExportPresets.Presets, snapshot.Blocks, snapshot.FontFamilies,
            path, beforeCommit, cancellationToken, includeFonts);
    }

    private async Task ExportPackageCoreAsync(IEnumerable<SubtitleStylePreset> styles, IEnumerable<EffectScriptPreset> effects,
        IEnumerable<SpeakerVoiceProfile> voices, IEnumerable<VideoExportPreset> exportPresets,
        IEnumerable<EffectBlock> blocks, ImmutableArray<FontFamilyBundle> frozenFonts, string path, Action? beforeCommit,
        CancellationToken cancellationToken, bool includeFonts)
    {
        ArgumentNullException.ThrowIfNull(styles);
        ArgumentNullException.ThrowIfNull(effects);
        RequireExportPath(path);
        var selected = styles.ToImmutableArray();
        var selectedEffects = effects.ToImmutableArray();
        var selectedVoices = voices.ToImmutableArray();
        var selectedExports = exportPresets.ToImmutableArray();
        var selectedBlocks = blocks.ToImmutableArray();
        var prepared = await CaptureExportFamiliesAsync(selected, frozenFonts, cancellationToken, includeFonts).ConfigureAwait(false);
        selected = prepared.Styles;
        var families = prepared.Families;
        await EffectLibraryPackageStore.SaveAsync(new()
        {
            Styles = new() { Presets = selected }, Effects = new() { Presets = selectedEffects }, IncludesFonts = includeFonts,
            FontFamilies = families, Voices = selectedVoices, Blocks = selectedBlocks, ExportPresets = new() { Presets = selectedExports }
        }, path, beforeCommit, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(ImmutableArray<SubtitleStylePreset> Styles, ImmutableArray<FontFamilyBundle> Families)> CaptureExportFamiliesAsync(
        IEnumerable<SubtitleStylePreset> styles, ImmutableArray<FontFamilyBundle> availableFonts, CancellationToken cancellationToken, bool includeFonts)
    {
        var selected = styles.ToImmutableArray();
        cancellationToken.ThrowIfCancellationRequested();
        if (!includeFonts)
        {
            return (selected, []);
        }
        var captured = new Dictionary<string, FontFamilyBundle>(StringComparer.OrdinalIgnoreCase);
        var fonts = frozenFontFamilies.IsDefault ? availableFonts : frozenFontFamilies;
        foreach (var name in selected.Select(preset => preset.Style.FontFamily).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var family = fonts.FirstOrDefault(family => string.Equals(family.FamilyName, name, StringComparison.OrdinalIgnoreCase)) ??
                await fontSource.CaptureAsync(name, cancellationToken: cancellationToken).ConfigureAwait(false);
            fontValidator.Validate(family);
            captured.Add(name, family);
        }
        var families = captured.Values.DistinctBy(family => family.FamilyName, StringComparer.OrdinalIgnoreCase).ToImmutableArray();
        FontFamilyBundleValidator.Validate(families);
        return (selected.Select(preset => preset with { Style = preset.Style with { FontFamily = captured[preset.Style.FontFamily].FamilyName } }).ToImmutableArray(), families);
    }

    private void RegisterFamilies(ImmutableArray<FontFamilyBundle> families, Dictionary<string, FontFamilyBundle> known,
        Dictionary<string, ImmutableArray<byte>> files)
    {
        foreach (var family in families)
        {
            if (known.TryGetValue(family.FamilyName, out var previous))
            {
                if (!PrivateFontFiles.SameFamily(previous, family))
                {
                    throw new InvalidDataException("The imported files contain different versions of the same font family.");
                }
                continue;
            }
            fontValidator.Validate(family);
            known.Add(family.FamilyName, PrivateFontFiles.ShareFontData(family, files));
        }
    }

    private static EffectLibraryImportRow AnalyzeRow(EffectLibraryImportEntry entry, int index, EffectLibrarySnapshot snapshot)
    {
        var row = new EffectLibraryImportRow
        {
            Index = index,
            Kind = entry.Kind,
            Name = entry.Name,
            SourceName = entry.SourceName,
            IncludesFonts = !entry.FontFamilies.IsEmpty,
            DslId = entry.DslId,
            Diagnostics = entry.Diagnostics
        };
        if (entry.Voice is { } voice)
        {
            return AnalyzeVoiceRow(row, voice, snapshot.Voices, entry.HasVoiceModelConflict);
        }
        if (entry.Kind == EffectLibraryItemKind.EFFECT && BuiltinEffectScripts.Templates.FirstOrDefault(template =>
                template.Script.Id == entry.DslId) is { } builtin)
        {
            var same = string.Equals(builtin.Source, entry.Effect!.Source, StringComparison.Ordinal);
            return row with
            {
                Status = same ? EffectLibraryImportStatus.IDENTICAL : EffectLibraryImportStatus.CONFLICT,
                ConflictReason = same ? EffectLibraryImportConflictReason.NONE : EffectLibraryImportConflictReason.BUILTIN_READ_ONLY
            };
        }
        var targets = new Dictionary<Guid, string>();
        if (entry.Kind == EffectLibraryItemKind.STYLE)
        {
            foreach (var preset in snapshot.Styles.Presets.Where(preset => preset.Id == entry.ExternalId ||
                         string.Equals(preset.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
            {
                targets.Add(preset.Id, preset.Name);
            }
        }
        else if (entry.Kind == EffectLibraryItemKind.BLOCK)
        {
            foreach (var block in snapshot.Blocks.Where(block => block.Id == entry.ExternalId ||
                         string.Equals(block.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
            {
                targets.Add(block.Id, block.Name);
            }
        }
        else if (entry.Kind == EffectLibraryItemKind.EXPORT_PRESET)
        {
            foreach (var preset in snapshot.ExportPresets.Presets.Where(preset => preset.Id == entry.ExternalId ||
                         string.Equals(preset.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
            {
                targets.Add(preset.Id, preset.Name);
            }
        }
        else
        {
            foreach (var preset in snapshot.Effects.Presets)
            {
                if (preset.Id == entry.ExternalId || string.Equals(preset.Name.Trim(), entry.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(EffectScriptParser.Parse(preset.Source).Id, entry.DslId, StringComparison.Ordinal))
                {
                    targets.Add(preset.Id, preset.Name);
                }
            }
        }
        if (targets.Count > 1)
        {
            return row with
            {
                Status = EffectLibraryImportStatus.CONFLICT,
                ConflictReason = EffectLibraryImportConflictReason.MULTIPLE_TARGETS,
                ConflictingNames = targets.Values.ToImmutableArray()
            };
        }
        if (targets.Count == 0)
        {
            return row with { Status = EffectLibraryImportStatus.NEW, CanImport = true };
        }
        var targetId = targets.Keys.Single();
        var sameContent = entry.Kind switch
        {
            EffectLibraryItemKind.STYLE => SameStyle(entry.Style!, snapshot.Styles.Presets.Single(preset => preset.Id == targetId)) &&
                SameFonts(entry.FontFamilies, snapshot.FontFamilies),
            EffectLibraryItemKind.BLOCK => SameBlock(entry.Block!, snapshot.Blocks.Single(block => block.Id == targetId)),
            EffectLibraryItemKind.EXPORT_PRESET => SameExportPreset(entry.ExportPreset!, snapshot.ExportPresets.Presets.Single(preset => preset.Id == targetId)),
            _ => SameEffect(entry.Effect!, entry.HasEffectName, snapshot.Effects.Presets.Single(preset => preset.Id == targetId), true)
        };
        return row with
        {
            TargetId = targetId,
            PreviousDslId = entry.Kind == EffectLibraryItemKind.EFFECT
                ? EffectScriptParser.Parse(snapshot.Effects.Presets.Single(preset => preset.Id == targetId).Source).Id : null,
            Status = sameContent ? EffectLibraryImportStatus.IDENTICAL : EffectLibraryImportStatus.CONFLICT,
            CanReplace = !sameContent,
            ConflictReason = sameContent ? EffectLibraryImportConflictReason.NONE : EffectLibraryImportConflictReason.DIFFERENT_CONTENT,
            ConflictingNames = [targets[targetId]]
        };
    }

    private static EffectLibraryImportRow AnalyzeVoiceRow(EffectLibraryImportRow row, SpeakerVoiceProfile incoming,
        ImmutableArray<SpeakerVoiceProfile> existing, bool hasModelConflict)
    {
        row = row with { VoiceSampleCount = incoming.Samples.Length, VoiceModelCount = incoming.Models.Length };
        var target = existing.FirstOrDefault(voice => voice.Speaker.Id == incoming.Speaker.Id);
        if (incoming.IsPartial)
        {
            return EffectLibraryVoiceImport.AnalyzePartial(row, incoming, target, hasModelConflict);
        }
        if (target is null)
        {
            return row with { Status = EffectLibraryImportStatus.NEW, CanImport = true };
        }
        var same = SameVoice(incoming, target);
        return row with
        {
            TargetId = target.Speaker.Id,
            Status = same ? EffectLibraryImportStatus.IDENTICAL : EffectLibraryImportStatus.CONFLICT,
            CanReplace = !same,
            ConflictReason = same ? EffectLibraryImportConflictReason.NONE : EffectLibraryImportConflictReason.DIFFERENT_CONTENT,
            ConflictingNames = [target.Speaker.Name]
        };
    }

    private static void GroupInputVersions(ImmutableArray<EffectLibraryImportEntry> entries, EffectLibraryImportRow[] rows)
    {
        var parents = Enumerable.Range(0, rows.Length).ToArray();
        var keys = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < rows.Length; index++)
        {
            if (entries[index].Voice is { IsPartial: true } ||
                rows[index].ConflictReason is EffectLibraryImportConflictReason.MULTIPLE_TARGETS or EffectLibraryImportConflictReason.BUILTIN_READ_ONLY ||
                rows[index].TargetId is null && rows[index].Status == EffectLibraryImportStatus.IDENTICAL)
            {
                continue;
            }
            foreach (var key in InputKeys(entries[index], rows[index]))
            {
                if (keys.TryGetValue(key, out var other))
                {
                    var first = FindGroup(parents, index);
                    var second = FindGroup(parents, other);
                    parents[Math.Max(first, second)] = Math.Min(first, second);
                }
                else
                {
                    keys.Add(key, index);
                }
            }
        }
        foreach (var group in Enumerable.Range(0, rows.Length).GroupBy(index => FindGroup(parents, index)))
        {
            var indices = group.OrderByDescending(index => entries[index].HasEffectName).ThenBy(index => index).ToArray();
            if (indices.Length < 2)
            {
                continue;
            }
            var representatives = new List<int>();
            foreach (var index in indices)
            {
                if (representatives.Any(other => rows[other].TargetId == rows[index].TargetId && SameInput(entries[other], entries[index])))
                {
                    rows[index] = rows[index] with { Status = EffectLibraryImportStatus.IDENTICAL, CanImport = false, CanReplace = false,
                        ConflictReason = EffectLibraryImportConflictReason.NONE };
                }
                else
                {
                    representatives.Add(index);
                }
            }
            if (representatives.Count < 2)
            {
                continue;
            }
            var groupId = indices.Min();
            var names = representatives.Select(index => rows[index].Name).ToImmutableArray();
            foreach (var index in indices)
            {
                var row = rows[index];
                rows[index] = row with
                {
                    ConflictGroupId = groupId,
                    Status = row.Status == EffectLibraryImportStatus.NEW ? EffectLibraryImportStatus.CONFLICT : row.Status,
                    ConflictReason = row.Status == EffectLibraryImportStatus.IDENTICAL ? row.ConflictReason : EffectLibraryImportConflictReason.MULTIPLE_INPUT_VERSIONS,
                    ConflictingNames = names
                };
            }
        }
    }

    private static IEnumerable<string> InputKeys(EffectLibraryImportEntry entry, EffectLibraryImportRow row)
    {
        var prefix = entry.Kind switch
        {
            EffectLibraryItemKind.STYLE => "style:",
            EffectLibraryItemKind.VOICE => "voice:",
            EffectLibraryItemKind.BLOCK => "block:",
            EffectLibraryItemKind.EXPORT_PRESET => "export:",
            _ => "effect:"
        };
        if (entry.ExternalId is { } id)
        {
            yield return prefix + "id:" + id.ToString("N");
        }
        if (entry.Kind == EffectLibraryItemKind.VOICE)
        {
            yield break;
        }
        yield return prefix + "name:" + entry.Name.Trim().ToUpperInvariant();
        if (entry.DslId is { } dslId)
        {
            yield return prefix + "dsl:" + dslId;
        }
        if (row.TargetId is { } target)
        {
            yield return prefix + "target:" + target.ToString("N");
        }
    }

    private static int FindGroup(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }
        return index;
    }

    private static EffectLibrarySnapshot Merge(EffectLibrarySnapshot current, EffectLibraryImportPlan plan,
        EffectLibraryImportDecision[] choices)
    {
        var styles = current.Styles.Presets;
        var effects = current.Effects.Presets;
        var blocks = current.Blocks;
        var fonts = current.FontFamilies;
        var voices = EffectLibraryVoiceImport.Merge(current.Voices, plan, choices);
        var exports = current.ExportPresets.Presets;
        foreach (var row in plan.Rows)
        {
            var decision = choices[row.Index];
            if (decision == EffectLibraryImportDecision.SKIP || row.Kind == EffectLibraryItemKind.VOICE)
            {
                continue;
            }
            var entry = plan.Entries[row.Index];
            if (entry.Kind == EffectLibraryItemKind.STYLE)
            {
                var preset = entry.Style!;
                if (!entry.FontFamilies.IsEmpty)
                {
                    fonts = PrivateFontFiles.Merge(fonts, entry.FontFamilies);
                }
                if (decision == EffectLibraryImportDecision.IMPORT)
                {
                    styles = styles.Add(preset);
                }
                else
                {
                    var target = styles.Single(item => item.Id == row.TargetId);
                    styles = styles.SetItem(styles.IndexOf(target), preset with { Id = target.Id });
                }
            }
            else if (entry.Block is { } block)
            {
                if (decision == EffectLibraryImportDecision.IMPORT)
                {
                    blocks = blocks.Add(block);
                }
                else
                {
                    var target = blocks.Single(item => item.Id == row.TargetId);
                    blocks = blocks.Replace(target, block with { Id = target.Id });
                }
            }
            else if (entry.ExportPreset is { } export)
            {
                if (decision == EffectLibraryImportDecision.IMPORT)
                {
                    exports = exports.Add(export);
                }
                else
                {
                    var target = exports.Single(item => item.Id == row.TargetId);
                    exports = exports.Replace(target, export with { Id = target.Id });
                }
            }
            else
            {
                var preset = entry.Effect!;
                if (decision == EffectLibraryImportDecision.IMPORT)
                {
                    effects = effects.Add(preset);
                }
                else
                {
                    var target = effects.Single(item => item.Id == row.TargetId);
                    effects = effects.SetItem(effects.IndexOf(target), preset with { Id = target.Id, Name = entry.HasEffectName ? preset.Name : target.Name });
                }
            }
        }
        return current with
        {
            Styles = styles == current.Styles.Presets ? current.Styles : current.Styles with { Presets = styles },
            Effects = effects == current.Effects.Presets ? current.Effects : current.Effects with { Presets = effects },
            ExportPresets = exports == current.ExportPresets.Presets ? current.ExportPresets : current.ExportPresets with { Presets = exports },
            Blocks = blocks, FontFamilies = fonts, Voices = voices
        };
    }

    private static EffectLibraryImportDecision DefaultDecision(EffectLibraryImportRow row)
    {
        return row.Status == EffectLibraryImportStatus.NEW && row.ConflictGroupId is null
            ? EffectLibraryImportDecision.IMPORT : EffectLibraryImportDecision.SKIP;
    }

    private static bool SameInput(EffectLibraryImportEntry first, EffectLibraryImportEntry second)
    {
        if (first.Kind != second.Kind)
        {
            return false;
        }
        return first.Kind switch
        {
            EffectLibraryItemKind.STYLE => SameStyle(first.Style!, second.Style!) && first.FontFamilies.Length == second.FontFamilies.Length &&
                SameFonts(first.FontFamilies, second.FontFamilies),
            EffectLibraryItemKind.VOICE => SameVoice(first.Voice!, second.Voice!),
            EffectLibraryItemKind.BLOCK => SameBlock(first.Block!, second.Block!),
            EffectLibraryItemKind.EXPORT_PRESET => SameExportPreset(first.ExportPreset!, second.ExportPreset!),
            _ => SameEffect(first.Effect!, first.HasEffectName, second.Effect!, second.HasEffectName)
        };
    }

    private static bool SameVoice(SpeakerVoiceProfile first, SpeakerVoiceProfile second) => first.Speaker == second.Speaker &&
        first.Samples.OrderBy(sample => sample.Sha256, StringComparer.Ordinal).Select(sample => (sample.Sha256, sample.Origin))
            .SequenceEqual(second.Samples.OrderBy(sample => sample.Sha256, StringComparer.Ordinal).Select(sample => (sample.Sha256, sample.Origin)));

    private static bool SameBlock(EffectBlock first, EffectBlock second) =>
        EffectBlockStore.Serialize(first with { Id = second.Id }).AsSpan().SequenceEqual(EffectBlockStore.Serialize(second));

    private static bool SameExportPreset(VideoExportPreset first, VideoExportPreset second) =>
        first.Name == second.Name && first.Settings == second.Settings;

    private static bool SameStyle(SubtitleStylePreset first, SubtitleStylePreset second)
    {
        var left = SubtitleStylePresetMetadataStore.Serialize(new() { Presets = [first with { Id = second.Id }] });
        var right = SubtitleStylePresetMetadataStore.Serialize(new() { Presets = [second] });
        return left.AsSpan().SequenceEqual(right);
    }

    private static bool SameFonts(ImmutableArray<FontFamilyBundle> incoming, ImmutableArray<FontFamilyBundle> installed)
    {
        return incoming.All(family => installed.Any(other => PrivateFontFiles.SameFamily(family, other)));
    }

    private static bool SameEffect(EffectScriptPreset first, bool firstHasName, EffectScriptPreset second, bool secondHasName)
    {
        return string.Equals(first.Source, second.Source, StringComparison.Ordinal) &&
            (!firstHasName || !secondHasName || string.Equals(first.Name, second.Name, StringComparison.Ordinal));
    }

    private static EffectLibraryImportEntry StyleEntry(SubtitleStylePreset preset, IEnumerable<FontFamilyBundle> families, string sourceName)
    {
        return new() { Kind = EffectLibraryItemKind.STYLE, Style = preset, ExternalId = preset.Id, SourceName = sourceName,
            FontFamilies = families.Where(family => string.Equals(family.FamilyName, preset.Style.FontFamily, StringComparison.OrdinalIgnoreCase)).ToImmutableArray() };
    }

    private static EffectLibraryImportEntry EffectEntry(EffectScriptPreset preset, bool complete, string sourceName)
    {
        return new() { Kind = EffectLibraryItemKind.EFFECT, Effect = preset, HasEffectName = complete,
            ExternalId = complete ? preset.Id : null, DslId = EffectScriptParser.Parse(preset.Source).Id, SourceName = sourceName };
    }

    private static EffectLibraryImportEntry BlockEntry(EffectBlock block, string sourceName) => new()
    {
        Kind = EffectLibraryItemKind.BLOCK,
        Block = block,
        ExternalId = block.Id,
        SourceName = sourceName
    };

    private static EffectLibraryImportEntry ExportPresetEntry(VideoExportPreset preset, string sourceName) => new()
    {
        Kind = EffectLibraryItemKind.EXPORT_PRESET,
        ExportPreset = preset,
        ExternalId = preset.Id,
        SourceName = sourceName
    };

    private static void AddInput(List<EffectLibraryImportEntry> entries, EffectLibraryImportEntry entry, ref long bytes)
    {
        bytes = checked(bytes + (entry.Kind switch
        {
            EffectLibraryItemKind.STYLE => SubtitleStylePresetMetadataStore.Serialize(new() { Presets = [entry.Style!] }).Length,
            EffectLibraryItemKind.VOICE => entry.Voice!.Samples.Sum(sample =>
                sample.Origin is { } origin ? 384L + origin.FileName.Length * 4L : 128L) + entry.Voice.Speaker.Name.Length * 4L + entry.Voice.Models.Length * 256L + 128,
            EffectLibraryItemKind.BLOCK => EffectBlockStore.Serialize(entry.Block!).Length,
            EffectLibraryItemKind.EXPORT_PRESET => VideoExportPresetStore.Serialize(new() { Presets = [entry.ExportPreset!] }).Length,
            _ => entry.HasEffectName ? EffectScriptPresetStore.SerializePreset(entry.Effect!).Length
                : System.Text.Encoding.UTF8.GetByteCount(entry.Effect!.Source)
        }));
        if (bytes > EffectLibraryPackageStore.MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("This time, the imported content of the effect library exceeded 1 GiB.");
        }
        entries.Add(entry);
    }

    private void RequireExportPath(string path)
    {
        if (repository.IsManagedPath(path))
        {
            throw new InvalidDataException("The exported position cannot overwrite the content of the effect library managed by the application.");
        }
    }

    private static List<Exception> CleanupExport(List<string> published, string staging)
    {
        var errors = new List<Exception>();
        foreach (var path in published)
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
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            errors.Add(error);
        }
        return errors;
    }
}

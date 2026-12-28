using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Application.Tasks;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;
using AegiNext.Desktop.Startup;
using AegiNext.Export.Presets;
using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

internal sealed class EffectLibraryExportTask : AegiTask
{
    private readonly DesktopApplicationContext owner;
    private readonly ImmutableArray<SubtitleStylePreset> styles;
    private readonly ImmutableArray<EffectScriptPreset> effects;
    private readonly ImmutableArray<SpeakerVoiceProfile> voices;
    private readonly ImmutableArray<VideoExportPreset> exportPresets;
    private readonly ImmutableArray<EffectBlock> blocks;
    private readonly string destination;
    private readonly EffectLibraryExportMode mode;
    private readonly IReadOnlyList<string> paths;
    private readonly SystemFontCatalog? fontCatalog;
    private readonly ImmutableArray<FontFamilyBundle> fontFamilies;
    private readonly bool includeFonts;

    internal EffectLibraryExportTask(DesktopApplicationContext owner, ImmutableArray<SubtitleStylePreset> styles,
        ImmutableArray<EffectScriptPreset> effects, string destination, EffectLibraryExportMode mode,
        SystemFontCatalog? fontCatalog = null, bool includeFonts = true, ImmutableArray<SpeakerVoiceProfile> voices = default,
        ImmutableArray<VideoExportPreset> exportPresets = default, ImmutableArray<EffectBlock> blocks = default)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (styles.IsDefault || effects.IsDefault || !Enum.IsDefined(mode))
        {
            throw new ArgumentException("The export selection or format is invalid.");
        }
        this.owner = owner;
        this.styles = styles;
        this.effects = effects;
        this.voices = voices.IsDefault ? [] : voices;
        this.exportPresets = exportPresets.IsDefault ? [] : exportPresets;
        this.blocks = blocks.IsDefault ? [] : blocks;
        this.destination = Path.GetFullPath(destination);
        this.mode = mode;
        this.includeFonts = includeFonts;
        this.fontCatalog = includeFonts && !styles.IsEmpty ? fontCatalog ?? owner.Fonts.Catalog : null;
        fontFamilies = includeFonts && !styles.IsEmpty ? this.fontCatalog?.ApplicationFonts ?? owner.EffectLibrary.Snapshot.FontFamilies : [];
        var count = styles.Length + effects.Length + this.voices.Length + this.exportPresets.Length + this.blocks.Length;
        var onlyScripts = !effects.IsEmpty && count == effects.Length;
        paths = mode switch
        {
            EffectLibraryExportMode.INDEPENDENT_FILES => owner.EffectLibraryTransfer.GetIndependentDestinations(styles,
                effects, this.destination, voices: this.voices, exportPresets: this.exportPresets, blocks: this.blocks),
            EffectLibraryExportMode.SCRIPT_SOURCE_FILES when onlyScripts => PresetBatchExporter.GetEffectDestinations(effects, this.destination),
            EffectLibraryExportMode.PACKAGE => [this.destination],
            EffectLibraryExportMode.SINGLE_FILE when count == 1 => [this.destination],
            EffectLibraryExportMode.SCRIPT_SOURCE when onlyScripts && count == 1 => [this.destination],
            _ => throw new ArgumentException("This export format is not applicable to the current selection.", nameof(mode))
        };
    }

    public override string Name => "Tasks.ExportEffectLibrary";
    public override IReadOnlyCollection<AegiTaskResource> Resources =>
        [.. paths.Select(AegiTaskResource.DeferredStoragePath)];

    protected override Task ExecuteAsync(AegiTaskExecutionContext context)
    {
        foreach (var path in paths)
        {
            owner.LibraryPaths.RequireExternalExportPath(path);
        }
        if (mode is not (EffectLibraryExportMode.SCRIPT_SOURCE or EffectLibraryExportMode.SCRIPT_SOURCE_FILES) &&
            owner.EffectLibraryLoadError is { } error)
        {
            throw new InvalidOperationException("Load the entire library before exporting resources.", error);
        }
        context.ReportProgress(new(Name));
        var token = context.CancellationToken;
        Action beforeCommit = () => context.EnterCommit();
        return Task.Run(() =>
        {
            var capturedFonts = !includeFonts || styles.IsEmpty ? SystemFontCatalog.Empty : fontCatalog ?? new SystemFontCatalog(fontFamilies);
            var transfer = new EffectLibraryTransferService(owner.EffectLibrary, new FontFamilySource(() => capturedFonts),
                new FontFamilyValidator(), capturedFonts.ApplicationFonts);
            return mode switch
            {
                EffectLibraryExportMode.PACKAGE => transfer.ExportPackageAsync(styles, effects, destination, beforeCommit,
                    token, includeFonts: includeFonts, voices: voices, exportPresets: exportPresets, blocks: blocks),
                EffectLibraryExportMode.INDEPENDENT_FILES => transfer.ExportIndependentAsync(styles, effects, destination,
                    beforeCommit, token, includeFonts: includeFonts, voices: voices, exportPresets: exportPresets, blocks: blocks),
                EffectLibraryExportMode.SCRIPT_SOURCE_FILES => PresetBatchExporter.ExportEffectsAsync(effects, destination, beforeCommit, token),
                EffectLibraryExportMode.SCRIPT_SOURCE => transfer.ExportEffectSourceAsync(effects.Single(), destination, beforeCommit, token),
                EffectLibraryExportMode.SINGLE_FILE when !styles.IsEmpty => transfer.ExportStyleAsync(styles.Single(), destination, beforeCommit, token, includeFonts: includeFonts),
                EffectLibraryExportMode.SINGLE_FILE when !voices.IsEmpty => transfer.ExportVoiceAsync(voices.Single(), destination, beforeCommit, token),
                EffectLibraryExportMode.SINGLE_FILE when !exportPresets.IsEmpty => transfer.ExportPresetAsync(exportPresets.Single(), destination, beforeCommit, token),
                EffectLibraryExportMode.SINGLE_FILE when !blocks.IsEmpty => transfer.ExportBlockAsync(blocks.Single(), destination, beforeCommit, token),
                EffectLibraryExportMode.SINGLE_FILE => transfer.ExportEffectAsync(effects.Single(), destination, beforeCommit, token),
                _ => throw new InvalidOperationException("The export format is invalid.")
            };
        }, token);
    }
}

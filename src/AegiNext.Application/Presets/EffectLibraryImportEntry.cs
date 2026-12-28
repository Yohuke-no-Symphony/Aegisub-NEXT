using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.Speakers;
using AegiNext.Export.Presets;
using AegiNext.SubtitleFormats;

namespace AegiNext.Application.Presets;

internal sealed record EffectLibraryImportEntry
{
    internal ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    internal ImmutableArray<SubtitleFormatDiagnostic> Diagnostics { get; init; } = [];
    internal EffectLibraryItemKind Kind { get; init; }
    internal SubtitleStylePreset? Style { get; init; }
    internal EffectBlock? Block { get; init; }
    internal EffectScriptPreset? Effect { get; init; }
    internal SpeakerVoiceProfile? Voice { get; init; }
    internal VideoExportPreset? ExportPreset { get; init; }
    internal bool HasVoiceModelConflict { get; init; }
    internal bool HasEffectName { get; init; }
    internal Guid? ExternalId { get; init; }
    internal string? DslId { get; init; }
    internal string SourceName { get; init; } = string.Empty;
    internal string Name => Style?.Name ?? Effect?.Name ?? Block?.Name ?? ExportPreset?.Name ?? Voice!.Speaker.Name;
}

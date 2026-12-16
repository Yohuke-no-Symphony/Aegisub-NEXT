using System.Collections.Immutable;
using AegiNext.SubtitleFormats;

namespace AegiNext.Application.Presets;

/// <summary>Commit the rows displayed in the preview and the allowed decisions at once; the row numbers also represent the keys for which selections are committed.</summary>
public sealed record EffectLibraryImportRow
{
    public int Index { get; init; }
    public EffectLibraryItemKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string SourceName { get; init; } = string.Empty;
    public EffectLibraryImportStatus Status { get; init; }
    public bool CanImport { get; init; }
    public bool CanMergeProfile { get; init; }
    public bool CanImportAsNewVersion { get; init; }
    public bool IsVoiceMerge { get; init; }
    public int VoiceSampleCount { get; init; }
    public int VoiceModelCount { get; init; }
    public int? ConflictingModelVersion { get; init; }
    public bool CanReplace { get; init; }
    public bool IncludesFonts { get; init; }
    public Guid? TargetId { get; init; }
    public string? DslId { get; init; }
    public string? PreviousDslId { get; init; }
    public bool DslIdChanges => PreviousDslId is not null && !string.Equals(PreviousDslId, DslId, StringComparison.Ordinal);
    public int? ConflictGroupId { get; init; }
    public EffectLibraryImportConflictReason ConflictReason { get; init; }
    public ImmutableArray<string> ConflictingNames { get; init; } = [];
    public ImmutableArray<SubtitleFormatDiagnostic> Diagnostics { get; init; } = [];
}

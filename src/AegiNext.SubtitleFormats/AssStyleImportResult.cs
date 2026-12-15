using System.Collections.Immutable;

namespace AegiNext.SubtitleFormats;

/// <summary>All ASS styles and script-level diagnostics, extracted in the order of the source files, are included.</summary>
public sealed record AssStyleImportResult(ImmutableArray<AssImportedStyle> Styles,
    ImmutableArray<SubtitleFormatDiagnostic> Diagnostics);

using System.Collections.Immutable;

namespace AegiNext.SubtitleFormats;

/// <summary>Loss of formatting during export and the complete text that can be exported.</summary>
public sealed record SubtitleFormatWriteResult(string Text, ImmutableArray<SubtitleFormatDiagnostic> Diagnostics);

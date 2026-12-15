using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>Named ASS style converted to the source reference resolution, along with the conversion losses indicated in the source lines.</summary>
public sealed record AssImportedStyle(string Name, SubtitleStyle Style,
    ImmutableArray<SubtitleFormatDiagnostic> Diagnostics);

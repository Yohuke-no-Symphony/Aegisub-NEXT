using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>
/// Holds the complete range overrides for new text. Each null state inherits from the source grapheme,
/// while an empty override clears the range style for that state.
/// </summary>
public sealed record SubtitleInsertionStyle(SubtitleInlineStyleOverride? Body = null,
    KaraokeVisualStyleOverride? Active = null, KaraokeVisualStyleOverride? Inactive = null);

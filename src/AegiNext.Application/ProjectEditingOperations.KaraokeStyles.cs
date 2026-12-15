using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Merge the activation visual coverage of complete grapheme regions. No timing is created, nor are timing groups split.</summary>
    public static ProjectDocument ApplySubtitleKaraokeStyleRange(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, KaraokeVisualStyleEdit edit)
    {
        return ApplySubtitleKaraokeStyleRange(document, subtitleId, utf16Start, utf16Length,
            KaraokeVisualState.ACTIVE, edit);
    }

    /// <summary>Combining the visual coverage of fully graphemic selection states, styles can be saved even when timing is not enabled and text is disabled.</summary>
    public static ProjectDocument ApplySubtitleKaraokeStyleRange(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, KaraokeVisualState state, KaraokeVisualStyleEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        return EditKaraokeStyleRange(document, subtitleId, utf16Start, utf16Length, state, edit);
    }

    /// <summary>Clear the activation overlay of the selected area, and re inherit the highlight of the entire sentence as well as the default filling of the original clip.</summary>
    public static ProjectDocument ClearSubtitleKaraokeStyleRange(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length)
    {
        return ClearSubtitleKaraokeStyleRange(document, subtitleId, utf16Start, utf16Length, KaraokeVisualState.ACTIVE);
    }

    /// <summary>Clear the range that is specified in the selection range. Keep the other states and all timing data intact.</summary>
    public static ProjectDocument ClearSubtitleKaraokeStyleRange(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, KaraokeVisualState state)
    {
        return EditKaraokeStyleRange(document, subtitleId, utf16Start, utf16Length, state, null);
    }

    private static ProjectDocument EditKaraokeStyleRange(ProjectDocument document, Guid subtitleId,
        int start, int length, KaraokeVisualState state, KaraokeVisualStyleEdit? edit)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = SubtitleKaraokeStyleEditing.Edit(document.Subtitles[index], start, length, state, edit);
        return WithSubtitleContent(document, index, line);
    }
}

using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Replace grapheme-safe text ranges, while migrating local styles and local text times. Keep the subtitle and layer times intact.</summary>
    public static ProjectDocument ReplaceSubtitleTextRange(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, string replacement)
    {
        return ReplaceSubtitleTextRange(document, subtitleId, utf16Start, utf16Length, replacement, null);
    }

    /// <summary>Applies insertion styles only to complete new graphemes typed at a collapsed selection.</summary>
    public static ProjectDocument ReplaceSubtitleTextRange(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, string replacement, SubtitleInsertionStyle? insertionStyle)
    {
        ProjectValidator.Validate(document);
        var next = BuildSubtitleTextReplacement(document, subtitleId, utf16Start, utf16Length, replacement, insertionStyle);
        return ReferenceEquals(document, next) ? document : Verified(next);
    }

    /// <summary>Projects a text edit onto a single subtitle for preview, including range styles, timing and animation ranges.</summary>
    public static SubtitleLine ReplaceSubtitleTextRange(SubtitleLine line, int utf16Start, int utf16Length,
        string replacement, SubtitleInsertionStyle? insertionStyle = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        return SubtitleContentEditing.ReplaceText(line, utf16Start, utf16Length, replacement, insertionStyle);
    }

    // Both callers start with a validated snapshot and verify the resulting document before exposing it.
    internal static ProjectDocument BuildSubtitleTextReplacement(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, string replacement, SubtitleInsertionStyle? insertionStyle = null)
    {
        var index = SubtitleIndex(document, subtitleId);
        return BuildSubtitleContentChange(document, index,
            ReplaceSubtitleTextRange(document.Subtitles[index], utf16Start, utf16Length, replacement, insertionStyle));
    }

    /// <summary>The explicitly defined style fields will be merged into the selection area. No other fields, text times, or layers need to be modified.</summary>
    public static ProjectDocument ApplySubtitleInlineStyle(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, SubtitleInlineStyleOverride style)
    {
        ArgumentNullException.ThrowIfNull(style);
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        return WithSubtitleContent(document, index,
            SubtitleContentEditing.ApplyInlineStyle(document.Subtitles[index], utf16Start, utf16Length, style));
    }

    /// <summary>Clear the local overrides of the selected area, so that the text will revert to the same style as the rest of the line. This will preserve the text's original appearance.</summary>
    public static ProjectDocument ClearSubtitleInlineStyle(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        return WithSubtitleContent(document, index,
            SubtitleContentEditing.ApplyInlineStyle(document.Subtitles[index], utf16Start, utf16Length, null));
    }

    /// <summary>Replace the entire row of styles and clear any local overrides; retain the Karaoke ID, time, and highlight settings.</summary>
    public static ProjectDocument ApplySubtitleStyle(ProjectDocument document, Guid subtitleId, SubtitleStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        return line.Style == style && line.InlineSpans.IsEmpty ? document : Verified(
            SubtitleStyleReplacement.Apply(document, new HashSet<Guid> { subtitleId }, style));
    }

    /// <summary>Modify the basic subtitle styles and adjust the size units of existing styles. Keep local overrides and word-by-word timing enabled.</summary>
    public static ProjectDocument EditSubtitleStyle(ProjectDocument document, Guid subtitleId, SubtitleStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        ProjectValidator.Validate(document);
        var line = document.Subtitles[SubtitleIndex(document, subtitleId)];
        return line.Style == style ? document : Verified(
            SubtitleStyleReplacement.Apply(document, new HashSet<Guid> { subtitleId }, style, clearInlineSpans: false));
    }

    /// <summary>Precisely adjust the duration of each clip and extend the duration of subsequent clips; allow the subtitles to extend beyond the visible range, while keeping the subtitles and layers intact.</summary>
    public static ProjectDocument SetKaraokeClipDuration(ProjectDocument document, Guid subtitleId, Guid clipId, MediaTime duration)
    {
        ProjectValidator.Validate(document);
        if (duration <= MediaTime.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "The karaoke clip must have a valid duration.");
        }
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        var clipIndex = KaraokeClipIndex(line, clipId);
        var clip = line.Karaoke[clipIndex];
        return WithSubtitleContent(document, index, line with
        {
            Karaoke = KaraokeTimingEditing.SetRange(line.Karaoke, clipId, clip.Start, clip.Start + duration, true)
        });
    }

    private static ProjectDocument WithSubtitleContent(ProjectDocument document, int index, SubtitleLine line)
    {
        var next = BuildSubtitleContentChange(document, index, line);
        return ReferenceEquals(document, next) ? document : Verified(next);
    }

    private static ProjectDocument BuildSubtitleContentChange(ProjectDocument document, int index, SubtitleLine line)
    {
        return line == document.Subtitles[index] ? document : document with
        {
            Subtitles = document.Subtitles.SetItem(index, line),
            Layers = MapTrackLayers(document.Layers, layer => layer.SubtitleId == line.Id
                ? PruneEffectInstanceTargets(SubtitleAnimationRangeEditing.PruneTargets(layer, line), line) : layer)
        };
    }
}

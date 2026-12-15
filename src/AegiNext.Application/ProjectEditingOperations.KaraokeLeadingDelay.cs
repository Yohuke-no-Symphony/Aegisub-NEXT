using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Translate the entire text into subtitle format. Keep the space before each word, as well as the duration of each character, gaps, styles, and the boundaries of the subtitle layers.</summary>
    public static ProjectDocument SetKaraokeLeadingDelay(ProjectDocument document, Guid subtitleId,
        MediaTime delay, MediaTime animationOffset)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        if (line.Karaoke.IsEmpty)
        {
            return document;
        }
        var change = animationOffset + delay - line.Karaoke.Min(clip => clip.Start);
        if (change == MediaTime.Zero)
        {
            return document;
        }
        var clips = line.Karaoke.Select(clip => clip with
        {
            Start = clip.Start + change,
            End = clip.End + change
        }).ToImmutableArray();
        if (clips.Any(clip => clip.Start < MediaTime.Zero))
        {
            throw new ArgumentOutOfRangeException(nameof(delay), "The word time cannot be earlier than the content's time origin.");
        }
        return Verified(document with { Subtitles = document.Subtitles.SetItem(index, line with { Karaoke = clips }) });
    }
}

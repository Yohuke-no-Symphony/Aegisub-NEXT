using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Create or update stable text animation tracks, allowing explicit adjustment of overlay order while preserving existing animation tracks.</summary>
    public static ProjectDocument SetSubtitleAnimationRange(ProjectDocument document, Guid subtitleId,
        SubtitleAnimationRange range, int? index = null)
    {
        ArgumentNullException.ThrowIfNull(range);
        ProjectValidator.Validate(document);
        var lineIndex = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[lineIndex];
        SubtitleTextEditMap.ValidateRange(line.Text, new(line.Text), range.Utf16Start, range.Utf16Length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(range.Utf16Length);
        var previousIndex = AnimationRangeIndex(line, range.Id, false);
        var ranges = line.AnimationRanges;
        if (previousIndex >= 0)
        {
            ranges = ranges.SetItem(previousIndex, range);
            if (index is { } destination)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(destination);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(destination, ranges.Length);
                ranges = ranges.RemoveAt(previousIndex).Insert(destination, range);
            }
        }
        else
        {
            var destination = index ?? ranges.Length;
            ArgumentOutOfRangeException.ThrowIfNegative(destination);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(destination, ranges.Length);
            ranges = ranges.Insert(destination, range);
        }

        return ranges.SequenceEqual(line.AnimationRanges) ? document :
            WithSubtitleContent(document, lineIndex, line with { AnimationRanges = ranges });
    }

    /// <summary>Delete the text animation range of the atom and all states and properties that reference it from the track.</summary>
    public static ProjectDocument RemoveSubtitleAnimationRange(ProjectDocument document, Guid subtitleId, Guid rangeId)
    {
        ProjectValidator.Validate(document);
        var lineIndex = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[lineIndex];
        var index = AnimationRangeIndex(line, rangeId);
        return WithSubtitleContent(document, lineIndex, line with
        {
            AnimationRanges = SubtitleAnimationRangeEditing.PruneOrphanedOrigins(line.AnimationRanges.RemoveAt(index))
        });
    }

    /// <summary>Modify the order of track coverage for text animations, retaining range identity, static transforms, and tracks.</summary>
    public static ProjectDocument MoveSubtitleAnimationRange(ProjectDocument document, Guid subtitleId, Guid rangeId, int index)
    {
        ProjectValidator.Validate(document);
        var lineIndex = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[lineIndex];
        var previousIndex = AnimationRangeIndex(line, rangeId);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, line.AnimationRanges.Length);
        return previousIndex == index ? document : WithSubtitleContent(document, lineIndex, line with
        {
            AnimationRanges = line.AnimationRanges.RemoveAt(previousIndex).Insert(index, line.AnimationRanges[previousIndex])
        });
    }

    private static int AnimationRangeIndex(SubtitleLine line, Guid rangeId, bool required = true)
    {
        for (var index = 0; index < line.AnimationRanges.Length; index++)
        {
            if (line.AnimationRanges[index].Id == rangeId)
            {
                return index;
            }
        }

        return required ? throw new KeyNotFoundException("The text animation range does not exist.") : -1;
    }
}

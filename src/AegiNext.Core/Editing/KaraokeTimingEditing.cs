using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Editing;

/// <summary>Edit the timing group based on precise content timing, ensuring a two-way connection with the text position while maintaining existing gaps and overlaps.</summary>
public static class KaraokeTimingEditing
{
    /// <summary>Set the target start and end times. During the synchronization process, the front group moves along with the starting point, while the rear group moves along with the ending point. Illegal results are rejected, and no changes are made to the original arrays.</summary>
    public static ImmutableArray<KaraokeSegment> SetRange(ImmutableArray<KaraokeSegment> clips, Guid clipId,
        MediaTime start, MediaTime end, bool linked = false)
    {
        if (clips.IsDefault)
        {
            throw new ArgumentException("The timing group array must be initialized.", nameof(clips));
        }
        ValidateRange(start, end);
        var targetIndex = -1;
        for (var index = 0; index < clips.Length; index++)
        {
            if (clips[index].Id == clipId)
            {
                targetIndex = index;
                break;
            }
        }
        if (targetIndex < 0)
        {
            throw new KeyNotFoundException("The karaoke timing group does not exist.");
        }
        var target = clips[targetIndex];
        if (target.Start == start && target.End == end)
        {
            return clips;
        }
        var edited = clips.ToBuilder();
        edited[targetIndex] = target with { Start = start, End = end };
        if (!linked)
        {
            return edited.ToImmutable();
        }
        var startChange = start - target.Start;
        var endChange = end - target.End;
        for (var index = 0; index < clips.Length; index++)
        {
            if (index == targetIndex)
            {
                continue;
            }
            var clip = clips[index];
            var change = clip.Utf16Start < target.Utf16Start ? startChange : endChange;
            if (change == MediaTime.Zero)
            {
                continue;
            }
            var shiftedStart = clip.Start + change;
            var shiftedEnd = clip.End + change;
            ValidateRange(shiftedStart, shiftedEnd);
            edited[index] = clip with { Start = shiftedStart, End = shiftedEnd };
        }
        return edited.ToImmutable();
    }

    private static void ValidateRange(MediaTime start, MediaTime end)
    {
        if (start < MediaTime.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The timing group cannot be set earlier than the content's time origin.");
        }
        if (end <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(end), "The timing group must have a positive duration.");
        }
    }
}

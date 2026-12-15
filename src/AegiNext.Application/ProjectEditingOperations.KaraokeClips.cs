using System.Globalization;
using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Split the selected timing group into clear grapheme boundaries, while keeping the appearance of other groups unchanged.</summary>
    public static ProjectDocument SplitKaraokeClip(ProjectDocument document, Guid subtitleId, Guid clipId,
        int utf16Offset, MediaTime? splitTime = null)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        var clipIndex = KaraokeClipIndex(line, clipId);
        var clip = line.Karaoke[clipIndex];
        var boundaries = ClipBoundaries(line, clip);
        var splitIndex = Array.IndexOf(boundaries, utf16Offset);
        if (splitIndex <= 0 || splitIndex >= boundaries.Length - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(utf16Offset), "The split must be at the boundaries of complete graphemes within the clip.");
        }
        var time = splitTime ?? KaraokeTimingMath.Interpolate(clip.Start, clip.End, splitIndex, boundaries.Length - 1);
        if (time <= clip.Start || time >= clip.End)
        {
            throw new ArgumentOutOfRangeException(nameof(splitTime), "The split moment must be within the clip time.");
        }
        var left = clip with { Utf16Length = utf16Offset - clip.Utf16Start, End = time };
        var right = clip with
        {
            Id = Guid.NewGuid(), Utf16Start = utf16Offset,
            Utf16Length = clip.Utf16Start + clip.Utf16Length - utf16Offset, Start = time
        };
        return WithSubtitleContent(document, index, line with
        {
            Karaoke = line.Karaoke.SetItem(clipIndex, left).Insert(clipIndex + 1, right)
        });
    }

    /// <summary>Only the selected timing groups are divided precisely into complete grapheme units, with the first character retaining its original identity.</summary>
    public static ProjectDocument SplitKaraokeClipIntoGraphemes(ProjectDocument document, Guid subtitleId, Guid clipId)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        var clipIndex = KaraokeClipIndex(line, clipId);
        var clip = line.Karaoke[clipIndex];
        var boundaries = ClipBoundaries(line, clip);
        var count = boundaries.Length - 1;
        if (count == 1)
        {
            return document;
        }
        var ids = line.Karaoke.Concat(line.InactiveKaraoke).Select(value => value.Id).ToHashSet();
        var clips = line.Karaoke.ToBuilder();
        clips.RemoveAt(clipIndex);
        for (var glyph = 0; glyph < count; glyph++)
        {
            var id = clip.Id;
            if (glyph > 0)
            {
                do
                {
                    id = Guid.NewGuid();
                }
                while (!ids.Add(id));
            }
            clips.Insert(clipIndex + glyph, clip with
            {
                Id = id, Utf16Start = boundaries[glyph], Utf16Length = boundaries[glyph + 1] - boundaries[glyph],
                Start = KaraokeTimingMath.Interpolate(clip.Start, clip.End, glyph, count),
                End = KaraokeTimingMath.Interpolate(clip.Start, clip.End, glyph + 1, count)
            });
        }
        return WithSubtitleContent(document, index, line with { Karaoke = clips.ToImmutable() });
    }

    /// <summary>Merge timing groups whose text ranges are adjacent to each other and share the same pattern. The appearance of individual text ranges remains intact.</summary>
    public static ProjectDocument MergeKaraokeClips(ProjectDocument document, Guid subtitleId, Guid firstId, Guid secondId)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        var firstIndex = KaraokeClipIndex(line, firstId);
        var secondIndex = KaraokeClipIndex(line, secondId);
        var first = line.Karaoke[firstIndex];
        var second = line.Karaoke[secondIndex];
        if (secondIndex != firstIndex + 1 || first.Utf16Start + first.Utf16Length != second.Utf16Start || first.End != second.Start)
        {
            throw new InvalidOperationException("Only clips that are closely adjacent both in content and time can be merged. Waiting areas or overlapping times must be retained.");
        }
        if (first.HighlightKind != second.HighlightKind)
        {
            throw new InvalidOperationException("Timed groups with different highlight modes cannot be merged. Please unify the modes first.");
        }
        if (line.KaraokeStyle is null && first.HighlightColor != second.HighlightColor)
        {
            var span = new SubtitleKaraokeStyleSpan(second.Utf16Start, second.Utf16Length,
                new() { Fill = second.HighlightColor });
            line = line with { KaraokeStyleSpans = SubtitleKaraokeStyleEditing.PreserveDefaultFill(line.KaraokeStyleSpans, span) };
        }
        return WithSubtitleContent(document, index, line with
        {
            Karaoke = line.Karaoke.SetItem(firstIndex, first with
            {
                Utf16Length = first.Utf16Length + second.Utf16Length, End = second.End
            }).RemoveAt(secondIndex)
        });
    }

    /// <summary>Set the precise start and end times for the timer group; it can be linked bidirectionally according to the text order, while maintaining the visible range of the subtitle.</summary>
    public static ProjectDocument SetKaraokeClipRange(ProjectDocument document, Guid subtitleId, Guid clipId,
        MediaTime start, MediaTime end, bool linked = false)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        return WithSubtitleContent(document, index, line with
        {
            Karaoke = KaraokeTimingEditing.SetRange(line.Karaoke, clipId, start, end, linked)
        });
    }

    /// <summary>A native timing group is created only for the selected text without a timer. The start and end times are specified by the user.</summary>
    public static ProjectDocument CreateKaraokeClip(ProjectDocument document, Guid subtitleId,
        int utf16Start, int utf16Length, MediaTime start, MediaTime end,
        KaraokeHighlightKind highlightKind = KaraokeHighlightKind.SWEEP)
    {
        ProjectValidator.Validate(document);
        ValidateKaraokeRange(start, end);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        SubtitleTextEditMap.ValidateRange(line.Text, SubtitleTextEditMap.Boundaries(line.Text), utf16Start, utf16Length);
        if (utf16Length == 0 || !Enum.IsDefined(highlightKind))
        {
            throw new ArgumentOutOfRangeException(nameof(utf16Length), "Please select the full text and use a valid highlight mode.");
        }
        if (line.Karaoke.Concat(line.InactiveKaraoke).Any(clip => clip.Utf16Start < utf16Start + utf16Length &&
            clip.Utf16Start + clip.Utf16Length > utf16Start))
        {
            throw new InvalidOperationException("The polling areas have already been timed. Please edit or restore the existing timing groups.");
        }
        var created = new KaraokeSegment(utf16Start, utf16Length, start, end,
            KaraokeVisualStyleResolver.DefaultHighlightColor) { HighlightKind = highlightKind };
        return WithSubtitleContent(document, index, line with
        {
            Karaoke = line.Karaoke.Add(created).OrderBy(clip => clip.Utf16Start).ToImmutableArray()
        });
    }

    private static void ValidateKaraokeRange(MediaTime start, MediaTime end)
    {
        if (start < MediaTime.Zero || end <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The timing group must have a non-negative start time and a positive duration.");
        }
    }

    private static int KaraokeClipIndex(SubtitleLine line, Guid id)
    {
        for (var index = 0; index < line.Karaoke.Length; index++)
        {
            if (line.Karaoke[index].Id == id)
            {
                return index;
            }
        }
        throw new KeyNotFoundException("There are no clips related to karaoke.");
    }

    private static int[] ClipBoundaries(SubtitleLine line, KaraokeSegment clip)
    {
        return StringInfo.ParseCombiningCharacters(line.Text).Append(line.Text.Length)
            .Where(offset => offset >= clip.Utf16Start && offset <= clip.Utf16Start + clip.Utf16Length).ToArray();
    }
}

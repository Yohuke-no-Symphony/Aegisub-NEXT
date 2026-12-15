using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Switch between highlighting individual graphemes. When disabled, the entire clip is saved. When enabled, the data that has been saved is restored first. It generates graphemes only when it is enabled for the first time.</summary>
    public static ProjectDocument SetSubtitleKaraokeEnabled(ProjectDocument document, Guid subtitleId, bool enabled)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        if (!enabled)
        {
            return line.Karaoke.IsEmpty ? document : WithSubtitleContent(document, index, line with
            {
                Karaoke = [],
                InactiveKaraoke = line.Karaoke.AddRange(line.InactiveKaraoke).OrderBy(clip => clip.Utf16Start).ToImmutableArray()
            });
        }
        if (!line.InactiveKaraoke.IsEmpty)
        {
            return WithSubtitleContent(document, index, line with
            {
                Karaoke = line.Karaoke.AddRange(line.InactiveKaraoke).OrderBy(clip => clip.Utf16Start).ToImmutableArray(),
                InactiveKaraoke = []
            });
        }
        if (!line.Karaoke.IsEmpty || line.Text.Length == 0)
        {
            return document;
        }

        return GenerateSubtitleKaraokeClips(document, subtitleId);
    }

    /// <summary>By specifying the total duration of each sentence, precise timing can be calculated for each word. All the timing groups related to that sentence can be replaced with these calculations. Independent visual ranges remain intact.</summary>
    public static ProjectDocument GenerateSubtitleKaraokeClips(ProjectDocument document, Guid subtitleId)
    {
        ProjectValidator.Validate(document);
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        if (line.Text.Length == 0)
        {
            return document;
        }
        var boundaries = StringInfo.ParseCombiningCharacters(line.Text).Append(line.Text.Length).ToArray();
        var count = boundaries.Length - 1;
        var offset = SubtitleLayer(document.Layers, subtitleId).AnimationOffset;
        var duration = line.End - line.Start;
        var clips = ImmutableArray.CreateBuilder<KaraokeSegment>(count);
        for (var cursor = 0; cursor < count; cursor++)
        {
            var start = KaraokeTimingMath.Interpolate(offset, offset + duration, cursor, count);
            var end = KaraokeTimingMath.Interpolate(offset, offset + duration, cursor + 1, count);
            if (end <= MediaTime.Zero)
            {
                continue;
            }
            clips.Add(new(boundaries[cursor], boundaries[cursor + 1] - boundaries[cursor],
                start < MediaTime.Zero ? MediaTime.Zero : start, end, KaraokeVisualStyleResolver.DefaultHighlightColor));
        }
        return WithSubtitleContent(document, index, line with { Karaoke = clips.ToImmutable(), InactiveKaraoke = [] });
    }
}

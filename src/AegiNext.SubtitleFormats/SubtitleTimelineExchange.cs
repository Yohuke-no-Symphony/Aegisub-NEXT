using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.SubtitleFormats;

/// <summary>Translate the subtitle within the absolute interval between the external playback time and the existing project time, without changing the relative clock of the content.</summary>
public static class SubtitleTimelineExchange
{
    /// <summary>Unbound media uses an identity mapping; bound but not confirmed for playback origin returns unknown.</summary>
    public static MediaTimelineMapping? GetMapping(ProjectMediaBinding? binding)
    {
        if (binding is null)
        {
            return default(MediaTimelineMapping);
        }
        return binding.PlaybackOrigin is { } origin ? new(binding.MediaOrigin - origin) : null;
    }

    /// <summary>Adjust the absolute start and end times of the external subtitles. Keep the identification, style, and relative timing of the Karaoke.</summary>
    public static ImmutableArray<SubtitleLine> ToProjectTime(IEnumerable<SubtitleLine> lines, MediaTimelineMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Select(line => line with
        {
            Start = mapping.ToProjectTime(line.Start), End = mapping.ToProjectTime(line.End)
        }).ToImmutableArray();
    }

    /// <summary>Simultaneously move the absolute position of ASS lines and native clips, without modifying masks, tracks, or content offsets.</summary>
    public static AssImportResult ToProjectTime(AssImportResult imported, MediaTimelineMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(imported);
        if (!imported.Clips.IsEmpty && (imported.Clips.Length != imported.Lines.Length ||
            !imported.Clips.Select(clip => clip.Line).SequenceEqual(imported.Lines)))
        {
            throw new InvalidDataException("Imported ASS clip and subtitle identities do not match.");
        }
        var lines = ToProjectTime(imported.Lines, mapping);
        return imported with
        {
            Lines = lines,
            Clips = imported.Clips.Select((clip, index) => clip with { Line = lines[index] }).ToImmutableArray(),
            Layers = imported.Layers.Select(layer => layer with
            {
                Start = mapping.ToProjectTime(layer.Start), End = mapping.ToProjectTime(layer.End)
            }).ToImmutableArray()
        };
    }
}

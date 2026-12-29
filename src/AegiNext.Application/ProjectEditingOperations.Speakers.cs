using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Introduce speakers based on stable identities; existing projects retain local names and color snapshots.</summary>
    public static ImmutableArray<ProjectSpeaker> ImportSpeakers(ImmutableArray<ProjectSpeaker> existing, IEnumerable<ProjectSpeaker> incoming)
    {
        var ids = existing.Select(speaker => speaker.Id).ToHashSet();
        return existing.AddRange(incoming.Where(speaker => ids.Add(speaker.Id)));
    }

    /// <summary>Review the generated subtitle, retaining the time and unaffected grapheme styles that were edited in the project.</summary>
    public static ProjectDocument ReviewSpeakerSubtitle(ProjectDocument document, Guid subtitleId, ProjectSpeaker speaker, string? text = null)
    {
        var index = SubtitleIndex(document, subtitleId);
        var line = document.Subtitles[index];
        if (text is not null && line.Text != text)
        {
            var change = SubtitleTextEditMap.Between(line.Text, text);
            line = SubtitleContentEditing.ReplaceText(line, change.OriginalStart, change.OriginalEnd - change.OriginalStart,
                text[change.OriginalStart..change.OriginalNewEnd]);
        }
        var source = SubtitleLayer(document.Layers, subtitleId);
        var result = document;
        if (line.SpeakerId != speaker.Id || line != document.Subtitles[index])
        {
            result = WithSubtitleContent(document with { Speakers = ImportSpeakers(document.Speakers, [speaker]) }, index,
                line with { SpeakerId = speaker.Id });
        }
        if (result.Tracks.Any(track => track.Id == source.TrackId && track.SpeakerId == speaker.Id))
        {
            return result;
        }

        // Reuse the project role (which can have a local name) and move the existing clip intact.
        var clips = new ProjectClipIndex(result);
        var destination = result.Tracks.FirstOrDefault(track => track.SpeakerId == speaker.Id &&
            !clips.GetTrackClips(track.Id).Any(clip => clip.Start < line.End && line.Start < clip.End));
        if (destination is null)
        {
            destination = NewSpeakerTrack(result.Speakers.Single(role => role.Id == speaker.Id),
                result.Tracks.Select(track => track.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
            result = AddTrack(result, destination);
        }
        return MoveSubtitleToTrack(result, subtitleId, destination.Id);
    }

    /// <summary>Write the new lines into the subtitle track corresponding to the character. Any time conflicts between the same character on different tracks will be allocated to another track for that character.</summary>
    public static ProjectDocument AddSpeakerSubtitles(ProjectDocument document, IEnumerable<ProjectSpeaker> profiles, IReadOnlyList<SubtitleLine> subtitles)
    {
        var speakers = ImportSpeakers(document.Speakers, profiles);
        var result = document with { Speakers = speakers };
        var known = document.Subtitles.Select(line => line.Id).ToHashSet();
        var occupied = document.Layers.GroupBy(layer => layer.TrackId)
            .ToDictionary(group => group.Key, group => group.OrderBy(layer => layer.Start).ToArray());
        var names = document.Tracks.Select(track => track.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in subtitles.Where(line => known.Add(line.Id)).GroupBy(line => line.SpeakerId))
        {
            var speaker = speakers.FirstOrDefault(item => item.Id == group.Key)
                ?? throw new InvalidDataException("A subtitle has no registered project speaker.");
            var lanes = result.Tracks.Where(track => track.SpeakerId == speaker.Id).ToList();
            var batches = new Dictionary<Guid, List<SubtitleLine>>();
            foreach (var line in group.OrderBy(line => line.Start).ThenBy(line => line.End))
            {
                var track = lanes.FirstOrDefault(lane =>
                    (!batches.TryGetValue(lane.Id, out var batch) || batch[^1].End <= line.Start) &&
                    !CollidesWithSource(occupied.GetValueOrDefault(lane.Id), line));
                if (track is null)
                {
                    track = NewSpeakerTrack(speaker, names);
                    result = AddTrack(result, track);
                    lanes.Add(track);
                }
                if (!batches.TryGetValue(track.Id, out var lines))
                {
                    lines = [];
                    batches.Add(track.Id, lines);
                }
                lines.Add(line);
            }
            foreach (var (trackId, lines) in batches)
            {
                result = CreateSubtitleClips(result, lines, trackId);
            }
        }
        return result;
    }

    private static ProjectTrack NewSpeakerTrack(ProjectSpeaker speaker, HashSet<string> names)
    {
        var name = speaker.Name;
        for (var number = 2; !names.Add(name); number++)
        {
            var suffix = $" ({number})";
            var length = Math.Min(speaker.Name.Length, 128 - suffix.Length);
            if (char.IsHighSurrogate(speaker.Name[length - 1]))
            {
                length--;
            }
            name = speaker.Name[..length] + suffix;
        }
        return new() { Name = name, SpeakerId = speaker.Id };
    }

    private static bool CollidesWithSource(ProjectLayer[]? sorted, SubtitleLine line)
    {
        if (sorted is null)
        {
            return false;
        }
        var low = 0;
        var high = sorted.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (sorted[middle].End <= line.Start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return low < sorted.Length && sorted[low].Start < line.End;
    }
}

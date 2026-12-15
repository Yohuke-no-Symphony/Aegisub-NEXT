using System.Collections.Immutable;
using System.Numerics;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Update the default style of the specified track. You can choose to synchronize the existing subtitle; the effect layer, timing, and word-by-word highlight remain unchanged.</summary>
    public static ProjectDocument SetSubtitleTrackStyle(ProjectDocument document, Guid trackId,
        Guid presetId, string presetName, SubtitleStyle style, bool updateExisting = false)
    {
        ProjectValidator.Validate(document);
        var index = TrackIndex(document, trackId);
        var subtitleIds = new ProjectClipIndex(document).GetTrackSubtitles(trackId).Select(line => line.Id).ToHashSet();
        var track = document.Tracks[index] with
        {
            DefaultStyle = style,
            StylePresetId = presetId,
            StylePresetName = presetName
        };
        if (track == document.Tracks[index] &&
            (!updateExisting || document.Subtitles.Where(line => subtitleIds.Contains(line.Id)).All(line =>
                line.Style == style && line.StyleName == presetName && line.StylePresetId == presetId && line.InlineSpans.IsEmpty)))
        {
            return document;
        }

        var prepared = updateExisting ? SubtitleStyleReplacement.Apply(document, subtitleIds, style) : document;
        return Verified(prepared with
        {
            Tracks = document.Tracks.SetItem(index, track),
            Subtitles = updateExisting ? prepared.Subtitles.Select(line => subtitleIds.Contains(line.Id)
                ? line with { StyleName = presetName, StylePresetId = presetId } : line).ToImmutableArray() : document.Subtitles
        });
    }

    /// <summary>Switch to the automatic style application for new subtitle tracks; no changes are made to existing subtitles or saved default styles.</summary>
    public static ProjectDocument SetSubtitleTrackAutoApplyStyle(ProjectDocument document, Guid trackId, bool enabled)
    {
        ProjectValidator.Validate(document);
        var index = TrackIndex(document, trackId);
        var track = document.Tracks[index];
        return track.AutoApplyStyle == enabled ? document : Verified(document with
        {
            Tracks = document.Tracks.SetItem(index, track with { AutoApplyStyle = enabled })
        });
    }

    /// <summary>Create subtitle clips in a snapshot that has been prepared with resources. The clips inherit the default values of the enabled tracks or the provided alternative styles.</summary>
    public static ProjectDocument CreateSubtitleClips(ProjectDocument document, IEnumerable<SubtitleLine> lines,
        Guid trackId, SubtitleStyle? fallbackStyle = null)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(lines);
        var track = document.Tracks[TrackIndex(document, trackId)];
        var style = track.AutoApplyStyle && track.DefaultStyle is { } defaultStyle
            ? defaultStyle : fallbackStyle ?? new SubtitleStyle();
        var imported = lines.Select(line => SubtitleStyleScaling.ConvertUnits(line, style.Scaling, document.Width, document.Height) with
        {
            Style = style,
            StyleName = track.AutoApplyStyle && track.DefaultStyle is not null ? track.StylePresetName! : line.StyleName,
            StylePresetId = track.AutoApplyStyle && track.DefaultStyle is not null ? track.StylePresetId : line.StylePresetId
        }).ToImmutableArray();
        if (imported.IsEmpty)
        {
            return document;
        }

        return Verified(document with
        {
            Subtitles = document.Subtitles.AddRange(imported),
            Layers = document.Layers.AddRange(imported.Select(line => new ProjectLayer
            {
                Id = line.Id, Name = "Subtitle", Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, TrackId = trackId,
                Start = line.Start, End = line.End
            }))
        });
    }

    /// <summary>Add a new track and verify the complete snapshot. No clips need to be recreated.</summary>
    public static ProjectDocument AddTrack(ProjectDocument document, ProjectTrack track)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(track);
        return Verified(document with { Tracks = document.Tracks.Add(track) });
    }

    /// <summary>Rename existing tracks, keep the original snapshot if there are no changes.</summary>
    public static ProjectDocument RenameTrack(ProjectDocument document, Guid trackId, string name)
    {
        ProjectValidator.Validate(document);
        var index = TrackIndex(document, trackId);
        var track = document.Tracks[index];
        return track.Name == name ? document : Verified(document with
        {
            Tracks = document.Tracks.SetItem(index, track with { Name = name })
        });
    }

    /// <summary>Set the visibility of the tracks, preserving all the clips on the tracks.</summary>
    public static ProjectDocument SetTrackHidden(ProjectDocument document, Guid trackId, bool hidden)
    {
        ProjectValidator.Validate(document);
        var index = TrackIndex(document, trackId);
        var track = document.Tracks[index];
        return track.IsHidden == hidden ? document : document with
        {
            Tracks = document.Tracks.SetItem(index, track with { IsHidden = hidden })
        };
    }

    /// <summary>Delete the track and all its clips. It is allowed to delete the last track, while keeping the other tracks and shared resources intact.</summary>
    public static ProjectDocument RemoveTrack(ProjectDocument document, Guid trackId)
    {
        ProjectValidator.Validate(document);
        var index = TrackIndex(document, trackId);
        var layerIds = document.Layers.Where(layer => layer.TrackId == trackId)
            .Select(layer => layer.Id).ToImmutableArray();
        var result = RemoveClips(document, layerIds);
        return Verified(result with { Tracks = result.Tracks.RemoveAt(index) });
    }

    /// <summary>Adjust the track display and stacking order; draw the top track last, and keep all clips in their original state.</summary>
    public static ProjectDocument MoveTrack(ProjectDocument document, Guid trackId, int newIndex)
    {
        ProjectValidator.Validate(document);
        var index = TrackIndex(document, trackId);
        ArgumentOutOfRangeException.ThrowIfNegative(newIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(newIndex, document.Tracks.Length);
        return index == newIndex ? document : document with
        {
            Tracks = document.Tracks.RemoveAt(index).Insert(newIndex, document.Tracks[index])
        };
    }

    /// <summary>Transfer the subtitle to the corresponding track, preserving its duration and clip effects. Overlapping subtitles of any type will be completely rejected.</summary>
    public static ProjectDocument MoveSubtitleToTrack(ProjectDocument document, Guid subtitleId, Guid trackId)
    {
        ProjectValidator.Validate(document);
        var clip = new ProjectClipIndex(document).GetSubtitleClip(subtitleId);
        return MoveClip(document, clip.Id, trackId, clip.Start, clip.End, TimelineEditMode.CROP, true);
    }

    /// <summary>Adjust the tracks and intervals of the subtitle clip, preserving the content phase and applying trimming or stretching to the animation.</summary>
    public static ProjectDocument MoveSubtitleClip(ProjectDocument document, Guid subtitleId, Guid trackId,
        MediaTime start, MediaTime end, TimelineEditMode mode, bool move)
    {
        ProjectValidator.Validate(document);
        var clip = new ProjectClipIndex(document).GetSubtitleClip(subtitleId);
        return MoveClip(document, clip.Id, trackId, start, end, mode, move);
    }

    /// <summary>It allows for one-time modification of tracks and times for any type of clips. The duration of movement is preserved, while trimming and stretching retain their respective content clocks.</summary>
    public static ProjectDocument MoveClip(ProjectDocument document, Guid clipId, Guid trackId,
        MediaTime start, MediaTime end, TimelineEditMode mode, bool move)
    {
        ProjectValidator.Validate(document);
        TrackIndex(document, trackId);
        var clipIndex = -1;
        for (var index = 0; index < document.Layers.Length; index++)
        {
            if (document.Layers[index].Id == clipId)
            {
                clipIndex = index;
                break;
            }
        }
        if (clipIndex < 0)
        {
            throw new KeyNotFoundException("The clip does not exist.");
        }

        var clip = document.Layers[clipIndex];
        if (start >= end || !Enum.IsDefined(mode) || move && end - start != clip.End - clip.Start)
        {
            throw new ArgumentException("The clip interval or pattern is invalid. The overall movement must maintain its duration.", nameof(end));
        }
        if (clip.TrackId == trackId && clip.Start == start && clip.End == end)
        {
            return document;
        }

        var changed = (move ? clip with { Start = start, End = end }
            : LayerAnimationTiming.Retime(clip, start, end, mode)) with { TrackId = trackId };
        var subtitles = document.Subtitles;
        if (clip.SubtitleId is { } subtitleId)
        {
            var subtitleIndex = SubtitleIndex(document, subtitleId);
            var line = subtitles[subtitleIndex];
            var karaoke = line.Karaoke;
            var inactiveKaraoke = line.InactiveKaraoke;
            if (!move && mode == TimelineEditMode.STRETCH)
            {
                karaoke = ScaleTrackKaraoke(karaoke, end - start, line.End - line.Start);
                inactiveKaraoke = ScaleTrackKaraoke(inactiveKaraoke, end - start, line.End - line.Start);
            }
            subtitles = subtitles.SetItem(subtitleIndex, line with
            {
                Start = start, End = end, Karaoke = karaoke, InactiveKaraoke = inactiveKaraoke
            });
        }

        return Verified(document with { Subtitles = subtitles, Layers = document.Layers.SetItem(clipIndex, changed) });
    }

    /// <summary>The rolling adjustment for sharing boundaries between adjacent clips on the same track: The end of the previous clip and the start of the next clip are moved to the new boundary. Both sides retain their content clocks, and this state should last for at least 1 ms.</summary>
    public static ProjectDocument RollClipBoundary(ProjectDocument document, Guid leftId, Guid rightId, MediaTime boundary)
    {
        ProjectValidator.Validate(document);
        var left = document.Layers.FirstOrDefault(layer => layer.Id == leftId) ?? throw new KeyNotFoundException("The clip does not exist.");
        var right = document.Layers.FirstOrDefault(layer => layer.Id == rightId) ?? throw new KeyNotFoundException("The clip does not exist.");
        if (left.TrackId != right.TrackId || left.End != right.Start)
        {
            throw new ArgumentException("Two clips must be connected end to end on the same track.", nameof(rightId));
        }
        if (boundary <= left.Start || boundary >= right.End)
        {
            throw new ArgumentOutOfRangeException(nameof(boundary), "The shared boundary must leave both clips with a positive duration.");
        }
        if (boundary == left.End)
        {
            return document;
        }

        // Contract first, then expand. This helps prevent any overlap between different tracks during the intermediate stages of the process.
        return boundary > left.End
            ? MoveClip(MoveClip(document, right.Id, right.TrackId, boundary, right.End, TimelineEditMode.CROP, false),
                left.Id, left.TrackId, left.Start, boundary, TimelineEditMode.CROP, false)
            : MoveClip(MoveClip(document, left.Id, left.TrackId, left.Start, boundary, TimelineEditMode.CROP, false),
                right.Id, right.TrackId, boundary, right.End, TimelineEditMode.CROP, false);
    }

    private static int TrackIndex(ProjectDocument document, Guid id)
    {
        for (var index = 0; index < document.Tracks.Length; index++)
        {
            if (document.Tracks[index].Id == id)
            {
                return index;
            }
        }

        throw new KeyNotFoundException("The track does not exist.");
    }

    private static ImmutableArray<ProjectLayer> MapTrackLayers(ImmutableArray<ProjectLayer> layers, Func<ProjectLayer, ProjectLayer> edit)
    {
        ImmutableArray<ProjectLayer>.Builder? changed = null;
        for (var index = 0; index < layers.Length; index++)
        {
            var layer = layers[index];
            var next = edit(layer);
            if (next != layer)
            {
                changed ??= layers.ToBuilder();
                changed[index] = next;
            }
        }

        return changed?.ToImmutable() ?? layers;
    }

    private static MediaTime ScaleTrackTime(MediaTime time, MediaTime newDuration, MediaTime oldDuration)
    {
        var numerator = (BigInteger)time.Numerator * newDuration.Numerator * oldDuration.Denominator;
        var denominator = (BigInteger)time.Denominator * newDuration.Denominator * oldDuration.Numerator;
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        return new(checked((long)(numerator / divisor)), checked((long)(denominator / divisor)));
    }

    private static ImmutableArray<KaraokeSegment> ScaleTrackKaraoke(ImmutableArray<KaraokeSegment> segments,
        MediaTime newDuration, MediaTime oldDuration)
    {
        return segments.Select(segment => segment with
        {
            Start = ScaleTrackTime(segment.Start, newDuration, oldDuration),
            End = ScaleTrackTime(segment.End, newDuration, oldDuration)
        }).ToImmutableArray();
    }
}

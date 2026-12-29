using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private static McpProjectTool[] TimelineTools() =>
    [
        Read("list_tracks", "Read tracks in display order, their default styles and clip counts.", ListTracks),
        Read("list_project_speakers", "Read the saved speaker IDs, names and colors used by this project.",
            (session, _) => Result(new { speakers = session.DocumentSnapshot.Speakers })),
        Read("list_speaker_profiles", "List the same library roles as the desktop roster, including model-only roles. Use their IDs in rosterRoleIds. Roles without compatible reference data cannot match.", (session, _) =>
        {
            session.RefreshSpeakerProfiles();
            return Result(new { profiles = session.SpeakerProfiles.Select(profile => new { profile.Id, profile.Name }) });
        }),
        Write("add_track", "Create an empty project track.", AddTrack, false, Required("name", NONEMPTY_TEXT)),
        Write("update_track", "Rename, reorder or change automatic styling on one track in one edit.", UpdateTrack, false,
            Required("trackId", ID), Optional("name", NONEMPTY_TEXT), Optional("index", INDEX), Optional("autoApplyStyle", FLAG)),
        Write("delete_track", "Remove a track. Set deleteClips to true to allow deletion of its existing clips.", DeleteTrack, true,
            Required("trackId", ID), Optional("deleteClips", FLAG)),
        Read("list_clips", "Read clips in start-time order, breaking ties by track display order. Use get_clip for an individual clip.", ListClips,
            Optional("trackId", ID), Optional("offset", INDEX), Optional("limit", Range(1, MAXIMUM_ITEMS))),
        Read("get_clip", "Read one clip with shape, mask, transforms, animation and effects.", GetClip, Required("clipId", ID)),
        Read("list_subtitles", "Read subtitles in start-time order, breaking ties by track display order. Filter by track or speaker. Set includeKaraoke for existing group text and project times in microseconds.", ListSubtitles,
            Optional("trackId", ID), Optional("speakerId", ID), Optional("includeKaraoke", FLAG),
            Optional("offset", INDEX), Optional("limit", Range(1, MAXIMUM_ITEMS))),
        Write("set_subtitle_speaker", "Assign a speaker and move the existing subtitle to a free track for that speaker, preserving timing. Create another speaker track if needed.", (session, arguments) =>
        {
            var subtitleId = GuidArgument(arguments, "subtitleId");
            var speakerId = GuidArgument(arguments, "speakerId");
            _ = FindSubtitle(session, subtitleId);
            session.AssignSubtitleSpeaker(subtitleId, speakerId);
            return Result(new { subtitleId, speakerId });
        }, false, Required("subtitleId", ID), Required("speakerId", ID)),
        Read("get_subtitle", "Read one subtitle with local styles, ranges, and original timing. Existing karaokeGroups include text, enabled state and project times in microseconds.", GetSubtitle,
            Required("subtitleId", ID)),
        Write("add_subtitles", "Create nonoverlapping subtitles on one track in one edit. " + SUBTITLE_CUE_HELP, AddSubtitles, false,
            Required("trackId", ID), Required("subtitles", $$$"""
                {"type":"array","minItems":1,"maxItems":{{{MAXIMUM_ITEMS}}},"items":{{{SUBTITLE_CUE}}}}
                """)),
        WriteAsync("replace_subtitles", "Rebuild all subtitles on one track (scope track, omit subtitleIds) or only the specified subtitles " +
            "(scope selection, require subtitleIds). Creates new IDs and leaves other clips intact. Review conversion losses before setting " +
            "acceptConversionLosses. " + SUBTITLE_CUE_HELP, ReplaceSubtitlesAsync, true,
            Required("trackId", ID), Required("scope", Choices("track", "selection")),
            Optional("subtitleIds", """{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"uniqueItems":true}"""),
            Required("subtitles", $$$"""{"type":"array","minItems":1,"items":{{{SUBTITLE_CUE}}}}"""),
            Optional("acceptConversionLosses", FLAG)),
        Write("edit_subtitle_text", "Replace text in a UTF-16 range whose endpoints are complete grapheme boundaries. Omit the range to replace the whole line.", EditSubtitleText, false,
            Required("subtitleId", ID), Required("text", TEXT), Optional("utf16Start", INDEX), Optional("utf16Length", INDEX)),
        Write("edit_clip_timing", "Move a clip to a track or crop or stretch its range. Move preserves the content duration.", EditClipTiming, false,
            Required("clipId", ID), Required("trackId", ID), Required("start", TIME), Required("end", TIME),
            Required("mode", Choices("move", "crop", "stretch"))),
        Write("shift_clips", "Shift a batch of clips together by an exact signed offset.", ShiftClips, false,
            Required("clipIds", IDS), Required("offset", TIME)),
        Write("roll_clip_boundary", "Set a shared boundary between two adjacent clips.", RollClipBoundary, false,
            Required("leftClipId", ID), Required("rightClipId", ID), Required("boundary", TIME)),
        Write("delete_clips", "Remove explicitly listed clips and their subtitle rows.", DeleteClips, true, Required("clipIds", IDS)),
        Write("duplicate_clips", "Copy the given clips as new instances at the specified project time.", DuplicateClips, false,
            Required("clipIds", IDS), Required("primaryClipId", ID), Required("start", TIME), Optional("trackId", ID)),
        Write("split_subtitle", "Split a subtitle at a project time and a complete UTF-16 grapheme boundary.", SplitSubtitle, false,
            Required("subtitleId", ID), Required("time", TIME), Required("utf16Offset", INDEX)),
        Write("merge_subtitles", "Merge adjacent subtitles on the same track into one subtitle.", MergeSubtitles, true,
            Required("subtitleIds", IDS), Optional("separator", TEXT)),
        Write("set_inline_style", "Apply or clear local style overrides at a complete UTF-16 grapheme range. Omit style to clear.", SetInlineStyle, false,
            Required("subtitleId", ID), Required("utf16Start", INDEX), Required("utf16Length", INDEX),
            Optional<SubtitleInlineStyleOverride>("style")),
        Write("edit_karaoke", "Edit native karaoke. Generation and enable take no segment ID. Set timing takes segmentId, start and end. Split uses segmentId and utf16Start. Split graphemes uses segmentId. Merge uses segmentId and secondSegmentId. Create takes a UTF-16 range, start and end.", EditKaraoke, false,
            Required("subtitleId", ID), Required("operation", Choices("generate", "enable", "disable", "create", "set_timing", "split", "split_graphemes", "merge")),
            Optional("segmentId", ID), Optional("secondSegmentId", ID), Optional("utf16Start", INDEX),
            Optional("utf16Length", INDEX), Optional("start", TIME), Optional("end", TIME), Optional("linked", FLAG),
            Optional("highlight", Choices("step", "sweep", "outline_step"))),
        Read("list_color_tags", "Read the project's subtitle color tags.", (session, _) => Result(new { tags = session.DocumentSnapshot.ColorTags })),
        Write("set_subtitle_color_tag", "Assign an existing colorTagId or create and apply a tag using name and colorHex. Omit all tag fields to clear.", SetSubtitleColorTag, false,
            Required("subtitleIds", IDS), Optional("colorTagId", ID), Optional("name", NONEMPTY_TEXT), Optional("colorHex", NONEMPTY_TEXT)),
        Write("undo_project_edit", "Undo the most recent project edit.", (session, _) => Result(new { changed = session.Editor.Undo() }), false),
        Write("redo_project_edit", "Redo the most recently undone project edit.", (session, _) => Result(new { changed = session.Editor.Redo() }), false)
    ];

    private static McpToolResult ListTracks(WorkbenchSession session, JsonElement arguments)
    {
        var document = session.DocumentSnapshot;
        var counts = document.Layers.CountBy(layer => layer.TrackId).ToDictionary();
        return Result(new
        {
            tracks = document.Tracks.Select((track, index) => new
            {
                track.Id, track.Name, track.SpeakerId, index, clipCount = counts.GetValueOrDefault(track.Id),
                track.StylePresetId, track.StylePresetName, track.AutoApplyStyle, track.DefaultStyle
            })
        });
    }

    private static McpToolResult AddTrack(WorkbenchSession session, JsonElement arguments)
    {
        var id = session.Editor.AddTrack(String(arguments, "name").Trim());
        return Result(new { trackId = id });
    }

    private static McpToolResult UpdateTrack(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "trackId");
        var name = OptionalString(arguments, "name")?.Trim();
        var index = arguments.TryGetProperty("index", out _) ? Integer(arguments, "index") : (int?)null;
        var autoStyle = arguments.TryGetProperty("autoApplyStyle", out _) ? Boolean(arguments, "autoApplyStyle") : (bool?)null;
        if (name is null && !index.HasValue && !autoStyle.HasValue)
        {
            throw Invalid("Provide name, index, or autoApplyStyle.");
        }

        var before = session.DocumentSnapshot;
        session.Editor.Apply("Update track", document =>
        {
            var updated = name is null ? document : ProjectEditingOperations.RenameTrack(document, id, name);
            if (index is { } position)
            {
                updated = ProjectEditingOperations.MoveTrack(updated, id, position);
            }
            return autoStyle is { } enabled ? ProjectEditingOperations.SetSubtitleTrackAutoApplyStyle(updated, id, enabled) : updated;
        });
        return Result(new { trackId = id, changed = !ReferenceEquals(before, session.DocumentSnapshot) });
    }

    private static McpToolResult DeleteTrack(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "trackId");
        var count = session.ClipIndex.GetTrackClips(id).Length;
        if (count > 0 && !Boolean(arguments, "deleteClips"))
        {
            throw new McpOperationException("confirmation_required", $"Track contains {count} clips. Set deleteClips to true to remove them with the track.");
        }
        session.Editor.RemoveTrack(id);
        return Result(new { trackId = id, deletedClips = count });
    }

    private static McpToolResult ListClips(WorkbenchSession session, JsonElement arguments)
    {
        var index = session.ClipIndex;
        var (total, offset, page) = ReadTimelinePage(index, arguments, index.GetTrackClips, layer => layer.Start);
        return Result(new
        {
            total, offset,
            clips = page.Select(layer => new
            {
                layer.Id, layer.TrackId, layer.SubtitleId, layer.Name, layer.Kind, layer.Start, layer.End,
                effects = layer.Effects.Length, animationTracks = layer.Tracks.Length
            })
        });
    }

    private static McpToolResult GetClip(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "clipId");
        return Result(session.ClipIndex.TryGetClip(id, out var clip) ? clip : throw Missing("Clip", id));
    }

    private static McpToolResult ListSubtitles(WorkbenchSession session, JsonElement arguments)
    {
        var index = session.ClipIndex;
        var speakerId = arguments.TryGetProperty("speakerId", out _) ? GuidArgument(arguments, "speakerId") : (Guid?)null;
        var includeKaraoke = Boolean(arguments, "includeKaraoke");
        var (total, offset, page) = ReadTimelinePage(index, arguments, index.GetTrackSubtitles, line => line.Start,
            speakerId.HasValue ? line => line.SpeakerId == speakerId : null);
        return Result(new
        {
            total, offset,
            subtitles = page.Select(line =>
            {
                var layer = index.GetSubtitleClip(line.Id);
                return new
                {
                    line.Id, clipId = layer.Id, layer.TrackId,
                    line.Start, line.End, line.Text, line.StyleName, line.StylePresetId, line.ColorTagId, line.SpeakerId, line.ContentKind,
                    karaokeGroups = includeKaraoke ? McpKaraokeGroup.Read(line, layer) : null
                };
            })
        });
    }

    private static McpToolResult GetSubtitle(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        var line = FindSubtitle(session, id);
        var layer = session.ClipIndex.GetSubtitleClip(id);
        return Result(new { subtitle = line, clipId = layer.Id, layer.TrackId, karaokeGroups = McpKaraokeGroup.Read(line, layer) });
    }

    private static McpToolResult EditSubtitleText(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        var line = FindSubtitle(session, id);
        var start = arguments.TryGetProperty("utf16Start", out _) ? Integer(arguments, "utf16Start", 0, line.Text.Length) : 0;
        var length = arguments.TryGetProperty("utf16Length", out _)
            ? Integer(arguments, "utf16Length", 0, line.Text.Length - start) : line.Text.Length - start;
        session.Editor.ReplaceSubtitleTextRange(id, start, length, String(arguments, "text", allowEmpty: true));
        return Result(new { subtitleId = id });
    }

    private static McpToolResult EditClipTiming(WorkbenchSession session, JsonElement arguments)
    {
        var clipId = GuidArgument(arguments, "clipId");
        var trackId = GuidArgument(arguments, "trackId");
        var start = Time(arguments, "start");
        var end = Time(arguments, "end");
        var mode = String(arguments, "mode");
        var editMode = mode switch
        {
            "move" or "crop" => TimelineEditMode.CROP,
            "stretch" => TimelineEditMode.STRETCH,
            _ => throw Invalid("mode must be move, crop, or stretch.")
        };
        session.Editor.MoveClip(clipId, trackId, start, end, editMode, move: mode == "move");
        return Result(new { clipId, trackId, start, end });
    }

    private static McpToolResult ShiftClips(WorkbenchSession session, JsonElement arguments)
    {
        var clipIds = GuidArray(arguments, "clipIds");
        session.Editor.ShiftClips(clipIds, Time(arguments, "offset"));
        return Result(new { clipIds });
    }

    private static McpToolResult RollClipBoundary(WorkbenchSession session, JsonElement arguments)
    {
        var left = GuidArgument(arguments, "leftClipId");
        var right = GuidArgument(arguments, "rightClipId");
        var boundary = Time(arguments, "boundary");
        session.Editor.RollClipBoundary(left, right, boundary);
        return Result(new { leftClipId = left, rightClipId = right, boundary });
    }

    private static McpToolResult DeleteClips(WorkbenchSession session, JsonElement arguments)
    {
        var clipIds = GuidArray(arguments, "clipIds");
        foreach (var id in clipIds)
        {
            if (!session.ClipIndex.TryGetClip(id, out _))
            {
                throw Missing("Clip", id);
            }
        }
        session.Editor.RemoveClips(clipIds);
        return Result(new { deletedClipIds = clipIds });
    }

    private static McpToolResult DuplicateClips(WorkbenchSession session, JsonElement arguments)
    {
        var source = session.DocumentSnapshot;
        var clipboard = ProjectEditingOperations.CaptureClips(source, GuidArray(arguments, "clipIds"),
            GuidArgument(arguments, "primaryClipId"));
        var result = session.Editor.PasteClips(clipboard, Time(arguments, "start"), OptionalGuid(arguments, "trackId"));
        return Result(new { clipIds = result.LayerIds, primaryClipId = result.PrimaryId });
    }

    private static McpToolResult SplitSubtitle(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        var offset = Integer(arguments, "utf16Offset");
        var time = Time(arguments, "time");
        var source = session.DocumentSnapshot;
        session.Editor.Apply("Split subtitle", document => ProjectEditingOperations.SplitSubtitle(document, id, time, offset));
        return Result(new { subtitleId = id, newSubtitleId = session.DocumentSnapshot.Subtitles
            .Select(line => line.Id).Except(source.Subtitles.Select(line => line.Id)).Single() });
    }

    private static McpToolResult MergeSubtitles(WorkbenchSession session, JsonElement arguments)
    {
        var ids = GuidArray(arguments, "subtitleIds");
        if (ids.Length < 2)
        {
            throw Invalid("Provide at least two subtitle IDs.");
        }
        var separator = arguments.TryGetProperty("separator", out _) ? String(arguments, "separator", allowEmpty: true) : "\n";
        session.Editor.Apply("Merge subtitles", document => ProjectEditingOperations.MergeSubtitles(document, ids, separator));
        return Result(new { subtitleId = session.DocumentSnapshot.Subtitles.Single(line => ids.Contains(line.Id)).Id });
    }

    private static McpToolResult SetInlineStyle(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        var start = Integer(arguments, "utf16Start");
        var length = Integer(arguments, "utf16Length");
        if (arguments.TryGetProperty("style", out _))
        {
            session.Editor.ApplySubtitleInlineStyle(id, start, length, Object<SubtitleInlineStyleOverride>(arguments, "style"));
        }
        else
        {
            session.Editor.ClearSubtitleInlineStyle(id, start, length);
        }
        return Result(new { subtitleId = id });
    }

    private static McpToolResult EditKaraoke(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        var operation = String(arguments, "operation");
        session.Editor.Apply("Edit karaoke", document => operation switch
        {
            "generate" => ProjectEditingOperations.GenerateSubtitleKaraokeClips(document, id),
            "enable" => ProjectEditingOperations.SetSubtitleKaraokeEnabled(document, id, true),
            "disable" => ProjectEditingOperations.SetSubtitleKaraokeEnabled(document, id, false),
            "create" => ProjectEditingOperations.CreateKaraokeClip(document, id, Integer(arguments, "utf16Start"),
                Integer(arguments, "utf16Length"), Time(arguments, "start"), Time(arguments, "end"),
                arguments.TryGetProperty("highlight", out _) ? EnumArgument<KaraokeHighlightKind>(arguments, "highlight") : KaraokeHighlightKind.SWEEP),
            "set_timing" => ProjectEditingOperations.SetKaraokeClipRange(document, id, GuidArgument(arguments, "segmentId"),
                Time(arguments, "start"), Time(arguments, "end"), Boolean(arguments, "linked")),
            "split" => ProjectEditingOperations.SplitKaraokeClip(document, id, GuidArgument(arguments, "segmentId"),
                Integer(arguments, "utf16Start"), arguments.TryGetProperty("start", out _) ? Time(arguments, "start") : null),
            "split_graphemes" => ProjectEditingOperations.SplitKaraokeClipIntoGraphemes(document, id, GuidArgument(arguments, "segmentId")),
            "merge" => ProjectEditingOperations.MergeKaraokeClips(document, id, GuidArgument(arguments, "segmentId"),
                GuidArgument(arguments, "secondSegmentId")),
            _ => throw Invalid("Unknown karaoke operation.")
        });
        return Result(new { subtitleId = id, segments = FindSubtitle(session, id).Karaoke });
    }

    private static McpToolResult SetSubtitleColorTag(WorkbenchSession session, JsonElement arguments)
    {
        var ids = GuidArray(arguments, "subtitleIds");
        var tagId = OptionalGuid(arguments, "colorTagId");
        var name = OptionalString(arguments, "name");
        var color = OptionalString(arguments, "colorHex");
        if ((name is null) != (color is null) || tagId.HasValue && name is not null)
        {
            throw Invalid("Provide an existing colorTagId, or both name and colorHex.");
        }
        if (name is not null)
        {
            session.Editor.ApplySubtitleColorTag(ids, new() { Name = name, ColorHex = color! });
        }
        else
        {
            session.Editor.SetSubtitleColorTag(ids, tagId);
        }
        return Result(new { subtitleIds = ids, colorTagId = FindSubtitle(session, ids[0]).ColorTagId });
    }

    private static (int Total, int Offset, IEnumerable<T> Page) ReadTimelinePage<T>(ProjectClipIndex index, JsonElement arguments,
        Func<Guid, ImmutableArray<T>> readTrack, Func<T, MediaTime> start, Func<T, bool>? filter = null)
    {
        var trackId = OptionalGuid(arguments, "trackId");
        var tracks = index.Document.Tracks;
        if (trackId is { } id && !tracks.Any(track => track.Id == id))
        {
            throw Missing("Track", id);
        }

        var (offset, limit) = ReadPage(arguments);
        var groups = trackId is { } selected ? [readTrack(selected)] : tracks.Select(track => readTrack(track.Id)).ToArray();
        var total = groups.Sum(group => filter is null ? group.Length : group.Count(filter));
        var items = groups.Length == 1 ? groups[0] : MergeByStart(groups, start);
        if (filter is not null)
        {
            items = items.Where(filter);
        }
        return (total, offset, items.Skip(offset).Take(limit));
    }

    private static IEnumerable<T> MergeByStart<T>(ImmutableArray<T>[] groups, Func<T, MediaTime> start)
    {
        var queue = new PriorityQueue<(int Track, int Row), (MediaTime Start, int Track)>();
        for (var track = 0; track < groups.Length; track++)
        {
            if (!groups[track].IsEmpty)
            {
                queue.Enqueue((track, 0), (start(groups[track][0]), track));
            }
        }

        while (queue.TryDequeue(out var current, out _))
        {
            var group = groups[current.Track];
            yield return group[current.Row];
            var next = current.Row + 1;
            if (next < group.Length)
            {
                queue.Enqueue((current.Track, next), (start(group[next]), current.Track));
            }
        }
    }

    private static (int Offset, int Limit) ReadPage(JsonElement arguments) =>
        (arguments.TryGetProperty("offset", out _) ? Integer(arguments, "offset") : 0,
            arguments.TryGetProperty("limit", out _) ? Integer(arguments, "limit", 1, MAXIMUM_ITEMS) : 50);

    private static SubtitleLine FindSubtitle(WorkbenchSession session, Guid id) =>
        session.DocumentSnapshot.Subtitles.FirstOrDefault(line => line.Id == id) ?? throw Missing("Subtitle", id);
}

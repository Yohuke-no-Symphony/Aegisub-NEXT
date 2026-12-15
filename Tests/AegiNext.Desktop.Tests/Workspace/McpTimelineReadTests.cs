using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

/// <summary>Verified the timing, pagination, and karaoke content clock of the subtitle MCP and clip query.</summary>
[Collection("Workspace session")]
public sealed class McpTimelineReadTests
{
    /// <summary>The subtitle for the inserted text is arranged according to the start time. Subtitles that span the same track are displayed in order along the track. Filtration occurs before pagination.</summary>
    [Theory]
    [InlineData("list_subtitles", "subtitles")]
    [InlineData("list_clips", "clips")]
    public async Task TimelinePagesUseStartTimeThenTrackOrder(string tool, string rows)
    {
        var top = ProjectTrack.Default;
        var bottom = new ProjectTrack { Name = "Bottom" };
        var speaker = new ProjectSpeaker { Name = "Alice" };
        var late = new SubtitleLine { Start = new(1321, 25), End = new(54), Text = "Late", SpeakerId = speaker.Id };
        var inserted = new SubtitleLine { Start = new(854, 25), End = new(36), Text = "Inserted", SpeakerId = speaker.Id };
        var simultaneous = new SubtitleLine { Start = inserted.Start, End = inserted.End, Text = "Bottom" };
        var first = new SubtitleLine { Text = "First" };
        var source = new ProjectDocument { Tracks = [top, bottom], Speakers = [speaker] };
        source = ProjectEditingOperations.CreateSubtitleClips(source, [simultaneous, first], bottom.Id);
        source = ProjectEditingOperations.CreateSubtitleClips(source, [late], top.Id);
        source = ProjectEditingOperations.CreateSubtitleClips(source, [inserted], top.Id);
        await using var context = new WorkspaceSessionTestContext(source);
        await context.InitializeAsync();

        var page = await ReadAsync(context, tool, new { offset = 1, limit = 2 });
        Assert.Equal(4, page.GetProperty("total").GetInt32());
        Assert.Equal([inserted.Id, simultaneous.Id], page.GetProperty(rows).EnumerateArray().Select(value => value.GetProperty("id").GetGuid()));
        var track = await ReadAsync(context, tool, new { trackId = top.Id, limit = 1 });
        Assert.Equal(2, track.GetProperty("total").GetInt32());
        Assert.Equal(inserted.Id, track.GetProperty(rows)[0].GetProperty("id").GetGuid());
        var missing = await Assert.ThrowsAsync<McpOperationException>(() => ReadAsync(context, tool, new { trackId = Guid.NewGuid() }));
        Assert.Equal("not_found", missing.Code);
        if (tool == "list_subtitles")
        {
            var filtered = await ReadAsync(context, tool, new { speakerId = speaker.Id, offset = 1, limit = 1 });
            Assert.Equal(2, filtered.GetProperty("total").GetInt32());
            Assert.Equal(late.Id, filtered.GetProperty(rows)[0].GetProperty("id").GetGuid());
        }
        Assert.Same(source, context.Editor.Snapshot);
    }

    /// <summary>Only the complete grapheme and both enabled and disabled timing groups are displayed in the details and explicit request lists.</summary>
    [Fact]
    public async Task KaraokeGroupsPreserveTextAndIdentityWithoutExpandingDefaultPages()
    {
        var line = new SubtitleLine
        {
            Text = "🎵世界e\u0301歌", Start = new(1), End = new(3),
            Karaoke = [new(2, 2, new(1, 4), new(73, 100), SceneColor.White), new(6, 1, new(1), new(2), SceneColor.White)],
            InactiveKaraoke =
            [
                new(0, 2, new(0), new(1, 4), SceneColor.White) { HighlightKind = KaraokeHighlightKind.STEP },
                new(4, 2, new(73, 100), new(1), SceneColor.White) { HighlightKind = KaraokeHighlightKind.OUTLINE_STEP }
            ]
        };
        var plain = new SubtitleLine { Text = "Plain", Start = new(0), End = new(1) };
        var source = ProjectEditingOperations.CreateSubtitleClips(new(), [line, plain], ProjectTrack.DEFAULT_TRACK_ID);
        await using var context = new WorkspaceSessionTestContext(source);
        await context.InitializeAsync();

        var details = await ReadAsync(context, "get_subtitle", new { subtitleId = line.Id });
        Assert.Equal(2, details.GetProperty("subtitle").GetProperty("karaoke").GetArrayLength());
        var groups = details.GetProperty("karaokeGroups");
        Assert.Equal(["🎵", "世界", "e\u0301", "歌"], groups.EnumerateArray().Select(value => value.GetProperty("text").GetString()));
        Assert.Equal([false, true, false, true], groups.EnumerateArray().Select(value => value.GetProperty("enabled").GetBoolean()));
        Assert.Equal(line.InactiveKaraoke[0].Id, groups[0].GetProperty("segmentId").GetGuid());
        Assert.Equal(line.Karaoke[0].Id, groups[1].GetProperty("segmentId").GetGuid());
        Assert.Equal(2, groups[1].GetProperty("utf16Start").GetInt32());
        Assert.Equal(2, groups[1].GetProperty("utf16Length").GetInt32());
        Assert.Equal(1_250_000, groups[1].GetProperty("startTimeUs").GetInt64());
        Assert.Equal(1_730_000, groups[1].GetProperty("endTimeUs").GetInt64());
        Assert.Equal("sweep", groups[1].GetProperty("highlightKind").GetString());
        Assert.Equal("outline_step", groups[2].GetProperty("highlightKind").GetString());

        var compact = await ReadAsync(context, "list_subtitles", new { });
        Assert.All(compact.GetProperty("subtitles").EnumerateArray(), row => Assert.False(row.TryGetProperty("karaokeGroups", out _)));
        var page = await ReadAsync(context, "list_subtitles", new { includeKaraoke = true, offset = 1, limit = 1 });
        var item = Assert.Single(page.GetProperty("subtitles").EnumerateArray());
        Assert.True(JsonElement.DeepEquals(groups, item.GetProperty("karaokeGroups")));
        var plainDetails = await ReadAsync(context, "get_subtitle", new { subtitleId = plain.Id });
        Assert.False(plainDetails.TryGetProperty("karaokeGroups", out _));
        Assert.Same(source, context.Editor.Snapshot);
    }

    /// <summary>The trim retains the original project time, and the deactivated timing group after stretching also uses the scaled-up content as its origin.</summary>
    [Fact]
    public async Task CroppedAndStretchedGroupsUseTheLayerContentOrigin()
    {
        var line = new SubtitleLine
        {
            Text = "声", Start = new(2), End = new(5),
            Karaoke = [new(0, 1, new(1, 4), new(3, 2), SceneColor.White)]
        };
        var source = ProjectEditingOperations.CreateSubtitleClips(new(), [line], ProjectTrack.DEFAULT_TRACK_ID);
        await using var context = new WorkspaceSessionTestContext(source);
        await context.InitializeAsync();
        context.Editor.SetSubtitleTiming(line.Id, new(3), new(5), TimelineEditMode.CROP);
        var cropped = await ReadAsync(context, "get_subtitle", new { subtitleId = line.Id });
        var group = Assert.Single(cropped.GetProperty("karaokeGroups").EnumerateArray());
        Assert.Equal(2_250_000, group.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(3_500_000, group.GetProperty("endTimeUs").GetInt64());

        context.Editor.Apply("Disable karaoke", project => ProjectEditingOperations.SetSubtitleKaraokeEnabled(project, line.Id, false));
        context.Editor.SetSubtitleTiming(line.Id, new(6), new(10), TimelineEditMode.STRETCH);
        var stretched = await ReadAsync(context, "list_subtitles", new { includeKaraoke = true });
        var disabled = Assert.Single(stretched.GetProperty("subtitles")[0].GetProperty("karaokeGroups").EnumerateArray());
        Assert.False(disabled.GetProperty("enabled").GetBoolean());
        Assert.Equal(line.Karaoke[0].Id, disabled.GetProperty("segmentId").GetGuid());
        Assert.Equal(4_500_000, disabled.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(7_000_000, disabled.GetProperty("endTimeUs").GetInt64());
    }

    private static async Task<JsonElement> ReadAsync(WorkspaceSessionTestContext context, string tool, object args)
    {
        var result = await new McpProjectTools().ExecuteAsync(context.Session, tool, JsonSerializer.SerializeToElement(args, McpJson.Options),
            CancellationToken.None);
        return result.Data;
    }
}

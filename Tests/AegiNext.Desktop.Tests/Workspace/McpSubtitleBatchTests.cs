using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class McpSubtitleBatchTests
{
    private static Guid TrackId => ProjectTrack.DEFAULT_TRACK_ID;

    [Fact]
    public void AddRemainsSynchronousAndOnlyReplacementIsDestructiveAndLongRunning()
    {
        var add = Assert.Single(McpProjectTools.Definitions, tool => tool.Name == "add_subtitles");
        var replace = Assert.Single(McpProjectTools.Definitions, tool => tool.Name == "replace_subtitles");
        Assert.False(add.Destructive);
        Assert.False(add.LongRunning);
        Assert.True(replace.Destructive);
        Assert.True(replace.LongRunning);
        var addItems = add.InputSchema.GetProperty("properties").GetProperty("subtitles");
        var replaceItems = replace.InputSchema.GetProperty("properties").GetProperty("subtitles");
        Assert.True(JsonElement.DeepEquals(addItems.GetProperty("items"), replaceItems.GetProperty("items")));
        Assert.Equal(256, addItems.GetProperty("maxItems").GetInt32());
        Assert.False(replaceItems.TryGetProperty("maxItems", out _));
    }

    [Fact]
    public async Task SelectionCanResegmentInOneEditAndReturnsIdsInRequestOrder()
    {
        var setup = new ProjectEditor();
        var original = setup.AddSubtitle(new(0), new(3), "Original");
        var kept = setup.AddSubtitle(new(3), new(4), "Keep");
        setup.UpdateSubtitle(kept, line => line with { Karaoke = [new(0, 1, new(0), new(1), SceneColor.White)] });
        setup.SetKeyframe(kept, AnimationProperty.OPACITY, new(new(0), 0.6));
        var before = WithFade(setup.Snapshot, kept);
        await using var context = new WorkspaceSessionTestContext(before);
        await context.InitializeAsync();
        var revision = context.Session.TaskInputRevision;

        var result = await CallAsync(context, "replace_subtitles", new
        {
            trackId = TrackId, scope = "selection", subtitleIds = new[] { original },
            subtitles = new[]
            {
                new { start = new MediaTime(1), end = new MediaTime(3), text = "Second", colorTagName = "Check", colorHex = "#ff0000" },
                Cue(0, 1, "First")
            }
        });

        Assert.Equal(TrackId, result.Data.GetProperty("trackId").GetGuid());
        Assert.Equal(1, result.Data.GetProperty("replacedCount").GetInt32());
        Assert.Equal(revision + 1, context.Session.TaskInputRevision);
        var ids = result.Data.GetProperty("subtitleIds").EnumerateArray().Select(value => value.GetGuid()).ToArray();
        var after = context.Editor.Snapshot;
        Assert.Equal(["Second", "First"], ids.Select(id => after.Subtitles.Single(line => line.Id == id).Text));
        Assert.DoesNotContain(after.Subtitles, line => line.Id == original);
        Assert.Same(before.Subtitles[1], after.Subtitles.Single(line => line.Id == kept));
        Assert.Same(before.Layers[1], after.Layers.Single(layer => layer.SubtitleId == kept));
        var reopened = ProjectStore.Deserialize(ProjectStore.Serialize(after));
        var tag = Assert.Single(reopened.ColorTags);
        Assert.Equal("#FF0000", tag.ColorHex);
        Assert.Equal(tag.Id, reopened.Subtitles.Single(line => line.Id == ids[0]).ColorTagId);
        Assert.Equal(Assert.Single(before.Subtitles[1].Karaoke), Assert.Single(reopened.Subtitles.Single(line => line.Id == kept).Karaoke));
        var keptLayer = reopened.Layers.Single(layer => layer.SubtitleId == kept);
        Assert.Single(keptLayer.Tracks);
        var originalEffect = Assert.Single(before.Layers[1].Effects);
        var savedEffect = Assert.Single(keptLayer.Effects);
        Assert.Equal(originalEffect.Id, savedEffect.Id);
        Assert.Equal(originalEffect.Source, savedEffect.Source);
        Assert.True(context.Editor.Undo());
        Assert.Same(before, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.True(context.Editor.Redo());
        Assert.Same(after, context.Editor.Snapshot);
    }

    [Fact]
    public async Task TrackReplacementPreservesMixedLayersAndOtherTracksAndSupportsLongBatches()
    {
        var setup = new ProjectEditor();
        var sourceId = setup.AddSubtitle(new(0), new(1), "Source");
        var otherId = setup.AddSubtitle(new(0), new(1), "Other", setup.AddTrack("Other"));
        var shape = new ProjectLayer
        {
            Kind = LayerKind.SHAPE, Shape = new(ShapeKind.RECTANGLE, 20, 10), Start = new(257), End = new(258)
        };
        setup.AddLayer(shape);
        var before = setup.Snapshot;
        await using var context = new WorkspaceSessionTestContext(before);
        await context.InitializeAsync();
        var result = await CallAsync(context, "replace_subtitles", new
        {
            trackId = TrackId, scope = "track",
            subtitles = Enumerable.Range(0, 257).Select(index => Cue(index, index + 1, "Long track"))
        });

        var after = context.Editor.Snapshot;
        Assert.Equal(257, result.Data.GetProperty("subtitleIds").GetArrayLength());
        Assert.Equal(1, result.Data.GetProperty("replacedCount").GetInt32());
        Assert.DoesNotContain(after.Subtitles, line => line.Id == sourceId);
        Assert.Same(before.Subtitles[1], after.Subtitles.Single(line => line.Id == otherId));
        Assert.Same(shape, after.Layers.Single(layer => layer.Id == shape.Id));
        Assert.Equal(before.Tracks, after.Tracks);
        var ids = result.Data.GetProperty("subtitleIds");
        var selection = await CallAsync(context, "replace_subtitles", new
        {
            trackId = TrackId, scope = "selection", subtitleIds = ids, subtitles = new[] { Cue(0, 2, "Merged") }
        });
        Assert.Equal(257, selection.Data.GetProperty("replacedCount").GetInt32());
        Assert.True(context.Editor.Undo());
        Assert.Same(after, context.Editor.Snapshot);
        Assert.True(context.Editor.Undo());
        Assert.Same(before, context.Editor.Snapshot);
    }

    [Fact]
    public async Task ConversionRequiresReviewOfEachAffectedLineAndAcceptedLossesCanBeUndone()
    {
        var speaker = new ProjectSpeaker { Name = "A" };
        var setup = new ProjectEditor(new() { Speakers = [speaker] });
        var id = setup.AddSubtitle(new(0), new(2), "AB");
        var inactiveId = setup.AddSubtitle(new(2), new(4), "CD");
        setup.UpdateSubtitle(id, line => line with
        {
            Style = new() { Bold = true }, SpeakerId = speaker.Id, InlineSpans = [new(0, 1, new() { Italic = true })],
            AnimationRanges = [new(Guid.NewGuid(), 0, 1)], Karaoke = [new(0, 1, new(0), new(1), SceneColor.White)]
        });
        setup.UpdateSubtitle(inactiveId, line => line with
        {
            InactiveKaraoke = [new(0, 1, new(0), new(1), SceneColor.White)]
        });
        setup.SetKeyframe(id, AnimationProperty.OPACITY, new(new(0), 0.5));
        setup.ApplySubtitleColorTag([id], new() { Name = "Review", ColorHex = "#FF0000" });
        var before = WithFade(setup.Snapshot, id);
        await using var context = new WorkspaceSessionTestContext(before);
        await context.InitializeAsync();
        var arguments = new { trackId = TrackId, scope = "track", subtitles = new[] { Cue(0, 4, "New") } };
        var error = await Assert.ThrowsAsync<McpOperationException>(() => CallAsync(context, "replace_subtitles", arguments));
        Assert.Equal("conversion_confirmation_required", error.Code);
        foreach (var field in new[] { id.ToString(), inactiveId.ToString(), "karaoke", "inactiveKaraoke", "inlineSpans",
                     "style", "speakerId", "animationRanges", "effects", "keyframes", "colorTagId" })
        {
            Assert.Contains(field, error.Message, StringComparison.Ordinal);
        }
        Assert.Same(before, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);

        await CallAsync(context, "replace_subtitles", new
        {
            arguments.trackId, arguments.scope, arguments.subtitles, acceptConversionLosses = true
        });
        Assert.Equal("New", Assert.Single(context.Editor.Snapshot.Subtitles).Text);
        Assert.True(context.Editor.Undo());
        Assert.Same(before, context.Editor.Snapshot);
    }

    [Fact]
    public async Task AddAndReplaceResolveExistingColorsAndRejectAmbiguousNamesWithoutLeakingDefinitions()
    {
        var red = new SubtitleColorTag { Name = "Review", ColorHex = "#FF0000" };
        var blue = new SubtitleColorTag { Name = "Review", ColorHex = "#0000FF" };
        var green = new SubtitleColorTag { Name = "Done", ColorHex = "#00FF00" };
        var before = new ProjectDocument { ColorTags = [red, blue, green] };
        await using var context = new WorkspaceSessionTestContext(before);
        await context.InitializeAsync();
        var start = new MediaTime(1);
        var end = new MediaTime(2);
        foreach (var bad in new object[]
        {
            new { start, end, text = "Ambiguous", colorTagName = "Review" },
            new { start, end, text = "Missing", colorTagName = "Missing" },
            new { start, end, text = "Missing", colorTagId = Guid.NewGuid() },
            new { start, end, text = "Mixed", colorTagId = red.Id, colorTagName = "Done" },
            new { start, end, text = "Missing name", colorHex = "#FFFFFF" },
            new { start, end, text = "Invalid", colorTagName = "Tag", colorHex = "red" },
            new { start, end, text = "Unknown field", custom = "value" }
        })
        {
            await Assert.ThrowsAsync<McpOperationException>(() => CallAsync(context, "add_subtitles", new
            {
                trackId = TrackId, subtitles = new[]
                {
                    new { start = MediaTime.Zero, end = start, text = "New", colorTagName = "Extra", colorHex = "#DECADE" }, bad
                }
            }));
            Assert.Same(before, context.Editor.Snapshot);
            Assert.False(context.Editor.CanUndo);
        }

        var cues = new[]
        {
            new { start = MediaTime.Zero, end = start, text = "By ID", colorTagId = blue.Id },
            new { start, end, text = "By name", colorTagName = "Done" },
            new { start = end, end = new MediaTime(3), text = "By definition", colorTagName = "Review", colorHex = "#ff0000" },
            Cue(3, 4, "Plain")
        };
        await CallAsync(context, "add_subtitles", new { trackId = TrackId, subtitles = cues });
        await CallAsync(context, "replace_subtitles", new { trackId = TrackId, scope = "track", subtitles = cues });
        Assert.Equal(before.ColorTags, context.Editor.Snapshot.ColorTags);
        Assert.Equal(new Guid?[] { blue.Id, green.Id, red.Id, null }, context.Editor.Snapshot.Subtitles.Select(line => line.ColorTagId));
    }

    [Fact]
    public async Task IncompleteSelectionOrCollisionNeverChangesTheSourceSnapshotOrRevision()
    {
        var setup = new ProjectEditor();
        var id = setup.AddSubtitle(new(0), new(1), "Selected");
        setup.AddSubtitle(new(1), new(2), "Neighbour");
        var other = setup.AddSubtitle(new(0), new(1), "Parallel", setup.AddTrack("Other"));
        var before = setup.Snapshot;
        await using var context = new WorkspaceSessionTestContext(before);
        await context.InitializeAsync();
        var revision = context.Session.TaskInputRevision;
        var trackId = TrackId;
        var subtitles = new[] { Cue(0, 1, "Valid") };
        var subtitleIds = new[] { id };
        foreach (var args in new object[]
        {
            new { trackId, subtitles },
            new { trackId, scope = "unsupported", subtitles },
            new { trackId, scope = "track", subtitleIds, subtitles },
            new { trackId, scope = "selection", subtitles },
            new { trackId, scope = "selection", subtitleIds = Array.Empty<Guid>(), subtitles },
            new { trackId, scope = "selection", subtitleIds = new[] { id, id }, subtitles },
            new { trackId, scope = "selection", subtitleIds = new[] { id, other }, subtitles },
            new { trackId, scope = "selection", subtitleIds = new[] { id, Guid.NewGuid() }, subtitles },
            new { trackId, scope = "track", subtitles = Array.Empty<object>() },
            new { trackId, scope = "selection", subtitleIds, subtitles = new[]
                { new { start = MediaTime.Zero, end = new MediaTime(2), text = "Collides", colorTagName = "New", colorHex = "#CC0000" } } },
            new { trackId, scope = "track", subtitles = new[] { Cue(0, 2, "One"), Cue(1, 3, "Two") } }
        })
        {
            await Assert.ThrowsAsync<McpOperationException>(() => CallAsync(context, "replace_subtitles", args));
            Assert.Same(before, context.Editor.Snapshot);
            Assert.Equal(revision, context.Session.TaskInputRevision);
            Assert.False(context.Editor.CanUndo);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreparedReplacementCannotCommitAfterCancellationOrAnotherEdit(bool cancel)
    {
        var setup = new ProjectEditor();
        var id = setup.AddSubtitle(new(0), new(1), "Source");
        var before = setup.Snapshot;
        await using var context = new WorkspaceSessionTestContext(before);
        await context.InitializeAsync();
        using var cancellation = new CancellationTokenSource();
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = context.Session.ApplyPreparedMcpProjectEditAsync("Tasks.CreateSubtitleClips", "Replace subtitles", async _ =>
        {
            var result = ProjectEditingOperations.PrepareSubtitleBatch(before, TrackId, [id], [new(new(0), new(2), "Pending")]);
            prepared.SetResult();
            await resume.Task;
            return result.Document;
        }, before, cancellation.Token);
        try
        {
            await prepared.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (cancel)
            {
                cancellation.Cancel();
            }
            else
            {
                context.Editor.UpdateSubtitle(id, line => line with { Text = "Concurrent" });
            }
        }
        finally
        {
            resume.SetResult();
        }

        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<McpOperationException>(() => task);
            Assert.Equal("project_changed", failure.Code);
            Assert.Equal("Concurrent", Assert.Single(context.Editor.Snapshot.Subtitles).Text);
            Assert.True(context.Editor.Undo());
        }
        Assert.Same(before, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    private static ProjectDocument WithFade(ProjectDocument document, Guid id) =>
        ProjectEditingOperations.AddEffectInstances(document, [id], "Fade", """
            effect "fade" version 3
            short-clip compress
            scope clip current
                segment hold flex 1
                    at 0 opacity factor(0.5)
                    at 1 opacity factor(0.5)
                end
            end
            """);

    private static object Cue(int from, int to, string text) => new { start = new MediaTime(from), end = new MediaTime(to), text };

    private static Task<McpToolResult> CallAsync(WorkspaceSessionTestContext context, string tool, object arguments) =>
        new McpProjectTools().ExecuteAsync(context.Session, tool, JsonSerializer.SerializeToElement(arguments, McpJson.Options), CancellationToken.None);
}

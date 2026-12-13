using AegiNext.Core.Projects;

namespace AegiNext.Application.Tests;

public sealed class SubtitleBatchEditingTests
{
    [Fact]
    public void RebuildUsesCurrentTrackDefaultsWithoutReportingInheritedStylesAsLosses()
    {
        var track = ProjectTrack.Default with
        {
            StylePresetId = Guid.NewGuid(), StylePresetName = "Dialogue", DefaultStyle = new() { Bold = true }
        };
        var setup = new ProjectEditor(new() { Tracks = [track] });
        var oldId = setup.AddSubtitle(new(0), new(2), "Old");
        var before = setup.Snapshot;
        var source = before with { Layers = [before.Layers[0] with { Id = Guid.NewGuid() }] };

        var batch = ProjectEditingOperations.PrepareSubtitleBatch(source, track.Id, [oldId],
            [new(new(0), new(2), "New")]);

        var line = Assert.Single(batch.Document.Subtitles);
        Assert.Equal(track.DefaultStyle, line.Style);
        Assert.Equal(track.StylePresetId, line.StylePresetId);
        Assert.Empty(batch.Losses);
        Assert.NotEqual(oldId, line.Id);
        Assert.Equal(line.Id, Assert.Single(batch.SubtitleIds));
        Assert.Equal(line.Id, Assert.Single(batch.Document.Layers).SubtitleId);
    }

    [Fact]
    public void CustomizedClipPropertiesAreIncludedInConversionDiagnostics()
    {
        var setup = new ProjectEditor();
        var id = setup.AddSubtitle(new(0), new(1), "Source");
        setup.UpdateLayer(id, layer => layer with
        {
            Name = "Special", Fill = SceneColor.Black, Stroke = SceneColor.White, StrokeWidth = 2,
            Opacity = 0.4, Transform = new() { Rotation = 45 }
        });
        var result = ProjectEditingOperations.PrepareSubtitleBatch(setup.Snapshot, ProjectTrack.DEFAULT_TRACK_ID,
            [id], [new(new(0), new(1), "New")]);
        var loss = Assert.Single(result.Losses);
        Assert.Contains("clipName", loss.Fields);
        Assert.Contains("clipPaint", loss.Fields);
        Assert.Contains("clipAppearance", loss.Fields);
    }

    [Fact]
    public void ColorLossIsCheckedForEveryPartOfAResegmentedCue()
    {
        var setup = new ProjectEditor();
        var id = setup.AddSubtitle(new(0), new(4), "AB");
        setup.ApplySubtitleColorTag([id], new() { Name = "Review", ColorHex = "#AA0000" });
        var before = setup.Snapshot;
        var first = new SubtitleBatchCue(new(0), new(2), "A", ColorTagName: "Review");
        var second = new SubtitleBatchCue(new(2), new(4), "B");
        var trackId = ProjectTrack.DEFAULT_TRACK_ID;
        var partial = ProjectEditingOperations.PrepareSubtitleBatch(before, trackId, [id], [second, first]);

        var loss = Assert.Single(partial.Losses);
        Assert.Equal(id, loss.SubtitleId);
        Assert.Equal("colorTagId", Assert.Single(loss.Fields));
        var complete = ProjectEditingOperations.PrepareSubtitleBatch(before, trackId, [id],
            [second with { ColorTagName = "Review" }, first]);
        Assert.Empty(complete.Losses);
        Assert.All(complete.Document.Subtitles, line => Assert.Equal(before.ColorTags[0].Id, line.ColorTagId));
    }

    [Fact]
    public void SharedDefinitionsAreImportedOnceAndCancellationLeavesHistoryUnchanged()
    {
        var editor = new ProjectEditor();
        var before = editor.Snapshot;
        var cue = new SubtitleBatchCue(new(0), new(1), "A", ColorTagName: "Review", ColorHex: "#aabbcc");
        var second = new SubtitleBatchCue(new(1), new(2), "B", ColorTagName: "Review", ColorHex: "#AABBCC");
        var trackId = ProjectTrack.DEFAULT_TRACK_ID;
        Assert.Throws<OperationCanceledException>(() => editor.Apply("Cancelled", document =>
            ProjectEditingOperations.PrepareSubtitleBatch(document, trackId, [], [cue, second], new(true)).Document));
        Assert.False(editor.CanUndo);
        Assert.Same(before, editor.Snapshot);
        var batch = ProjectEditingOperations.PrepareSubtitleBatch(before, trackId, [], [cue, second]);
        var tag = Assert.Single(batch.Document.ColorTags);
        Assert.Equal("#AABBCC", tag.ColorHex);
        Assert.All(batch.Document.Subtitles, line => Assert.Equal(tag.Id, line.ColorTagId));
    }
}

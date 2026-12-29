using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Tests;

public sealed class ProjectSpeakerTests
{
    [Theory]
    [InlineData(20)]
    [InlineData(21)]
    public void ExistingProjectOpensWithUnassignedSpeakers(int version)
    {
        var editor = new ProjectEditor();
        editor.AddSubtitle(new(1), new(2), "既有台词");
        var json = JsonNode.Parse(ProjectStore.Serialize(editor.Snapshot))!.AsObject();
        Assert.False(json.ContainsKey("speakers"));
        json["version"] = version;

        var opened = ProjectStore.Deserialize(JsonSerializer.SerializeToUtf8Bytes(json));

        Assert.Equal(ProjectDocument.CURRENT_VERSION, opened.Version);
        Assert.Empty(opened.Speakers);
        Assert.Null(Assert.Single(opened.Subtitles).SpeakerId);
        Assert.Null(Assert.Single(opened.Tracks).SpeakerId);
    }

    [Fact]
    public void OverlappingSpeakersRoundTripAndPartialApplicationsReuseOnlyAvailableLanes()
    {
        var first = new ProjectSpeaker { Name = "灯", Color = "#445566" };
        var second = new ProjectSpeaker { Name = "爱音" };
        var left = new SubtitleLine { Start = new(1), End = new(4), Text = "甲", SpeakerId = first.Id };
        var right = left with { Id = Guid.NewGuid(), SpeakerId = second.Id, Text = "乙" };
        var project = ProjectEditingOperations.AddSpeakerSubtitles(new(), [first, second], [left, right]);
        var sameSpeakerOverlap = left with { Id = Guid.NewGuid(), Start = new(2), Text = "插话" };
        var adjacent = left with { Id = Guid.NewGuid(), Start = new(4), End = new(5), Text = "继续" };
        var added = ProjectEditingOperations.AddSpeakerSubtitles(project, [first], [left, sameSpeakerOverlap, adjacent]);

        var loaded = ProjectStore.Deserialize(ProjectStore.Serialize(added));

        Assert.Equal(4, loaded.Subtitles.Length);
        Assert.Equal(2, loaded.Speakers.Length);
        Assert.Equal(first, loaded.Speakers.Single(item => item.Id == first.Id));
        Assert.Equal(2, loaded.Tracks.Count(track => track.SpeakerId == first.Id));
        Assert.Single(loaded.Tracks, track => track.SpeakerId == second.Id);
        var layers = loaded.Layers.ToDictionary(item => item.Id);
        Assert.NotEqual(layers[left.Id].TrackId, layers[right.Id].TrackId);
        Assert.NotEqual(layers[left.Id].TrackId, layers[sameSpeakerOverlap.Id].TrackId);
        Assert.Equal(layers[left.Id].TrackId, layers[adjacent.Id].TrackId);
        Assert.Throws<InvalidDataException>(() => ProjectValidator.Validate(loaded with { Speakers = [second] }));
    }

    [Fact]
    public void ExplicitReviewMovesTrackAndPreservesTimingAndStyledGraphemesAndSupportsUndo()
    {
        var original = new ProjectSpeaker { Name = "A" };
        var corrected = new ProjectSpeaker { Name = "B" };
        var line = new SubtitleLine { Start = new(3), End = new(7), Text = "🎵なら", SpeakerId = original.Id };
        var editor = new ProjectEditor();
        editor.Apply("import", project => ProjectEditingOperations.AddSpeakerSubtitles(project, [original], [line]));
        editor.Apply("style", project => ProjectEditingOperations.ApplySubtitleInlineStyle(project, line.Id, 0, 2, new() { Bold = true }));
        var before = editor.Snapshot;
        editor.Apply("review", project => ProjectEditingOperations.ReviewSpeakerSubtitle(project, line.Id, corrected, "🎵から"));

        var after = Assert.Single(editor.Snapshot.Subtitles);
        Assert.Equal(corrected.Id, after.SpeakerId);
        Assert.Equal("🎵から", after.Text);
        Assert.Equal(line.Start, after.Start);
        Assert.Equal(line.End, after.End);
        Assert.NotEqual(before.Layers[0].TrackId, editor.Snapshot.Layers[0].TrackId);
        Assert.Equal(corrected.Id, editor.Snapshot.Tracks.Single(track => track.Id == editor.Snapshot.Layers[0].TrackId).SpeakerId);
        Assert.Equal(before.Subtitles[0].InlineSpans, after.InlineSpans);
        Assert.True(editor.Undo());
        Assert.Same(before, editor.Snapshot);
    }

    [Fact]
    public void CorrectionAllocatesAnOverflowTrackThenReusesItAtAdjacentBoundaries()
    {
        var a = new ProjectSpeaker { Name = "A" };
        var b = new ProjectSpeaker { Name = "B" };
        var first = new SubtitleLine { Start = new(1), End = new(3), SpeakerId = a.Id };
        var next = new SubtitleLine { Start = new(3), End = new(5), SpeakerId = a.Id };
        var busy = new SubtitleLine { Start = new(0), End = new(6), SpeakerId = b.Id };
        var project = ProjectEditingOperations.AddSpeakerSubtitles(new(), [a, b], [first, next, busy]);
        project = ProjectEditingOperations.ReviewSpeakerSubtitle(project, first.Id, b);
        project = ProjectEditingOperations.ReviewSpeakerSubtitle(project, next.Id, b);
        var clips = project.Layers.ToDictionary(layer => layer.Id);
        Assert.Equal(2, project.Tracks.Count(track => track.SpeakerId == b.Id));
        Assert.NotEqual(clips[busy.Id].TrackId, clips[first.Id].TrackId);
        Assert.Equal(clips[first.Id].TrackId, clips[next.Id].TrackId);
        Assert.Same(project, ProjectEditingOperations.ReviewSpeakerSubtitle(project, next.Id, b));
        ProjectValidator.Validate(project);
    }

    [Fact]
    public void RoleIdentitySurvivesMovePasteAfterUndoAndProjectMerge()
    {
        var role = new ProjectSpeaker { Name = "访客" };
        var line = new SubtitleLine { Start = new(1), End = new(3), Text = "こんにちは", SpeakerId = role.Id };
        var original = new ProjectDocument();
        var project = ProjectEditingOperations.AddSpeakerSubtitles(original, [role], [line]);
        var moved = ProjectEditingOperations.MoveSubtitleToTrack(project, line.Id, ProjectTrack.DEFAULT_TRACK_ID);
        var clip = ProjectEditingOperations.CaptureClips(moved, [line.Id], line.Id);
        var pasted = ProjectEditingOperations.PasteClips(original, clip, new(5), ProjectTrack.DEFAULT_TRACK_ID).Document;
        Assert.Equal(role, Assert.Single(pasted.Speakers));
        Assert.Equal(role.Id, Assert.Single(pasted.Subtitles).SpeakerId);
        var local = role with { Name = "工程命名" };
        var merged = ProjectEditingOperations.MergeProjects(new() { Speakers = [local] }, [new(project, "第 1 段", "/source")]).Document;
        Assert.Equal(local, Assert.Single(merged.Speakers));
        Assert.Equal(role.Id, Assert.Single(merged.Subtitles).SpeakerId);
        Assert.Single(merged.Tracks, track => track.SpeakerId == role.Id);
    }

    [Fact]
    public async Task ConcurrentReferenceRegistrationDeduplicatesAndCapturedAudioSurvivesProfileRemoval()
    {
        using var temporary = new TemporaryProjectDirectory();
        var root = Path.Combine(temporary.Path, "library");
        var role = new ProjectSpeaker { Name = "独讲" };
        var fileA = Path.Combine(temporary.Path, "a.wav");
        var fileB = Path.Combine(temporary.Path, "b.wav");
        await File.WriteAllBytesAsync(fileA, [1, 2, 3]);
        await File.WriteAllBytesAsync(fileB, [1, 2, 4]);
        var library = new SpeakerVoiceLibrary(root);
        await Task.WhenAll(library.RegisterAsync(role, fileA), new SpeakerVoiceLibrary(root).RegisterAsync(role, fileA),
            library.RegisterAsync(role, fileB));
        var snapshot = await library.CaptureAsync(Path.Combine(temporary.Path, "analysis"));
        Assert.Equal(2, snapshot.Count);
        Assert.All(snapshot, sample => Assert.Equal(role, sample.Speaker));
        await library.RemoveAsync(role.Id);
        Assert.Empty(library.ReadProfiles());
        Assert.All(snapshot, sample => Assert.Equal(3, new FileInfo(sample.AudioPath).Length));
        Assert.Empty(Directory.EnumerateDirectories(root));
    }
}

using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class McpSpeakerToolTests
{
    [Fact]
    public void OverlapsReportOnlyOtherSimultaneouslyActiveSpeakers()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var first = Turn(a, 0, 3);
        var same = Turn(a, 1, 2);
        var overlapping = Turn(b, 1, 4);
        var last = Turn(c, 3, 5);
        var touching = Turn(a, 5, 6);
        var unassigned = Turn(Guid.Empty, 1, 6);
        var partners = McpMediaTools.FindOverlapPartners([last, touching, unassigned, overlapping, same, first]);

        Assert.Equal([b], partners[first.Id]);
        Assert.Equal([b], partners[same.Id]);
        Assert.True(partners[overlapping.Id].SetEquals([a, c]));
        Assert.Equal([b], partners[last.Id]);
        Assert.False(partners.ContainsKey(touching.Id));
        Assert.False(partners.ContainsKey(unassigned.Id));
    }

    [Fact]
    public void SpeakerAnalysisAdvertisesAnOptionalTimingResultUuid()
    {
        var tool = Assert.Single(McpMediaTools.Definitions, item => item.Name == "run_speaker_analysis");
        var schema = tool.InputSchema;
        var properties = schema.GetProperty("properties");
        var timingResultId = properties.GetProperty("timingResultId");
        Assert.False(properties.GetProperty("transcribe").GetProperty("default").GetBoolean());
        Assert.False(properties.TryGetProperty("language", out _));
        Assert.False(properties.TryGetProperty("targetRoleIds", out _));
        Assert.Equal(1, properties.GetProperty("expectedSpeakerCount").GetProperty("minimum").GetInt32());
        Assert.Equal("uuid", properties.GetProperty("rosterRoleIds").GetProperty("items").GetProperty("format").GetString());
        Assert.True(properties.GetProperty("extractOverlaps").GetProperty("deprecated").GetBoolean());

        Assert.Equal("string", timingResultId.GetProperty("type").GetString());
        Assert.Equal("uuid", timingResultId.GetProperty("format").GetString());
        Assert.False(schema.TryGetProperty("required", out var required) &&
            required.EnumerateArray().Any(field => field.GetString() == "timingResultId"));
    }

    [Theory]
    [InlineData("""{"expectedSpeakerCount":0}""")]
    [InlineData("""{"expectedSpeakerCount":2.5}""")]
    [InlineData("""{"rosterRoleIds":"bad"}""")]
    [InlineData("""{"rosterRoleIds":["00000000-0000-0000-0000-000000000000"]}""")]
    [InlineData("""{"rosterRoleIds":["12345678-0000-0000-0000-000000000000","12345678-0000-0000-0000-000000000000"]}""")]
    [InlineData("""{"targetRoleIds":[]}""")]
    [InlineData("""{"extractOverlaps":true}""")]
    public async Task InvalidOrLegacySpeakerOptionsCannotStartAnalysis(string json)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var error = await Assert.ThrowsAsync<McpOperationException>(() =>
            new McpMediaTools().ExecuteAsync(context.Session, "run_speaker_analysis", McpJson.Schema(json), CancellationToken.None));
        Assert.Equal("invalid_arguments", error.Code);
        Assert.False(context.Session.IsSpeakerAnalysisRunning);
        Assert.Null(context.Session.SpeakerPreview);
    }

    [Fact]
    public void SpeakerEvidenceAndIndependentTranscriptionAreReadOnlyWhileGroupReviewIsAMutation()
    {
        var tools = McpMediaTools.Definitions;
        var evidence = Assert.Single(tools, item => item.Name == "get_speaker_evidence");
        Assert.True(evidence.ReadOnly);
        var review = Assert.Single(tools, item => item.Name == "review_speaker_group");
        Assert.False(review.ReadOnly);
        var result = Assert.Single(tools, item => item.Name == "get_speaker_result");
        foreach (var tool in new[] { evidence, review, result })
        {
            var fields = tool.InputSchema.GetProperty("properties");
            Assert.Equal("uuid", fields.GetProperty("groupId").GetProperty("format").GetString());
            Assert.Equal("uuid", fields.GetProperty("identityId").GetProperty("format").GetString());
        }
        Assert.Equal(["resultId", "speakerId"],
            review.InputSchema.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
        var transcribe = Assert.Single(tools, item => item.Name == "transcribe_clip");
        Assert.True(transcribe.ReadOnly);
        Assert.True(transcribe.LongRunning);
        var properties = transcribe.InputSchema.GetProperty("properties");
        Assert.Equal("uuid", properties.GetProperty("resultId").GetProperty("format").GetString());
        Assert.Equal("uuid", properties.GetProperty("turnId").GetProperty("format").GetString());
        Assert.Equal(["original", "target"], properties.GetProperty("source").GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task SavedSpeakersCanBeQueriedAndCorrectedWithoutAnAnalysisCache()
    {
        var a = new ProjectSpeaker { Name = "A" };
        var b = new ProjectSpeaker { Name = "B" };
        var line = new SubtitleLine { Start = new(2), End = new(3), Text = "台词", SpeakerId = a.Id };
        var initial = ProjectEditingOperations.AddSpeakerSubtitles(new(), [a, b], [line]);
        await using var context = new WorkspaceSessionTestContext(initial);
        await context.InitializeAsync();
        var project = new McpProjectTools();
        Task<McpToolResult> Call(string name, object args) => project.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);

        var roles = await Call("list_project_speakers", new { });
        Assert.Equal(2, roles.Data.GetProperty("speakers").GetArrayLength());
        await Call("set_subtitle_speaker", new { subtitleId = line.Id, speakerId = b.Id });
        var trackId = context.Session.ClipIndex.GetSubtitleTrackId(line.Id);
        Assert.Equal(b.Id, context.Editor.Snapshot.Tracks.Single(track => track.Id == trackId).SpeakerId);
        var oldRole = await Call("list_subtitles", new { speakerId = a.Id });
        Assert.Equal(0, oldRole.Data.GetProperty("total").GetInt32());
        var newRole = await Call("list_subtitles", new { speakerId = b.Id });
        Assert.Equal(b.Id, newRole.Data.GetProperty("subtitles")[0].GetProperty("speakerId").GetGuid());
        Assert.True(context.Editor.Undo());
        Assert.Equal(a.Id, context.Editor.Snapshot.Subtitles.Single().SpeakerId);
        var missing = await Assert.ThrowsAsync<McpOperationException>(() => new McpMediaTools().ExecuteAsync(context.Session,
            "get_speaker_result", McpJson.Schema("{}"), CancellationToken.None));
        Assert.Equal("speaker_result_unavailable", missing.Code);
    }

    [Fact]
    public async Task RosterIncludesAllLibraryRolesAndManualAttributionKeepsItsProjectCopy()
    {
        var line = new SubtitleLine { Start = new(2), End = new(3), Text = "台词" };
        var document = ProjectEditingOperations.CreateSubtitleClips(new(), [line], ProjectTrack.DEFAULT_TRACK_ID);
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var application = context.Session.ApplicationContext;
        await application.Initialization;
        var library = application.EffectLibrary;
        var role = await library.CreateVoiceAsync(new() { Name = "Original role" });
        var project = new McpProjectTools();
        Task<McpToolResult> Call(string name, object args) => project.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);

        Assert.Equal(role.Id, Assert.Single((await Call("list_speaker_profiles", new { })).Data
            .GetProperty("profiles").EnumerateArray()).GetProperty("id").GetGuid());
        await Call("set_subtitle_speaker", new { subtitleId = line.Id, speakerId = role.Id });
        Assert.Equal(role, Assert.Single(context.Editor.Snapshot.Speakers));
        var shortPath = Path.Combine(context.DirectoryPath, "short-reference.wav");
        SpeakerWaveFile.Write(shortPath, new float[2 * SpeakerWaveFile.SAMPLE_RATE]);
        await library.RegisterVoiceSampleAsync(role, shortPath, requireExisting: true);
        Assert.Equal(new MediaTime(2), Assert.Single(Assert.Single(library.Snapshot.Voices).Samples).Duration);
        Assert.Equal(role.Id, Assert.Single((await Call("list_speaker_profiles", new { })).Data
            .GetProperty("profiles").EnumerateArray()).GetProperty("id").GetGuid());

        var path = Path.Combine(context.DirectoryPath, "reference.wav");
        SpeakerWaveFile.Write(path, new float[3 * SpeakerWaveFile.SAMPLE_RATE]);
        await library.RegisterVoiceSampleAsync(role, path, requireExisting: true);
        var eligible = Assert.Single((await Call("list_speaker_profiles", new { })).Data.GetProperty("profiles").EnumerateArray());
        Assert.Equal(role.Id, eligible.GetProperty("id").GetGuid());

        var sample = Assert.Single(Assert.Single(library.Snapshot.Voices).Samples, sample => sample.Duration == new MediaTime(3));
        await library.RenameVoiceAsync(role.Id, "Library name");
        await library.RemoveVoiceSampleAsync(role.Id, sample.Sha256);
        Assert.Equal(role.Id, Assert.Single((await Call("list_speaker_profiles", new { })).Data
            .GetProperty("profiles").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal("Library name", Assert.Single(context.Session.SpeakerProfiles).Name);
        Assert.Equal(role, Assert.Single(context.Editor.Snapshot.Speakers));
        Assert.Equal(role.Id, Assert.Single(context.Editor.Snapshot.Subtitles).SpeakerId);
    }

    private static SpeakerTurnPreview Turn(Guid speakerId, int start, int end) =>
        new(Guid.NewGuid(), speakerId, new(start), new(end), string.Empty, false, null, false, 0);
}

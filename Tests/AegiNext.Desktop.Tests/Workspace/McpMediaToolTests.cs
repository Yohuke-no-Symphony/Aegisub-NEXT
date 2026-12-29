using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Inference;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Koumori;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Tests.Rendering;
using AegiNext.Desktop.Tests.Updates;
using AegiNext.Desktop.Workspace;
using AegiNext.Inference;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Preview;
using AegiNext.Media.Processes;
using AegiNext.Media.Probing;
using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class McpMediaToolTests
{
    [Theory]
    [InlineData(1663, 30, 55_433_333)]
    [InlineData(2, 3, 666_666)]
    public async Task BindingAndDetailsExposeTheSameUsableMediaLimit(int numerator, int denominator, long limit)
    {
        var duration = new MediaTime(numerator, denominator);
        await using var context = new WorkspaceSessionTestContext(controllerFactory: update => new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, MediaTime.Zero, duration, null, 160, 90)),
            (_, _) => new(_ => new PreviewTestSource(7, 0, 100, 200)),
            () => new PreviewTestConverter(), DispatchAsync, update));
        await context.InitializeAsync();
        var tools = new McpProjectTools();
        async Task<JsonElement> DetailsAsync() => (await tools.ExecuteAsync(context.Session, "get_project_details",
            McpJson.Schema("{}"), CancellationToken.None)).Data;
        Assert.False((await DetailsAsync()).TryGetProperty("mediaDurationUs", out _));
        var path = Path.Combine(context.DirectoryPath, "media.mp4");
        await File.WriteAllBytesAsync(path, []);
        var bound = await tools.ExecuteAsync(context.Session, "bind_media", JsonSerializer.SerializeToElement(new { path }),
            CancellationToken.None);
        Assert.Equal(limit, bound.Data.GetProperty("mediaDurationUs").GetInt64());
        var details = await DetailsAsync();
        Assert.Equal(limit, details.GetProperty("mediaDurationUs").GetInt64());
        var exact = details.GetProperty("preview").GetProperty("duration");
        Assert.Equal(numerator, exact.GetProperty("numerator").GetInt64());
        Assert.Equal(denominator, exact.GetProperty("denominator").GetInt64());
    }

    [Fact]
    public async Task OnlyExplicitTranscriptionRangesAllowAnOvershootingEnd()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "test.mp4");
        await File.WriteAllBytesAsync(path, []);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(1663, 30), videoStream: 0, audioStream: 1);
        var tools = new McpMediaTools();
        async Task<string> FailureAsync(string tool, long start, long end)
        {
            var args = JsonSerializer.SerializeToElement(new
            {
                startTimeUs = start, endTimeUs = end, format = tool == "extract_media" ? "wav" : null
            }, McpJson.Options);
            var error = await Assert.ThrowsAsync<McpOperationException>(() =>
                tools.ExecuteAsync(context.Session, tool, args, CancellationToken.None));
            return error.Code;
        }
        Assert.Equal("invalid_arguments", await FailureAsync("extract_media", 0, 55_449_000));
        Assert.Equal("invalid_arguments", await FailureAsync("transcribe_clip", -1, 100));
        Assert.Equal("invalid_arguments", await FailureAsync("transcribe_clip", 500, 500));
        Assert.Equal("invalid_arguments", await FailureAsync("transcribe_clip", 501, 500));
        Assert.Equal("invalid_arguments", await FailureAsync("transcribe_clip", 55_433_333, 55_449_000));
        Assert.Equal("invalid_arguments", await FailureAsync("transcribe_clip", 55_449_000, 55_449_001));
        Assert.Equal("speech_model_missing", await FailureAsync("transcribe_clip", 0, 55_449_000));
        Assert.Equal("speech_model_missing", await FailureAsync("transcribe_clip", 0, 55_433_333));
    }

    [Fact]
    public async Task ReadsClipRelativeWhisperOffsetsOnProjectTimeline()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "raw.json");
        await File.WriteAllTextAsync(path, """
            {"result":{"language":"ja"},"transcription":[
               {"offsets":{"from":-20,"to":550},"text":" 桜です。 "},
               {"offsets":{"from":555,"to":2500},"text":"続き"},
               {"offsets":{"from":1400,"to":1900},"text":"outside"}
            ]}
            """);

        var transcript = await McpWhisperOutput.ReadAsync(path, new(new(2), new(13, 4)), CancellationToken.None);

        Assert.Equal("ja", transcript.Language);
        Assert.Equal(2_000_000, transcript.StartTimeUs);
        Assert.Equal(3_250_000, transcript.EndTimeUs);
        Assert.Collection(transcript.Segments,
            first => Assert.Equal((2_000_000L, 2_550_000L, "桜です。"), (first.StartTimeUs, first.EndTimeUs, first.Text)),
            second => Assert.Equal((2_555_000L, 3_250_000L, "続き"), (second.StartTimeUs, second.EndTimeUs, second.Text)));
        Assert.All(transcript.Segments, segment =>
        {
            Assert.Empty(segment.Tokens!);
            Assert.True(segment.NeedsReview);
            Assert.Contains("short_context", segment.ReviewReasons);
            Assert.Contains("probability_unavailable", segment.ReviewReasons);
        });
    }

    [Fact]
    public async Task ImportingAnUnverifiedModelLeavesTheManagedLocationEmpty()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "model.bin");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        var store = new McpSpeechModelStore(temporary.Path);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(path, null, CancellationToken.None));

        var model = Assert.IsType<McpSpeechModel>(store.ReadActiveModel());
        Assert.Equal(McpSpeechModelCatalog.Default, model);
        Assert.False(store.IsPresent(model));
        Assert.False(await store.IsVerifiedAsync(model, CancellationToken.None));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(temporary.Path)));
    }

    [Fact]
    public async Task UnavailableMediaOrTimingResultFailsWithoutPublishingFiles()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var tools = new McpMediaTools();

        var media = await Assert.ThrowsAsync<McpOperationException>(() => tools.ExecuteAsync(context.Session, "capture_frames",
            McpJson.Schema("""{"timeUs":0}"""), CancellationToken.None));
        var timing = await Assert.ThrowsAsync<McpOperationException>(() => tools.ExecuteAsync(context.Session, "get_timing_result",
            McpJson.Schema("{}"), CancellationToken.None));

        Assert.Equal("media_unavailable", media.Code);
        Assert.Equal("timing_result_unavailable", timing.Code);
        Assert.False(Directory.Exists(Path.Combine(context.DirectoryPath, "automation")));
    }

    [Fact]
    public async Task SpeakerUnknownRosterIsRejectedBeforeModelChecks()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(1), videoStream: null, audioStream: 0);
        await context.Session.ApplicationContext.Initialization;
        var args = JsonSerializer.SerializeToElement(new { rosterRoleIds = new[] { Guid.NewGuid() } }, McpJson.Options);

        var failure = await Assert.ThrowsAsync<McpOperationException>(() =>
            new McpMediaTools().ExecuteAsync(context.Session, "run_speaker_analysis", args, CancellationToken.None));

        Assert.Equal("speaker_not_found", failure.Code);
        Assert.False(context.Session.IsSpeakerAnalysisRunning);
        Assert.Null(context.Session.SpeakerPreview);
    }

    [Fact]
    public async Task SpeakerAnalysisRejectsInvalidAndUnavailableTimingIdsBeforeStartingWork()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(1), videoStream: null, audioStream: 0);
        var tools = new McpMediaTools();
        Task<McpToolResult> Analyze(object args) => tools.ExecuteAsync(context.Session, "run_speaker_analysis",
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);

        var malformed = await Assert.ThrowsAsync<McpOperationException>(() => Analyze(new { timingResultId = "bad-id" }));
        var empty = await Assert.ThrowsAsync<McpOperationException>(() => Analyze(new { timingResultId = Guid.Empty }));
        var unavailable = await Assert.ThrowsAsync<McpOperationException>(() => Analyze(
            new { timingResultId = Guid.NewGuid(), transcribe = false }));

        var deprecated = await Assert.ThrowsAsync<McpOperationException>(() => Analyze(new { transcribe = true }));
        Assert.Equal("invalid_arguments", deprecated.Code);
        Assert.Contains("transcribe_clip", deprecated.Message, StringComparison.Ordinal);

        Assert.Equal("invalid_arguments", malformed.Code);
        Assert.Equal("invalid_arguments", empty.Code);
        Assert.Equal("timing_result_unavailable", unavailable.Code);
        Assert.False(context.Session.IsSpeakerAnalysisRunning);
    }

    [Fact]
    public async Task SpeakerResultKeepsUnassignedTurnsAndReportsOverlapScoresOnTheProjectClock()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(1), videoStream: null, audioStream: 0);
        var speaker = new ProjectSpeaker { Name = "Speaker" };
        var assigned = new SpeakerTurnPreview(Guid.NewGuid(), speaker.Id, new(1, 10), new(6, 10),
            "台詞", false, null, false, 0);
        var unassigned = new SpeakerTurnPreview(Guid.NewGuid(), Guid.Empty, new(4, 10), new(9, 10),
            "歌詞", true, null, false, 1)
        {
            OverlapEvidence = [new(4800, 8000, .95, 1, true, [new(speaker.Id, null, .75, .625)])]
        };
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(1, 10), new(1), [speaker], [assigned, unassigned])
        {
            TimingMode = "koumori_joint"
        };
        InstallSpeakerPreview(context.Session, preview);
        var tools = new McpMediaTools();
        Task<McpToolResult> Call(string name, object args) => tools.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);
        var original = context.Editor.Snapshot;

        var page = (await Call("get_speaker_result", new { resultId = preview.ResultId, offset = 1, limit = 1 })).Data;
        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("koumori_joint", page.GetProperty("timingMode").GetString());
        Assert.False(page.TryGetProperty("timingFallbackReason", out _));
        Assert.Equal(speaker.Id, Assert.Single(page.GetProperty("speakers").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Equal(unassigned.Id, item.GetProperty("turnId").GetGuid());
        Assert.Equal(Guid.Empty, item.GetProperty("speakerId").GetGuid());
        Assert.Equal(400_000, item.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(900_000, item.GetProperty("endTimeUs").GetInt64());
        Assert.True(item.GetProperty("needsReview").GetBoolean());
        Assert.Empty(item.GetProperty("overlapsWith").EnumerateArray());

        var evidence = (await Call("get_speaker_evidence", new { resultId = preview.ResultId, turnId = unassigned.Id })).Data;
        var window = Assert.Single(evidence.GetProperty("overlapEvidence").EnumerateArray());
        Assert.Equal(400_000, window.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(600_000, window.GetProperty("endTimeUs").GetInt64());
        Assert.True(window.GetProperty("uniqueTarget").GetBoolean());
        var candidate = Assert.Single(window.GetProperty("candidates").EnumerateArray());
        Assert.Equal(speaker.Id, candidate.GetProperty("speakerId").GetGuid());
        Assert.Equal(.75, candidate.GetProperty("sond").GetDouble());
        Assert.Equal(.625, candidate.GetProperty("cam").GetDouble());

        var unassignedPage = (await Call("get_speaker_result", new { resultId = preview.ResultId, speakerId = Guid.Empty })).Data;
        Assert.Equal(1, unassignedPage.GetProperty("total").GetInt32());
        Assert.Equal(unassigned.Id, Assert.Single(unassignedPage.GetProperty("items").EnumerateArray()).GetProperty("turnId").GetGuid());

        var filtered = (await Call("get_speaker_result", new { resultId = preview.ResultId, overlapWithSpeakerId = speaker.Id })).Data;
        Assert.Equal(0, filtered.GetProperty("total").GetInt32());
        var emptyPartner = await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("get_speaker_result", new { resultId = preview.ResultId, overlapWithSpeakerId = Guid.Empty }));
        Assert.Equal("invalid_arguments", emptyPartner.Code);
        var apply = await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("apply_speaker_result", new { resultId = preview.ResultId, turnIds = new[] { unassigned.Id } }));
        Assert.Equal("speaker_review_required", apply.Code);
        Assert.Same(original, context.Editor.Snapshot);
    }

    [Fact]
    public async Task SpeakerEvidenceIsScopedAndGroupReviewSkipsIndividualCorrectionsAndSavedTurns()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[8 * SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(8), videoStream: null, audioStream: 0);
        var a = new ProjectSpeaker { Name = "A" };
        var b = new ProjectSpeaker { Name = "B" };
        var resultId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var first = new SpeakerTurnPreview(Guid.NewGuid(), a.Id, new(1), new(2), "", false, null, false, 0) { GroupId = groupId };
        var weak = new SpeakerTurnPreview(Guid.NewGuid(), a.Id, new(2), new(5), "", false, "speaker_identity_uncertain", false, 1)
        {
            GroupId = groupId, SuggestedSpeakerId = b.Id, EvidenceCount = 2, EvidenceSamples = 48000,
            SampleEvidence = [new(b.Id, 0, 0.66, 0.72)],
            LocalCandidates = [new(b.Id, "B", 0.68, 0.69, 3, 3)],
            Candidates = [new(b.Id, "B", 0.62, 0.66, 2, 3), new(a.Id, "A", 0.59, 0.61, 1, 2)]
        };
        var manual = first with { Id = Guid.NewGuid(), Start = new(5), End = new(6), SourceIndex = 2 };
        var outside = weak with { Id = Guid.NewGuid(), GroupId = Guid.NewGuid(), Start = new(6), End = new(7), SourceIndex = 3 };
        var preview = new SpeakerAnalysisPreview(resultId, MediaTime.Zero, new(8), [a, b], [first, weak, manual, outside]);
        InstallSpeakerPreview(context.Session, preview);
        var tools = new McpMediaTools();
        Task<McpToolResult> Call(string name, object args) => tools.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);

        var rows = (await Call("get_speaker_result", new { resultId, groupId, offset = 1, limit = 1 })).Data;
        Assert.Equal(3, rows.GetProperty("total").GetInt32());
        var row = Assert.Single(rows.GetProperty("items").EnumerateArray());
        Assert.Equal(groupId, row.GetProperty("groupId").GetGuid());
        Assert.Equal(b.Id, row.GetProperty("suggestedSpeakerId").GetGuid());
        Assert.False(row.TryGetProperty("confirmedSpeakerId", out _));
        Assert.False(row.GetProperty("canApply").GetBoolean());
        var evidence = (await Call("get_speaker_evidence", new { resultId, turnId = weak.Id })).Data;
        Assert.Equal(groupId, evidence.GetProperty("groupId").GetGuid());
        Assert.Equal(3_000_000, evidence.GetProperty("evidenceDurationUs").GetInt64());
        Assert.Equal(2, evidence.GetProperty("evidenceCount").GetInt32());
        Assert.Equal(2, evidence.GetProperty("candidates").GetArrayLength());
        Assert.Equal(2, evidence.GetProperty("candidates")[0].GetProperty("supportingSamples").GetInt32());
        Assert.Equal(0.72, evidence.GetProperty("sampleEvidence")[0].GetProperty("peerScore").GetDouble());
        Assert.Equal(0.68, evidence.GetProperty("localCandidates")[0].GetProperty("score").GetDouble());
        Assert.Equal([first.Id, manual.Id], evidence.GetProperty("neighbors").EnumerateArray().Select(item => item.GetProperty("turnId").GetGuid()));
        var group = (await Call("get_speaker_evidence", new { resultId, groupId })).Data;
        Assert.Equal(weak.Id, group.GetProperty("representatives")[0].GetProperty("turnId").GetGuid());
        Assert.Same(preview, context.Session.SpeakerPreview);
        Assert.Equal("invalid_arguments", (await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("get_speaker_evidence", new { resultId, groupId, turnId = first.Id }))).Code);
        Assert.Equal("speaker_group_missing", (await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("get_speaker_evidence", new { resultId, groupId = Guid.NewGuid() }))).Code);

        await Call("apply_speaker_result", new { resultId, turnIds = new[] { first.Id } });
        await Call("review_speaker_turn", new { resultId, turnId = manual.Id, speakerId = a.Id, text = "人工校正" });
        var review = (await Call("review_speaker_group", new { resultId, groupId, speakerId = b.Id })).Data;
        Assert.Equal(1, review.GetProperty("updatedCount").GetInt32());
        Assert.Equal(2, review.GetProperty("skippedCount").GetInt32());
        var current = context.Session.GetSpeakerPreview(resultId);
        Assert.Equal(a.Id, current.Turns[0].SpeakerId);
        Assert.Equal(b.Id, current.Turns[1].SpeakerId);
        Assert.Equal(a.Id, current.Turns[2].SpeakerId);
        Assert.True(current.Turns[2].IsIndividuallyReviewed);
        Assert.True(current.Turns[3].NeedsReview);
        var before = context.Editor.Snapshot;
        var applied = (await Call("apply_speaker_result", new { resultId })).Data;
        Assert.Equal(2, applied.GetProperty("appliedCount").GetInt32());
        var lines = context.Editor.Snapshot.Subtitles;
        Assert.Contains(lines, line => line.Id == weak.Id && line.Text == "" && line.SpeakerId == b.Id);
        Assert.Contains(lines, line => line.Id == manual.Id && line.Text == "人工校正" && line.SpeakerId == a.Id);
        Assert.DoesNotContain(lines, line => line.Id == outside.Id);
        Assert.Equal(0, (await Call("apply_speaker_result", new { resultId })).Data.GetProperty("appliedCount").GetInt32());
        var savedPath = Path.Combine(temporary.Path, "speakers.aegn");
        await ProjectStore.SaveAsync(context.Editor.Snapshot, savedPath);
        var reopened = await ProjectStore.LoadAsync(savedPath);
        Assert.Contains(reopened.Subtitles, line => line.Id == weak.Id && line.Text == "" && line.SpeakerId == b.Id);
        Assert.Contains(reopened.Subtitles, line => line.Id == manual.Id && line.Text == "人工校正" && line.SpeakerId == a.Id);
        Assert.Contains(reopened.Tracks, track => track.SpeakerId == b.Id);
        Assert.True(context.Editor.Undo());
        Assert.Same(before, context.Editor.Snapshot);
    }

    [Fact]
    public async Task SpeakerIdentityKeepsOriginalGroupsAndCandidateLinksAndProtectsConflictingTurns()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[8 * SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(8), videoStream: null, audioStream: 0);
        var role = new ProjectSpeaker { Name = "A" };
        var resultId = Guid.NewGuid();
        var timingResultId = Guid.NewGuid();
        var output = Directory.CreateDirectory(Path.Combine(temporary.Path, "analysis"));
        using var analysis = new SpeakerAnalysisResult(resultId, 0, 8_000_000, output.FullName,
            [
                new("speaker-4", null, "", null) { IdentityIndex = 3, SuggestedSpeakerId = role.Id },
                new("speaker-8", null, "", null)
                {
                    IdentityIndex = 3, SuggestedSpeakerId = role.Id, IdentitySource = "suggestion",
                    VideoEvidence = [new(5, role.Id, 0.68, 2), new(1, role.Id, 0.65, 1)]
                },
                new("speaker-6", role.Id, role.Name, 0.83) { IdentityIndex = 5 },
                new("speaker-9", null, "", null)
            ],
            [
                new(0, "speaker-8", 0, 16000, new(0), new(1), false, null, null)
                    { CandidateIndices = [12], TimingReason = "koumori" },
                new(1, "speaker-4", 16000, 32000, new(1), new(2), false, null, null),
                new(2, "speaker-4", 32000, 48000, new(2), new(3), false, "speaker_identity_conflict", null),
                new(3, "speaker-4", 48000, 49600, new(3), new(31, 10), false, null, null),
                new(4, "speaker-6", 64000, 96000, new(4), new(6), false, null, null),
                new(5, "speaker-9", 96000, 112000, new(6), new(7), false, null, null),
                new(6, "speaker-6", 112000, 128000, new(7), new(8), false, "speaker_identity_uncertain", null)
                    { SuggestedSpeakerId = Guid.NewGuid() }
            ])
        {
            TimingResultId = timingResultId, TimingReused = true, TimingMode = "koumori", TimingCandidates = [new(0, 16000)]
        };
        var preview = SpeakerAnalysisPreview.Create(analysis, new(new(0), new(8)), new Dictionary<Guid, ProjectSpeaker> { [role.Id] = role });
        InstallSpeakerPreview(context.Session, preview);
        var tools = new McpMediaTools();
        Task<McpToolResult> Call(string name, object args) => tools.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);

        var first = preview.Turns[0];
        var identityId = first.IdentityId;
        Assert.NotNull(identityId);
        Assert.NotEqual(first.GroupId, identityId);
        Assert.NotEqual(first.GroupId, preview.Turns[1].GroupId);
        Assert.Equal(first.SpeakerId, preview.Turns[1].SpeakerId);
        Assert.NotEqual(identityId, preview.Turns[5].IdentityId);
        Assert.False(first.CanApply);
        var reorderedDirectory = Directory.CreateDirectory(Path.Combine(temporary.Path, "reordered"));
        using var reordered = new SpeakerAnalysisResult(resultId, 0, 8_000_000, reorderedDirectory.FullName,
            analysis.Speakers.Reverse().ToArray(), analysis.Turns);
        var rebuilt = SpeakerAnalysisPreview.Create(reordered, new(new(0), new(8)), new Dictionary<Guid, ProjectSpeaker>());
        Assert.Equal(first.GroupId, rebuilt.Turns[0].GroupId);
        Assert.Equal(first.IdentityId, rebuilt.Turns[0].IdentityId);
        Assert.Equal(first.SpeakerId, rebuilt.Turns[0].SpeakerId);
        Assert.False(preview.Turns[4].CanAssignGroup(first.SpeakerId));
        var rows = (await Call("get_speaker_result", new { resultId, identityId })).Data;
        Assert.Equal(timingResultId, rows.GetProperty("timingResultId").GetGuid());
        Assert.True(rows.GetProperty("timingReused").GetBoolean());
        Assert.Equal(1, rows.GetProperty("candidateCount").GetInt32());
        Assert.Equal(7, rows.GetProperty("turnCount").GetInt32());
        Assert.Equal(4, rows.GetProperty("total").GetInt32());
        var row = rows.GetProperty("items")[0];
        Assert.Equal(identityId, row.GetProperty("identityId").GetGuid());
        Assert.Equal(12, row.GetProperty("candidateIndices")[0].GetInt32());
        Assert.Equal("koumori", row.GetProperty("timingReason").GetString());
        Assert.Equal("suggestion", row.GetProperty("identitySource").GetString());
        var evidence = (await Call("get_speaker_evidence", new { resultId, turnId = first.Id })).Data;
        var matches = evidence.GetProperty("videoEvidence");
        Assert.Equal(preview.Turns[4].GroupId, matches[0].GetProperty("groupId").GetGuid());
        Assert.Equal(preview.Turns[4].Id, matches[0].GetProperty("representatives")[0].GetProperty("turnId").GetGuid());
        Assert.True(matches[0].GetProperty("canAudition").GetBoolean());
        Assert.False(matches[1].GetProperty("canAudition").GetBoolean());
        Assert.Equal("no_surviving_turns", matches[1].GetProperty("unavailableReason").GetString());
        Assert.Empty(matches[1].GetProperty("representatives").EnumerateArray());
        var byIdentity = (await Call("get_speaker_evidence", new { resultId, identityId })).Data;
        Assert.Equal(4, byIdentity.GetProperty("memberCount").GetInt32());
        var groups = byIdentity.GetProperty("groups");
        Assert.Equal(2, groups.GetArrayLength());
        Assert.Equal(first.GroupId, groups[0].GetProperty("groupId").GetGuid());
        Assert.Equal(first.Id, groups[0].GetProperty("turnId").GetGuid());
        Assert.Equal(2, groups[0].GetProperty("videoEvidence").GetArrayLength());
        Assert.Equal(preview.Turns[1].GroupId, groups[1].GetProperty("groupId").GetGuid());
        Assert.Equal(3, groups[1].GetProperty("needsReviewCount").GetInt32());
        Assert.Contains("speaker_identity_conflict", groups[1].GetProperty("reviewReasons").EnumerateArray().Select(value => value.GetString()));
        var details = (await Call("get_speaker_evidence", new { resultId, groupId = groups[1].GetProperty("groupId").GetGuid() })).Data;
        Assert.Equal(3, details.GetProperty("memberCount").GetInt32());
        Assert.Equal("speaker_identity_conflict", preview.Turns[6].ReviewReason);
        Assert.False(preview.Turns[6].CanAssignGroup(role.Id));
        Assert.Equal("invalid_arguments", (await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("review_speaker_group", new { resultId, identityId, first.GroupId, speakerId = role.Id }))).Code);
        var review = (await Call("review_speaker_group", new { resultId, identityId, speakerId = role.Id })).Data;
        Assert.Equal(2, review.GetProperty("updatedCount").GetInt32());
        Assert.Equal(2, review.GetProperty("skippedCount").GetInt32());
        var turns = context.Session.GetSpeakerPreview(resultId).Turns;
        Assert.Equal(identityId, turns[0].IdentityId);
        Assert.Equal("manual_group", turns[1].IdentitySource);
        Assert.Equal("speaker_identity_conflict", turns[2].ReviewReason);
        Assert.False(turns[3].Assign(role.Id, individual: true).CanApply);
        Assert.False(turns[5].CanApply);
        Assert.True(turns[5].Assign(turns[5].SpeakerId, individual: true).CanApply);
    }

    [Fact]
    public async Task TranscribeTurnRejectsAmbiguousStaleAndUnavailableAudioBeforeLoadingWhisper()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(1), videoStream: null, audioStream: 0);
        var role = new ProjectSpeaker { Name = "A" };
        var resultId = Guid.NewGuid();
        var turnId = Guid.NewGuid();
        var turn = new SpeakerTurnPreview(turnId, role.Id, new(0), new(1), "", false, null, false, 0);
        var preview = new SpeakerAnalysisPreview(resultId, MediaTime.Zero, new(1), [role], [turn]);
        InstallSpeakerPreview(context.Session, preview);
        static async Task<string> Error(WorkbenchSession session, object args)
        {
            var error = await Assert.ThrowsAsync<McpOperationException>(() => new McpMediaTools().ExecuteAsync(session, "transcribe_clip",
                JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None));
            return error.Code;
        }

        Assert.Equal("invalid_arguments", await Error(context.Session, new { resultId, turnId, source = "original", startTimeUs = 0, endTimeUs = 100000 }));
        Assert.Equal("invalid_arguments", await Error(context.Session, new { resultId, turnId, source = "original", subtitleId = Guid.NewGuid() }));
        Assert.Equal("invalid_arguments", await Error(context.Session, new { resultId, turnId }));
        Assert.Equal("invalid_arguments", await Error(context.Session, new { resultId, turnId, source = "unknown" }));
        Assert.Equal("speaker_audio_unavailable", await Error(context.Session, new { resultId, turnId, source = "target" }));
        Assert.Equal("speaker_result_unavailable", await Error(context.Session, new { resultId = Guid.NewGuid(), turnId, source = "original" }));
        Assert.Equal("speaker_turn_missing", await Error(context.Session, new { resultId, turnId = Guid.NewGuid(), source = "original" }));
        Assert.Equal("speech_model_missing", await Error(context.Session, new { resultId, turnId, source = "original" }));
        Assert.Same(preview, context.Session.SpeakerPreview);
    }

    [Fact]
    public async Task SpeakerTurnAudioTracksItsAnalysisAndRejectsLateAttributionChanges()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "audio.wav");
        SpeakerWaveFile.Write(path, new float[8 * SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(8), videoStream: null, audioStream: 0);
        var role = new ProjectSpeaker { Name = "A" };
        var other = new ProjectSpeaker { Name = "B" };
        var turn = new SpeakerTurnPreview(Guid.NewGuid(), role.Id, new(4), new(5), "", true, "overlap_review", true, 0);
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(3), new(5), [role, other], [turn]);
        var directory = Directory.CreateDirectory(Path.Combine(temporary.Path, "analysis")).FullName;
        var stem = Path.Combine(directory, "stem.wav");
        SpeakerWaveFile.Write(stem, Enumerable.Repeat(0.5f, SpeakerWaveFile.SAMPLE_RATE).ToArray());
        var result = InstallSpeakerAudio(context.Session, preview, directory, stem);
        SpeakerWaveFile.Write(result.OriginalAudioPath, Enumerable.Repeat(-0.2f, 2 * SpeakerWaveFile.SAMPLE_RATE).ToArray());
        var request = new McpSpeakerAudioRequest(preview.ResultId, turn, "target");
        var target = Path.Combine(temporary.Path, "target.wav");
        await request.WriteAsync(context.Session, target, CancellationToken.None);
        var mix = Path.Combine(temporary.Path, "mix.wav");
        await (request with { Source = "original" }).WriteAsync(context.Session, mix, CancellationToken.None);
        Assert.Equal(SpeakerWaveFile.SAMPLE_RATE, new SpeakerWaveFile(target).SampleCount);
        Assert.Equal(0.5f, new SpeakerWaveFile(target).Read(0, 1)[0]);
        Assert.InRange(new SpeakerWaveFile(mix).Read(0, 1)[0], -0.21f, -0.19f);
        var tools = new McpMediaTools();
        var inline = await tools.ExecuteAsync(context.Session, "get_speaker_audio", JsonSerializer.SerializeToElement(new
        {
            preview.ResultId, TurnId = turn.Id, source = "target"
        }, McpJson.Options), CancellationToken.None);
        Assert.Equal("audio/wav", inline.Audio?.MimeType);
        Assert.Equal(await File.ReadAllBytesAsync(target), inline.Audio!.Data);
        Assert.False(inline.Data.TryGetProperty("path", out _));
        var file = await tools.ExecuteAsync(context.Session, "get_speaker_audio", JsonSerializer.SerializeToElement(new
        {
            preview.ResultId, TurnId = turn.Id, source = "original", delivery = "path"
        }, McpJson.Options), CancellationToken.None);
        Assert.Null(file.Audio);
        Assert.Equal(await File.ReadAllBytesAsync(mix), await File.ReadAllBytesAsync(file.Data.GetProperty("path").GetString()!));
        context.Session.AssignSpeakerTurn(preview.ResultId, turn.Id, other.Id);
        Assert.Equal("speaker_turn_changed", Assert.Throws<McpOperationException>(() => request.VerifyCurrent(context.Session)).Code);
        context.Session.ClearSpeakerAnalysis();
        Assert.Equal("speaker_result_unavailable", Assert.Throws<McpOperationException>(() => request.VerifyCurrent(context.Session)).Code);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void ExcerptsAdvertiseOptionalContextAndOptInAudioDelivery()
    {
        var tool = Assert.Single(McpMediaTools.Definitions, entry => entry.Name == "extract_media");
        var properties = tool.InputSchema.GetProperty("properties");
        Assert.Equal("path", properties.GetProperty("delivery").GetProperty("default").GetString());
        Assert.Contains(properties.GetProperty("delivery").GetProperty("enum").EnumerateArray(), item => item.GetString() == "inline");
        foreach (var name in new[] { "paddingBeforeUs", "paddingAfterUs" })
        {
            Assert.Equal(0, properties.GetProperty(name).GetProperty("minimum").GetInt64());
        }
    }

    [Fact]
    public async Task ExcerptsRejectInvalidDeliveryAndPaddingBeforeAccessingAudio()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "test.wav");
        await File.WriteAllBytesAsync(path, []);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(40), null, 0);
        var tools = new McpMediaTools();
        var args = new { format = "wav", delivery = "inline", startTimeUs = 0, endTimeUs = 30_000_000, paddingAfterUs = 0 };
        foreach (var invalid in new object[]
        {
            args with { delivery = "unknown" }, args with { format = "mp4" }, args with { format = "both" },
            args with { endTimeUs = 30_000_001 }, args with { paddingAfterUs = 1 }, args with { paddingAfterUs = -1 },
            new { args.format, args.delivery, args.startTimeUs, args.endTimeUs, paddingBeforeUs = 0.1 },
            new { args.format, delivery = "path", args.startTimeUs, endTimeUs = 40_000_001, paddingBeforeUs = 100_000 }
        })
        {
            var failure = await Assert.ThrowsAsync<McpOperationException>(() => tools.ExecuteAsync(context.Session,
                "extract_media", JsonSerializer.SerializeToElement(invalid), CancellationToken.None));
            Assert.Equal("invalid_arguments", failure.Code);
        }
    }

    [PreviewQualityNativeFact]
    public async Task InlineExcerptsPreserveTargetTimesAndClipOnlyContextWithoutPublishingFiles()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "source.wav");
        var samples = new float[30 * SpeakerWaveFile.SAMPLE_RATE];
        samples.AsSpan(SpeakerWaveFile.SAMPLE_RATE, SpeakerWaveFile.SAMPLE_RATE).Fill(0.5f);
        SpeakerWaveFile.Write(path, samples);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(30), null, 0);
        var original = context.Editor.Snapshot;
        var position = context.Session.Controller.Snapshot.Position;
        var tools = new McpMediaTools();
        var subtitleId = Assert.Single(original.Subtitles).Id;
        var excerpt = await tools.ExecuteAsync(context.Session, "extract_media", JsonSerializer.SerializeToElement(new
        {
            subtitleId, format = "wav", delivery = "inline", paddingBeforeUs = 1_500_000, paddingAfterUs = 600_000
        }), CancellationToken.None);
        Assert.Equal(100_000, excerpt.Data.GetProperty("targetStartTimeUs").GetInt64());
        Assert.Equal(900_000, excerpt.Data.GetProperty("targetEndTimeUs").GetInt64());
        Assert.Equal(0, excerpt.Data.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(1_500_000, excerpt.Data.GetProperty("endTimeUs").GetInt64());
        Assert.Equal(1_500_000, excerpt.Data.GetProperty("durationUs").GetInt64());
        Assert.Equal(16_000, excerpt.Data.GetProperty("sampleRate").GetInt32());
        Assert.Equal(1, excerpt.Data.GetProperty("channels").GetInt32());
        Assert.Equal("audio/wav", excerpt.Data.GetProperty("mimeType").GetString());
        Assert.False(excerpt.Data.TryGetProperty("files", out _));
        Assert.Equal("audio/wav", excerpt.Audio?.MimeType);
        var returned = Path.Combine(temporary.Path, "returned.wav");
        await File.WriteAllBytesAsync(returned, excerpt.Audio!.Data);
        var wave = new SpeakerWaveFile(returned);
        Assert.Equal(24_000, wave.SampleCount);
        Assert.Equal(0f, wave.Read(15_999, 1)[0]);
        Assert.Equal(0.5f, wave.Read(16_000, 1)[0]);

        var full = await tools.ExecuteAsync(context.Session, "extract_media", McpJson.Schema("""
            {"format":"wav","delivery":"inline","startTimeUs":1000000,"endTimeUs":2000000,
             "paddingBeforeUs":1000000,"paddingAfterUs":9223372036854775807}
            """), CancellationToken.None);
        Assert.Equal(30_000_000, full.Data.GetProperty("endTimeUs").GetInt64());
        Assert.Equal(2_000_000, full.Data.GetProperty("targetEndTimeUs").GetInt64());
        await File.WriteAllBytesAsync(returned, full.Audio!.Data);
        Assert.Equal(samples.Length, new SpeakerWaveFile(returned).SampleCount);
        var artifacts = Path.Combine(context.DirectoryPath, "automation", "artifacts");
        Assert.False(Directory.Exists(artifacts) && Directory.EnumerateFileSystemEntries(artifacts).Any());
        Assert.False(Directory.EnumerateDirectories(context.Session.ScratchDirectory, ".staging-*").Any());
        Assert.Same(original, context.Editor.Snapshot);
        Assert.Equal(position, context.Session.Controller.Snapshot.Position);
    }

    [PreviewQualityNativeFact]
    public async Task ExtractsAndCapturesBoundMediaAtProjectTimesWithoutMovingPlayback()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "测试片段.mkv");
        var ffmpeg = MediaToolchain.ResolveFfmpeg();
        var created = await MediaToolProcess.RunAsync(ffmpeg,
            ["-v", "error", "-nostdin", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=2",
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=2", "-map", "0:v:0", "-map", "1:a:0",
                "-c:v", "ffv1", "-threads", "1", "-c:a", "pcm_s16le", "-ac", "2", "-output_ts_offset", "1.5", "-n", path],
            TimeSpan.FromSeconds(30), 65536, 65536, CancellationToken.None);
        Assert.True(created.ExitCode == 0, created.StandardError);

        var origin = new MediaTime(3, 2);
        await using var context = await OpenMediaAsync(path, origin, new(2), videoStream: 0, audioStream: 1);
        var original = context.Editor.Snapshot;
        var position = context.Session.Controller.Snapshot.Position;
        var tools = new McpMediaTools();
        var media = await tools.ExecuteAsync(context.Session, "extract_media", McpJson.Schema("""
            {"startTimeUs":250000,"endTimeUs":750000,"format":"both"}
            """), CancellationToken.None);
        var frames = await tools.ExecuteAsync(context.Session, "capture_frames", McpJson.Schema("""
            {"timesUs":[250000,750000],"includeSubtitles":true}
            """), CancellationToken.None);

        Assert.Null(media.Audio);
        var files = media.Data.GetProperty("files");
        var probe = new FfprobeMediaProbe(new(MediaToolchain.ResolveFfprobe()));
        var wav = await probe.ProbeAsync(files.GetProperty("wav").GetString()!);
        var mp4 = await probe.ProbeAsync(files.GetProperty("mp4").GetString()!);
        Assert.Equal("pcm_s24le", Assert.Single(wav.Asset.Streams).CodecName);
        Assert.Equal(new MediaTime(1, 2), wav.Asset.ReportedDuration);
        Assert.Equal(["h264", "aac"], mp4.Asset.Streams.Select(stream => stream.CodecName));
        var inline = await tools.ExecuteAsync(context.Session, "extract_media", McpJson.Schema("""
            {"startTimeUs":250000,"endTimeUs":750000,"format":"wav","delivery":"inline"}
            """), CancellationToken.None);
        var returned = Path.Combine(temporary.Path, "inline.wav");
        await File.WriteAllBytesAsync(returned, inline.Audio!.Data);
        var speech = new SpeakerWaveFile(returned);
        Assert.Equal(8_000, speech.SampleCount);
        Assert.Contains(speech.Read(0, 1_000), value => Math.Abs(value) > 0.01f);
        var padded = await tools.ExecuteAsync(context.Session, "extract_media", McpJson.Schema("""
            {"startTimeUs":250000,"endTimeUs":750000,"format":"wav","delivery":"path","paddingBeforeUs":100000,"paddingAfterUs":200000}
            """), CancellationToken.None);
        Assert.Null(padded.Audio);
        Assert.Equal(150_000, padded.Data.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(950_000, padded.Data.GetProperty("endTimeUs").GetInt64());
        Assert.Equal(250_000, padded.Data.GetProperty("targetStartTimeUs").GetInt64());
        Assert.Equal(750_000, padded.Data.GetProperty("targetEndTimeUs").GetInt64());
        var paddedWav = await probe.ProbeAsync(padded.Data.GetProperty("files").GetProperty("wav").GetString()!);
        Assert.Equal(new MediaTime(4, 5), paddedWav.Asset.ReportedDuration);
        Assert.Equal([200_000L, 700_000L], frames.Data.GetProperty("frames").EnumerateArray()
            .Select(frame => frame.GetProperty("frameTimeUs").GetInt64()));
        Assert.All(frames.Data.GetProperty("frames").EnumerateArray(), frame =>
        {
            Assert.True(File.Exists(frame.GetProperty("path").GetString()));
            Assert.Equal(160, frame.GetProperty("width").GetInt32());
            Assert.Equal(90, frame.GetProperty("height").GetInt32());
        });
        Assert.NotNull(frames.Images);
        Assert.Equal(2, frames.Images.Length);
        Assert.Equal(position, context.Session.Controller.Snapshot.Position);
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(Directory.EnumerateDirectories(Path.Combine(context.DirectoryPath, "automation", "artifacts"), ".staging-*").Any());
    }

    private static async Task InstallSpeakerTestModelsAsync(WorkspaceSessionTestContext context)
    {
        var directory = context.Session.PreferencesStore.DirectoryPath;
        if (McpSpeakerRuntimeFactAttribute.Backend is { } backend)
        {
            await InferencePreferences.SaveAsync(directory, InferenceEngine.Speaker, backend, CancellationToken.None);
            await InferencePreferences.SaveAsync(directory, InferenceEngine.Koumori, backend, CancellationToken.None);
            context.Session.RefreshKoumoriBackend();
        }
        var store = new SpeakerModelStore(directory);
        var cam = store.Catalog.Single(item => item.Id == "campplus-zh-en");
        var path = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!;
        await store.ImportAsync(cam, [path], null, CancellationToken.None);
        await store.ActivateAsync(cam, CancellationToken.None);
    }

    [McpSpeakerRuntimeFact(requireKoumori: true)]
    public async Task JointAnalysisRunsWithTheApplicationWeightsAndNoSelectedSegmentation()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(30), videoStream: null, audioStream: 0);
        await InstallSpeakerTestModelsAsync(context);
        var session = context.Session;
        session.ApplicationContext.UpdatePreferences(value => value with
        {
            Koumori = value.Koumori with
            {
                Enabled = true,
                ModelSource = KoumoriModelSource.MANUAL,
                ModelDirectory = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI")!
            }
        });
        await session.RunSpeakerAnalysisAsync();
        var preview = Assert.IsType<SpeakerAnalysisPreview>(session.SpeakerPreview);
        Assert.Equal("koumori_joint", preview.TimingMode);
        Assert.NotEmpty(preview.Turns);
        Assert.All(preview.Turns, turn => Assert.True(turn.End > turn.Start));
        var tools = new McpMediaTools();
        var options = McpJson.Schema("""{"rosterRoleIds":[],"extractOverlaps":false}""");
        var response = await tools.ExecuteAsync(session, "run_speaker_analysis", options, CancellationToken.None);
        var mcp = session.GetSpeakerPreview();
        Assert.Empty(mcp.RosterRoleIds);
        Assert.Equal("koumori_joint", response.Data.GetProperty("timingMode").GetString());
        Assert.True(mcp.TimingReused);
        Assert.Equal(preview.TimingResultId, mcp.TimingResultId);
        Assert.Equal(preview.Turns.Select(t => (t.Start, t.End, t.TimingReason, t.IsOverlap, t.IdentitySource, t.ReviewReason)),
            mcp.Turns.Select(t => (t.Start, t.End, t.TimingReason, t.IsOverlap, t.IdentitySource, t.ReviewReason)));
        Assert.All(mcp.Turns, turn => Assert.False(turn.HasTargetAudio));
    }

    [McpSpeakerRuntimeFact(requireKoumori: true)]
    public async Task SpeakerTurnReviewUsesTheSameTimingWithoutModifyingVoiceSamplesOrProject()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(30), videoStream: null, audioStream: 0);
        await InstallSpeakerTestModelsAsync(context);
        var session = context.Session;
        session.ApplicationContext.UpdatePreferences(value => value with
        {
            Koumori = value.Koumori with
            {
                Enabled = true,
                SnapEnabled = false,
                ModelSource = KoumoriModelSource.MANUAL,
                ModelDirectory = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI")!
            }
        });
        var voices = session.ApplicationContext.EffectLibrary;
        var role = SpeakerVoiceLibraryService.CreateRole("Test");
        await voices.RegisterVoiceSampleAsync(role, media, cancellationToken: CancellationToken.None);
        var original = context.Editor.Snapshot;
        var before = Assert.Single(voices.Snapshot.Voices);
        await session.RunSpeakerAnalysisAsync();
        var baseline = Assert.IsType<SpeakerAnalysisPreview>(session.SpeakerPreview);
        Assert.NotNull(baseline.TimingResultId);
        var options = JsonSerializer.SerializeToElement(new { rosterRoleIds = new[] { role.Id } }, McpJson.Options);
        var response = await new McpMediaTools().ExecuteAsync(session, "run_speaker_analysis", options, CancellationToken.None);
        Assert.Equal(role.Id, Assert.Single(response.Data.GetProperty("rosterRoleIds").EnumerateArray()).GetGuid());
        var reviewed = Assert.IsType<SpeakerAnalysisPreview>(session.SpeakerPreview);
        Assert.NotEqual(baseline.ResultId, reviewed.ResultId);
        Assert.True(reviewed.TimingReused);
        Assert.Equal(baseline.TimingResultId, reviewed.TimingResultId);
        Assert.NotEmpty(reviewed.Turns);
        Assert.All(reviewed.Turns, turn => Assert.True(turn.End > turn.Start));
        Assert.Same(original, context.Editor.Snapshot);
        Assert.Equal(before, Assert.Single(voices.Snapshot.Voices));
    }

    [McpSpeakerRuntimeFact(requireKoumori: true)]
    public async Task SpeakerRuntimeSharesTimingAndRejectsAnIncompleteSelection()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(30), videoStream: null, audioStream: 0);
        await InstallSpeakerTestModelsAsync(context);
        context.Session.ApplicationContext.UpdatePreferences(value => value with
        {
            Koumori = value.Koumori with
            {
                Enabled = true,
                SnapEnabled = false,
                ModelSource = KoumoriModelSource.MANUAL,
                ModelDirectory = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI")!
            }
        });
        var original = context.Editor.Snapshot;
        var tools = new McpMediaTools();
        Task<McpToolResult> Call(string name, object args) => tools.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);
        var selected = (await Call("run_speaker_analysis", new
        {
            startTimeUs = 4_000_000, endTimeUs = 18_000_000, extractOverlaps = false
        })).Data;
        Assert.False(selected.GetProperty("timingReused").GetBoolean());
        var partial = selected.GetProperty("timingResultId").GetGuid();
        var segments = (await Call("get_timing_result", new { resultId = partial })).Data;
        Assert.Equal(64_000, segments.GetProperty("rangeStartSample").GetInt64());
        Assert.Equal(288_000, segments.GetProperty("rangeEndSample").GetInt64());
        Assert.Equal(segments.GetProperty("total").GetInt32(), selected.GetProperty("candidateCount").GetInt32());
        var invalid = await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("run_speaker_analysis", new { timingResultId = partial, extractOverlaps = false }));
        Assert.Equal("timing_result_unavailable", invalid.Code);

        var full = (await Call("run_timing_analysis", new { })).Data;
        var timingResultId = full.GetProperty("resultId").GetGuid();
        var explicitRun = (await Call("run_speaker_analysis", new { timingResultId, extractOverlaps = false })).Data;
        Assert.True(explicitRun.GetProperty("timingReused").GetBoolean());
        Assert.Equal(timingResultId, explicitRun.GetProperty("timingResultId").GetGuid());
        Assert.Equal(full.GetProperty("segmentCount").GetInt32(), explicitRun.GetProperty("candidateCount").GetInt32());
        var automatic = (await Call("run_speaker_analysis", new { extractOverlaps = false })).Data;
        Assert.True(automatic.GetProperty("timingReused").GetBoolean());
        Assert.Equal(timingResultId, automatic.GetProperty("timingResultId").GetGuid());
        Assert.Equal(explicitRun.GetProperty("turnCount").GetInt32(), automatic.GetProperty("turnCount").GetInt32());
        Assert.Same(original, context.Editor.Snapshot);
    }

    [McpSpeakerRuntimeFact(requireKoumori: true)]
    public async Task SpeakerRuntimeCanAnalyzeReviewAuditionAndApplyThroughMcp()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(30), videoStream: null, audioStream: 0);
        await InstallSpeakerTestModelsAsync(context);
        var tools = new McpMediaTools();
        Task<McpToolResult> Call(string name, object args) => tools.ExecuteAsync(context.Session, name,
            JsonSerializer.SerializeToElement(args, McpJson.Options), CancellationToken.None);
        context.Session.ApplicationContext.UpdatePreferences(value => value with
        {
            Koumori = value.Koumori with
            {
                Enabled = true,
                ModelSource = KoumoriModelSource.MANUAL,
                ModelDirectory = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI")!
            }
        });
        var analysis = await Call("run_speaker_analysis", new { startTimeUs = 0, endTimeUs = 30000000, expectedSpeakerCount = 2 });
        var resultId = analysis.Data.GetProperty("resultId").GetGuid();
        var rows = await Call("get_speaker_result", new { resultId, limit = 1 });
        Assert.Equal("koumori_joint", analysis.Data.GetProperty("timingMode").GetString());
        Assert.Equal(2, analysis.Data.GetProperty("expectedSpeakerCount").GetInt32());
        Assert.Equal("koumori_joint", rows.Data.GetProperty("timingMode").GetString());
        Assert.Equal(2, rows.Data.GetProperty("expectedSpeakerCount").GetInt32());
        Assert.False(analysis.Data.TryGetProperty("timingFallbackReason", out _));
        Assert.False(rows.Data.TryGetProperty("timingFallbackReason", out _));
        var turn = Assert.Single(rows.Data.GetProperty("items").EnumerateArray());
        var turnId = turn.GetProperty("turnId").GetGuid();
        var speakerId = turn.GetProperty("speakerId").GetGuid();
        Assert.Equal(string.Empty, turn.GetProperty("text").GetString());
        Assert.NotEqual(Guid.Empty, turn.GetProperty("groupId").GetGuid());
        var evidence = await Call("get_speaker_evidence", new { resultId, turnId });
        Assert.Equal(turnId, evidence.Data.GetProperty("turnId").GetGuid());
        Assert.Equal(JsonValueKind.Array, evidence.Data.GetProperty("overlapEvidence").ValueKind);
        var wav = await Call("get_speaker_audio", new { resultId, turnId, source = "original" });
        Assert.Equal("audio/wav", wav.Audio?.MimeType);
        Assert.True(wav.Audio!.Data.AsSpan(0, 4).SequenceEqual("RIFF"u8));
        Assert.Equal("speaker_audio_unavailable", (await Assert.ThrowsAsync<McpOperationException>(() =>
            Call("get_speaker_audio", new { resultId, turnId, source = "target" }))).Code);
        await Call("review_speaker_turn", new { resultId, turnId, speakerId, text = "人工复核" });
        var applied = await Call("apply_speaker_result", new { resultId, turnIds = new[] { turnId } });
        Assert.Equal(1, applied.Data.GetProperty("appliedCount").GetInt32());
        var repeated = await Call("apply_speaker_result", new { resultId, turnIds = new[] { turnId } });
        Assert.Equal(0, repeated.Data.GetProperty("appliedCount").GetInt32());
        Assert.Contains(context.Editor.Snapshot.Subtitles, line => line.Id == turnId && line.SpeakerId == speakerId && line.Text == "人工复核");
        Assert.True(context.Editor.Undo());
        Assert.DoesNotContain(context.Editor.Snapshot.Subtitles, line => line.Id == turnId);
        var registered = await Call("register_speaker_sample", new { name = "测试角色", audioPath = media });
        var profileId = registered.Data.GetProperty("id").GetGuid();
        var profiles = await new McpProjectTools().ExecuteAsync(context.Session, "list_speaker_profiles", McpJson.Schema("{}"), CancellationToken.None);
        Assert.Equal(profileId, profiles.Data.GetProperty("profiles")[0].GetProperty("id").GetGuid());
        var expanded = await Call("register_speaker_sample", new { speakerId = profileId, startTimeUs = 1000000, endTimeUs = 5000000 });
        Assert.Equal(profileId, expanded.Data.GetProperty("id").GetGuid());
        Assert.Single(context.Session.SpeakerProfiles);
    }

    [PreviewQualityNativeFact]
    public async Task AllVoiceEnrollmentSourcesRemainAuditionableAndPortableWhenTheSourceProjectMoves()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = timeout.Token;
        var assets = Path.Combine(directory.Path, "original");
        Directory.CreateDirectory(assets);
        var media = Path.Combine(assets, "project-audio.wav");
        var file = Path.Combine(assets, "voice-file.wav");
        var project = Path.Combine(assets, "project.aegn");
        const int MEDIA_SECONDS = 36;
        var samples = new float[MEDIA_SECONDS * SpeakerWaveFile.SAMPLE_RATE];
        samples[SpeakerWaveFile.SAMPLE_RATE] = 0.2f;
        samples[7 * SpeakerWaveFile.SAMPLE_RATE] = 0.4f;
        SpeakerWaveFile.Write(media, samples);
        samples = new float[4 * SpeakerWaveFile.SAMPLE_RATE];
        samples[SpeakerWaveFile.SAMPLE_RATE] = 0.6f;
        SpeakerWaveFile.Write(file, samples);

        await using var application = new DesktopApplicationContext(new WorkbenchPreferencesStore(Path.Combine(directory.Path, "preferences")),
            initialPreferences: new() { Volume = 0 });
        await application.Initialization.WaitAsync(token);
        var role = await application.VoiceLibrary.CreateRoleAsync("Independent role", token);
        await using (var source = await OpenMediaAsync(media, MediaTime.Zero, new(MEDIA_SECONDS), videoStream: null, audioStream: 0, application: application))
        {
            var tools = new McpMediaTools();
            Task<McpToolResult> Call(string name, object args) => tools.ExecuteAsync(source.Session, name,
                JsonSerializer.SerializeToElement(args, McpJson.Options), token);
            var original = source.Editor.Snapshot;
            var unavailable = await Assert.ThrowsAsync<McpOperationException>(() => Call("run_speaker_analysis",
                new { targetRoleIds = new[] { role.Id }, transcribe = false }));
            Assert.Equal("invalid_arguments", unavailable.Code);
            Assert.Contains("rosterRoleIds", unavailable.Message);

            var shortRange = await Assert.ThrowsAsync<InvalidDataException>(() => Call("register_speaker_sample",
                new { speakerId = role.Id, startTimeUs = 0, endTimeUs = 3_000_000 }));
            Assert.Equal(Localization.Get("Speaker.SampleLength"), shortRange.Message);
            await Call("register_speaker_sample", new { speakerId = role.Id, startTimeUs = 500_000, endTimeUs = 35_000_000 });
            var candidate = new ProjectSpeaker { Name = "Unassigned candidate" };
            var turn = new SpeakerTurnPreview(Guid.NewGuid(), candidate.Id, new(6), new(10), string.Empty, false, null, false, 0);
            var shortTurn = turn with { Id = Guid.NewGuid(), End = new(8) };
            var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(6), new(10), [candidate], [shortTurn, turn]);
            InstallSpeakerPreview(source.Session, preview);
            var shortUtterance = await Assert.ThrowsAsync<InvalidDataException>(() => Call("register_speaker_sample",
                new { speakerId = role.Id, resultId = preview.ResultId, turnId = shortTurn.Id }));
            Assert.Equal(Localization.Get("Speaker.SampleLength"), shortUtterance.Message);
            Assert.Same(preview, source.Session.SpeakerPreview);
            await Call("register_speaker_sample", new { speakerId = role.Id, resultId = preview.ResultId, turnId = turn.Id });
            await Call("register_speaker_sample", new { speakerId = role.Id, audioPath = file });
            Assert.Same(original, source.Editor.Snapshot);
            var listed = await new McpProjectTools().ExecuteAsync(source.Session, "list_speaker_profiles", McpJson.Schema("{}"), token);
            Assert.Equal(role.Id, Assert.Single(listed.Data.GetProperty("profiles").EnumerateArray()).GetProperty("id").GetGuid());
            source.Session.AssignSubtitleSpeaker(Assert.Single(original.Subtitles).Id, role.Id);
            await ProjectStore.CreateAsync(source.Editor.Snapshot, project, token);
        }

        var archive = Path.Combine(directory.Path, "moved");
        Directory.Move(assets, archive);
        Assert.False(File.Exists(media));
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(project));
        using var reopened = new EffectLibraryRepository(application.EffectLibrary.DirectoryPath);
        await reopened.LoadAsync(token);
        var stored = Assert.Single(reopened.Snapshot.Voices);
        Assert.Equal([new MediaTime(30), new MediaTime(4), new MediaTime(4)], stored.Samples.Select(sample => sample.Duration));
        Assert.Equal(new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.RANGE, Path.GetFileName(media), new(1, 2), new(61, 2)),
            stored.Samples[0].Origin);
        Assert.Equal(new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.UTTERANCE, Path.GetFileName(media), new(6), new(10)),
            stored.Samples[1].Origin);
        Assert.Equal(new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.FILE, Path.GetFileName(file)), stored.Samples[2].Origin);
        await using var other = new WorkspaceSessionTestContext(applicationContext: application);
        await other.InitializeAsync();
        var profiles = await new McpProjectTools().ExecuteAsync(other.Session, "list_speaker_profiles", McpJson.Schema("{}"), token);
        Assert.Equal(role.Id, Assert.Single(profiles.Data.GetProperty("profiles").EnumerateArray()).GetProperty("id").GetGuid());
        var captured = await application.EffectLibrary.CaptureVoiceSamplesAsync(Path.Combine(directory.Path, "captured"), token);
        Assert.Equal(3, captured.Count);
        Assert.All(captured, sample => Assert.True(File.Exists(sample.AudioPath)));
        var positions = new List<MediaTime>();
        var start = new MediaTime(2);
        await application.VoiceLibrary.AuditionAsync(stored.Samples[1], token, start, positions.Add);
        Assert.All(positions, position => Assert.True(position >= start && position <= stored.Samples[1].Duration));
        Assert.Contains(positions, position => position > start);

        var exported = Path.Combine(directory.Path, "voice.aegivoice");
        await application.EffectLibraryTransfer.ExportVoiceAsync(stored, exported, cancellationToken: token);
        using var imported = new EffectLibraryRepository(Path.Combine(directory.Path, "imported"));
        var importer = new EffectLibraryTransferService(imported, application.FontSource, new FontFamilyValidator());
        var plan = await importer.AnalyzeImportAsync([exported], token);
        await importer.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision>(), cancellationToken: token);
        var restored = Assert.Single(imported.Snapshot.Voices);
        Assert.Equal(stored.Speaker, restored.Speaker);
        Assert.Equal(stored.Samples.Select(sample => (sample.Sha256, sample.Origin)),
            restored.Samples.Select(sample => (sample.Sha256, sample.Origin)));
        var saved = await ProjectStore.LoadAsync(Path.Combine(archive, "project.aegn"), token);
        Assert.Equal(role, Assert.Single(saved.Speakers));
        Assert.Equal(role.Id, Assert.Single(saved.Subtitles).SpeakerId);
    }

    [McpSpeechRuntimeFact]
    public async Task TranscribesWithPinnedWhisperRuntimeAndPublishesTimestampedJson()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MEDIA")!;
        var existingModel = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MODEL")!;
        Assert.True(File.Exists(media));
        Assert.True(File.Exists(existingModel));
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(10), videoStream: null, audioStream: 0);
        var store = new McpSpeechModelStore(context.DirectoryPath);
        var model = await store.ImportAsync(existingModel, null, CancellationToken.None);
        await store.ActivateAsync(model, CancellationToken.None);
        var original = context.Editor.Snapshot;
        var tools = new McpMediaTools();

        var result = await tools.ExecuteAsync(context.Session, "transcribe_clip", McpJson.Schema("""
            {"startTimeUs":1000000,"endTimeUs":10015000,"language":"en"}
            """), CancellationToken.None);

        var data = result.Data;
        Assert.Equal(model.Id, data.GetProperty("modelId").GetString());
        Assert.True(data.GetProperty("rangeClamped").GetBoolean());
        Assert.Equal(10_000_000, data.GetProperty("endTimeUs").GetInt64());
        Assert.Equal(model.DisplayName, data.GetProperty("modelName").GetString());
        Assert.Equal("en", data.GetProperty("language").GetString());
        var text = string.Join(' ', data.GetProperty("segments").EnumerateArray().Select(segment => segment.GetProperty("text").GetString()));
        Assert.Contains("country", text, StringComparison.OrdinalIgnoreCase);
        Assert.All(data.GetProperty("segments").EnumerateArray(), segment =>
        {
            Assert.False(segment.TryGetProperty("tokens", out _));
            Assert.True(segment.TryGetProperty("needsReview", out _));
            Assert.InRange(segment.GetProperty("startTimeUs").GetInt64(), 1_000_000, 9_999_999);
            Assert.InRange(segment.GetProperty("endTimeUs").GetInt64(), 1_000_001, 10_000_000);
        });
        var path = data.GetProperty("transcriptPath").GetString()!;
        Assert.Equal(path, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!)));
        using var transcript = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal(model.Id, transcript.RootElement.GetProperty("modelId").GetString());
        Assert.True(transcript.RootElement.GetProperty("rangeClamped").GetBoolean());
        Assert.Equal(10_000_000, transcript.RootElement.GetProperty("endTimeUs").GetInt64());
        var tokens = transcript.RootElement.GetProperty("segments").EnumerateArray()
            .SelectMany(segment => segment.GetProperty("tokens").EnumerateArray());
        Assert.Contains(tokens, token => token.TryGetProperty("probability", out _) && token.TryGetProperty("startTimeUs", out _));
        Assert.Same(original, context.Editor.Snapshot);
    }

    [McpSpeechRuntimeFact]
    public async Task TranscribesOnlyTheSelectedStemOnTheOriginalProjectClock()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "silent-mix.wav");
        SpeakerWaveFile.Write(path, new float[17 * SpeakerWaveFile.SAMPLE_RATE]);
        await using var context = await OpenMediaAsync(path, MediaTime.Zero, new(17), videoStream: null, audioStream: 0);
        var store = new McpSpeechModelStore(context.DirectoryPath);
        var model = await store.ImportAsync(
            Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MODEL")!, null, CancellationToken.None);
        await store.ActivateAsync(model, CancellationToken.None);
        var role = new ProjectSpeaker { Name = "Selected" };
        var turn = new SpeakerTurnPreview(Guid.NewGuid(), role.Id, new(7), new(16), "", true, "overlap_review", true, 0);
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(6), new(16), [role], [turn]);
        var directory = Directory.CreateDirectory(Path.Combine(temporary.Path, "analysis")).FullName;
        var stem = Path.Combine(directory, "isolated.wav");
        await McpMediaTools.WriteWavAsync(MediaToolchain.ResolveFfmpeg(), Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MEDIA")!,
            0, new(1), new(9), stem, true, CancellationToken.None);
        var audio = InstallSpeakerAudio(context.Session, preview, directory, stem);
        SpeakerWaveFile.Write(audio.OriginalAudioPath, new float[10 * SpeakerWaveFile.SAMPLE_RATE]);
        var original = context.Editor.Snapshot;
        var request = JsonSerializer.SerializeToElement(new
        {
            preview.ResultId, TurnId = turn.Id, source = "target", language = "en", includeTokens = true
        }, McpJson.Options);

        var data = (await new McpMediaTools().ExecuteAsync(context.Session, "transcribe_clip", request, CancellationToken.None)).Data;

        Assert.Equal(7_000_000, data.GetProperty("startTimeUs").GetInt64());
        Assert.Equal(16_000_000, data.GetProperty("endTimeUs").GetInt64());
        Assert.False(data.GetProperty("rangeClamped").GetBoolean());
        Assert.Equal("target", data.GetProperty("source").GetString());
        Assert.Equal(turn.Id, data.GetProperty("turnId").GetGuid());
        var segments = data.GetProperty("segments").EnumerateArray().ToArray();
        Assert.Contains(segments.SelectMany(segment => segment.GetProperty("tokens").EnumerateArray()),
            token => token.TryGetProperty("startTimeUs", out var start) && start.GetInt64() >= 7_000_000);
        Assert.Contains("country", string.Join(' ', segments.Select(segment => segment.GetProperty("text").GetString())), StringComparison.OrdinalIgnoreCase);
        Assert.All(segments, segment =>
        {
            Assert.InRange(segment.GetProperty("startTimeUs").GetInt64(), 7_000_000, 15_999_999);
            Assert.InRange(segment.GetProperty("endTimeUs").GetInt64(), 7_000_001, 16_000_000);
        });
        Assert.Same(original, context.Editor.Snapshot);
        Assert.Same(preview, context.Session.SpeakerPreview);
    }

    [McpSpeechRuntimeFact(requireAlternate: true)]
    public async Task ActiveModelSwitchAppliesToTheNextTranscriptionAndSurvivesReopen()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MEDIA")!;
        var smallPath = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MODEL")!;
        var turboPath = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_ALTERNATE_MODEL")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(11), videoStream: null, audioStream: 0);
        var small = McpSpeechModelCatalog.Default;
        var turbo = Assert.IsType<McpSpeechModel>(McpSpeechModelCatalog.Find("large-v3-turbo-q5_0"));
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StreamContent(File.OpenRead(turboPath))
        }));
        using var client = new HttpClient(handler);
        var store = new McpSpeechModelStore(context.DirectoryPath, client);
        Directory.CreateDirectory(store.DirectoryPath);
        File.Copy(smallPath, store.GetPath(small));
        Assert.Equal(small, store.ReadActiveModel());
        await store.DownloadAsync(turbo, null, CancellationToken.None);
        await store.ActivateAsync(small, CancellationToken.None);

        var tools = new McpMediaTools();
        var arguments = McpJson.Schema("""{"startTimeUs":1000000,"endTimeUs":10000000,"language":"en"}""");
        var first = tools.ExecuteAsync(context.Session, "transcribe_clip", arguments, CancellationToken.None);
        await store.ActivateAsync(turbo, CancellationToken.None);
        var second = await tools.ExecuteAsync(context.Session, "transcribe_clip", arguments, CancellationToken.None);

        Assert.Equal(small.Id, (await first).Data.GetProperty("modelId").GetString());
        Assert.Equal(turbo.Id, second.Data.GetProperty("modelId").GetString());
        Assert.Equal(turbo, new McpSpeechModelStore(context.DirectoryPath).ReadActiveModel());
        var segments = second.Data.GetProperty("segments").EnumerateArray().ToArray();
        Assert.NotEmpty(segments);
        Assert.Contains("country", string.Join(' ', segments.Select(segment => segment.GetProperty("text").GetString())), StringComparison.OrdinalIgnoreCase);
        Assert.All(segments, segment =>
        {
            Assert.InRange(segment.GetProperty("startTimeUs").GetInt64(), 1_000_000, 9_999_999);
            Assert.InRange(segment.GetProperty("endTimeUs").GetInt64(), 1_000_001, 10_000_000);
        });
    }

    [McpSpeechRuntimeFact(requireGpu: true)]
    public async Task SelectedComputeBackendIsFrozenPerJobAndPublishedWithTheTranscript()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MEDIA")!;
        var existingModel = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MODEL")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(11), videoStream: null, audioStream: 0);
        var store = new McpSpeechModelStore(context.DirectoryPath);
        var model = await store.ImportAsync(existingModel, null, CancellationToken.None);
        await store.ActivateAsync(model, CancellationToken.None);
        await store.SaveComputeModeAsync(McpSpeechComputeMode.CPU, CancellationToken.None);
        var tools = new McpMediaTools();
        var arguments = McpJson.Schema("""{"startTimeUs":1000000,"endTimeUs":10000000,"language":"en"}""");

        var first = tools.ExecuteAsync(context.Session, "transcribe_clip", arguments, CancellationToken.None);
        await store.SaveComputeModeAsync(McpSpeechComputeMode.GPU, CancellationToken.None);
        var cpu = await first;
        var gpu = await tools.ExecuteAsync(context.Session, "transcribe_clip", arguments, CancellationToken.None);

        Assert.Equal("cpu", cpu.Data.GetProperty("computeBackend").GetString());
        var backend = OperatingSystem.IsMacOS() ? "metal" : "vulkan";
        Assert.Equal(backend, gpu.Data.GetProperty("computeBackend").GetString());
        var path = gpu.Data.GetProperty("transcriptPath").GetString()!;
        using var transcript = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal(backend, transcript.RootElement.GetProperty("computeBackend").GetString());
        var segments = transcript.RootElement.GetProperty("segments").EnumerateArray().ToArray();
        Assert.NotEmpty(segments);
        Assert.Contains("country", string.Join(' ', segments.Select(segment => segment.GetProperty("text").GetString())), StringComparison.OrdinalIgnoreCase);
        Assert.All(segments, segment =>
        {
            Assert.InRange(segment.GetProperty("startTimeUs").GetInt64(), 1_000_000, 9_999_999);
            Assert.InRange(segment.GetProperty("endTimeUs").GetInt64(), 1_000_001, 10_000_000);
        });
    }

    [McpSpeechRuntimeFact(requireCustom: true)]
    public async Task CustomGgmlUsesTheBundledRuntimeAndAnIncompatibleImportKeepsItActive()
    {
        var media = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_MEDIA")!;
        var customPath = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_CUSTOM_MODEL")!;
        await using var context = await OpenMediaAsync(media, MediaTime.Zero, new(11), videoStream: null, audioStream: 0);
        var store = new McpSpeechModelStore(context.DirectoryPath);
        var installed = await store.ImportAsync(customPath, null, CancellationToken.None);
        Assert.True(installed.IsLocal);
        Assert.Equal(installed, Assert.Single(store.ReadLocalModels()));

        var incompatiblePath = Path.Combine(context.DirectoryPath, "invalid-model.bin");
        var header = new byte[49];
        await using (var input = File.OpenRead(customPath))
        {
            await input.ReadExactlyAsync(header);
        }
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(44), -1);
        await File.WriteAllBytesAsync(incompatiblePath, header);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(incompatiblePath, null, CancellationToken.None));

        var reopened = new McpSpeechModelStore(context.DirectoryPath);
        Assert.Equal(installed, reopened.ReadActiveModel());
        Assert.Equal(installed, Assert.Single(reopened.ReadLocalModels()));
        Assert.Empty(Directory.EnumerateDirectories(store.DirectoryPath));

        var tools = new McpMediaTools();
        var result = await tools.ExecuteAsync(context.Session, "transcribe_clip", McpJson.Schema("""
            {"startTimeUs":1000000,"endTimeUs":10000000,"language":"en"}
            """), CancellationToken.None);
        Assert.Equal(installed.Id, result.Data.GetProperty("modelId").GetString());
        Assert.Equal(installed.DisplayName, result.Data.GetProperty("modelName").GetString());
        Assert.NotEmpty(result.Data.GetProperty("segments").EnumerateArray());
    }

    [KoumoriIntegrationFact]
    public async Task ReadsWorkbenchTimingResultAndAppliesInOneUndoStep()
    {
        await using var context = new KoumoriIntegrationContext(new(2));
        await context.InitializeAsync();
        var original = context.Editor.Snapshot;
        var preview = await context.Session.AnalyzeKoumoriAsync(CancellationToken.None, null);
        var tools = new McpMediaTools();

        var read = await tools.ExecuteAsync(context.Session, "get_timing_result", McpJson.Schema("{}"), CancellationToken.None);
        Assert.Equal(preview.ResultId, read.Data.GetProperty("resultId").GetGuid());
        Assert.Equal(preview.Result.Range.StartSample, read.Data.GetProperty("rangeStartSample").GetInt64());
        Assert.Equal(preview.Result.Range.EndSample, read.Data.GetProperty("rangeEndSample").GetInt64());
        Assert.Same(original, context.Editor.Snapshot);

        var args = JsonSerializer.SerializeToElement(new
        {
            resultId = preview.ResultId,
            intervals = new[] { new { startTimeUs = 100_000, endTimeUs = 400_000 }, new { startTimeUs = 300_000, endTimeUs = 700_000 } }
        });
        var applied = await tools.ExecuteAsync(context.Session, "apply_timing_result", args, CancellationToken.None);
        await context.Session.WaitForProjectIdleAsync();

        Assert.Equal(2, applied.Data.GetProperty("appliedCount").GetInt32());
        Assert.Equal(original.Tracks.Length + 2, context.Editor.Snapshot.Tracks.Length);
        Assert.True(context.Editor.Undo());
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    private static SpeakerAnalysisResult InstallSpeakerAudio(WorkbenchSession session, SpeakerAnalysisPreview preview, string directory, string stem)
    {
        InstallSpeakerPreview(session, preview);
        var turn = Assert.Single(preview.Turns);
        static long Ticks(MediaTime time, int rate) => time.ToTimestamp(new(1, rate), MediaTimeRounding.TO_EVEN).Value;
        var startSample = Ticks(turn.Start - preview.Start, SpeakerWaveFile.SAMPLE_RATE);
        var endSample = Ticks(turn.End - preview.Start, SpeakerWaveFile.SAMPLE_RATE);
        var result = new SpeakerAnalysisResult(preview.ResultId, Ticks(preview.Start, 1_000_000), Ticks(preview.End, 1_000_000),
            directory, [], [new(0, "speaker-1", startSample, endSample, turn.Start, turn.End, turn.IsOverlap, turn.ReviewReason, stem, startSample)]);
        typeof(WorkbenchSession).GetField("speakerAudio", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, result);
        return result;
    }

    private static void InstallSpeakerPreview(WorkbenchSession session, SpeakerAnalysisPreview preview)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(WorkbenchSession).GetProperty(nameof(WorkbenchSession.SpeakerPreview), members)!.SetValue(session, preview);
        typeof(WorkbenchSession).GetField("speakerSource", members)!.SetValue(session, session.CaptureMcpMediaSource());
    }

    private static async Task<WorkspaceSessionTestContext> OpenMediaAsync(string path, MediaTime origin, MediaTime duration,
        int? videoStream, int audioStream, DesktopApplicationContext? application = null)
    {
        var source = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, string.Empty, ExternalPath: path);
        var document = ProjectEditingOperations.CreateSubtitleClips(new()
        {
            Width = 160,
            Height = 90,
            Assets = [source],
            Media = new(source.Id, videoStream, audioStream, origin)
        }, [new() { Start = new(1, 10), End = new(9, 10), Text = "Preview" }], ProjectTrack.DEFAULT_TRACK_ID);
        var context = new WorkspaceSessionTestContext(document, controllerFactory: update => new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(videoStream, origin, duration, audioStream, 160, 90)),
            (_, _) => new(_ => new PreviewTestSource(7, 1500, 1600, 1700)),
            () => new AudioOnlyPreviewConverter(new PreviewTestConverter()), DispatchAsync, update), applicationContext: application);
        try
        {
            await context.InitializeAsync();
            await context.Session.Controller.OpenAsync(path);
            Assert.Null(context.Session.Controller.Snapshot.Error);
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    private static Task DispatchAsync(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }
}

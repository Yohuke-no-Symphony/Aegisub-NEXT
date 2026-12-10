using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private CancellationTokenSource? speakerAnalysisCancellation;
    private McpMediaSource? pendingSpeakerSource;
    private McpMediaSource? speakerSource;
    private SpeakerAnalysisResult? speakerAudio;
    private Task speakerAnalysisCompletion = Task.CompletedTask;

    internal event EventHandler? SpeakerPreviewChanged;
    internal IReadOnlyList<ProjectSpeaker> SpeakerProfiles { get; private set; } = [];
    internal SpeakerAnalysisPreview? SpeakerPreview { get; private set; }
    internal bool IsSpeakerAnalysisRunning => speakerAnalysisCancellation is not null;
    internal bool CanAnalyzeSpeakers => !closing && !closeRequested && !IsProjectBusy &&
        controller?.Snapshot is { IsOpening: false, Error: null, FilePath: not null, Duration: { } duration } &&
        duration > MediaTime.Zero && DocumentSnapshot.Media?.AudioStreamIndex is not null;

    internal Task RunSpeakerAnalysisAsync(MediaTimeRange? range = null, string language = "auto",
        CancellationToken cancellationToken = default, bool transcribe = true, bool extractOverlaps = true,
        IReadOnlyList<Guid>? targetRoleIds = null)
    {
        if (IsSpeakerAnalysisRunning)
        {
            throw new McpOperationException("speaker_analysis_busy", Localization.Get("Speaker.AnalysisBusy"));
        }
        var source = CaptureMcpMediaSource();
        if (source.Binding.AudioStreamIndex is null)
        {
            throw new McpOperationException("audio_unavailable", Localization.Get("Speaker.NoAudio"));
        }
        range ??= new(MediaTime.Zero, source.Duration);
        if (range.Start < MediaTime.Zero || range.End > source.Duration)
        {
            throw new ArgumentOutOfRangeException(nameof(range));
        }
        var targets = targetRoleIds?.ToHashSet();
        if (targets is not null && (targets.Count == 0 || targets.Contains(Guid.Empty)))
        {
            throw new McpOperationException("speaker_reference_unavailable", Localization.Get("Speaker.ReferenceRequired"));
        }
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken);
        speakerAnalysisCancellation = lifetime;
        pendingSpeakerSource = source;
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        speakerAnalysisCompletion = RunSpeakerAnalysisCoreAsync(source, range, language, transcribe, extractOverlaps, targets, lifetime);
        return speakerAnalysisCompletion;
    }

    private async Task RunSpeakerAnalysisCoreAsync(McpMediaSource source, MediaTimeRange range, string language,
        bool transcribe, bool extractOverlaps, IReadOnlySet<Guid>? targets, CancellationTokenSource lifetime)
    {
        SpeakerAnalysisResult? result = null;
        try
        {
            var koumori = preferences.Koumori.Enabled ? KoumoriModelDirectory : null;
            var snapLimit = preferences.Koumori.MaximumSnapMilliseconds;
            var work = new SpeakerAnalysisTask(this, async context =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, context.CancellationToken);
                var token = linked.Token;
                var store = new SpeakerModelStore(PreferencesStore.DirectoryPath);
                var useVoxLock = extractOverlaps || targets is not null;
                using var models = await Task.Run(() => store.AcquireActive(requireExtraction: targets is not null, includeExtraction: useVoxLock), token);
                using var references = new McpMediaArtifactBatch(ScratchDirectory);
                var samples = await applicationContext.EffectLibrary.CaptureVoiceSamplesAsync(references.Stage("voices"), token);
                if (targets is not null && !targets.IsSubsetOf(samples.Select(sample => sample.Speaker.Id)))
                {
                    throw new McpOperationException("speaker_reference_unavailable", Localization.Get("Speaker.ReferenceRequired"));
                }
                var paths = new SpeakerAnalysisModels(models.SegmentationPath, models.EmbeddingPath, models.EnrollmentPath, models.ExtractionPath);
                var request = new SpeakerAnalysisRequest(source.SourcePath, source.Binding.AudioStreamIndex!.Value,
                    source.Binding.MediaOrigin, range, paths, samples.Select(sample =>
                        new SpeakerVoiceReference(sample.Speaker.Id, sample.Speaker.Name, sample.AudioPath)).ToArray(),
                    transcribe ? SpeakerWhisperTranscription.Create(PreferencesStore.DirectoryPath, language) : null,
                    koumori, ScratchDirectory, new Progress<double>(value => context.ReportProgress(new("Workbench.SpeakerAnalysisTask", value, 1))))
                    { TargetRoleIds = targets?.ToArray(), MaximumSnapMilliseconds = snapLimit };
                return await SpeakerAnalysisEngine.AnalyzeAsync(request, token);
            });
            var handle = applicationContext.Tasks.Submit(work);
            using var cancel = lifetime.Token.Register(() => handle.RequestCancel());
            result = await handle.Completion;
            lifetime.Token.ThrowIfCancellationRequested();
            VerifyMcpMediaSource(source);
            var profiles = DocumentSnapshot.Speakers.Concat(SpeakerProfiles).DistinctBy(speaker => speaker.Id).ToDictionary(speaker => speaker.Id);
            var roles = result.Speakers.Select((speaker, index) =>
            {
                var role = speaker.RoleId is { } id && profiles.TryGetValue(id, out var known) ? known : new ProjectSpeaker
                {
                    Id = speaker.RoleId ?? Guid.NewGuid(),
                    Name = speaker.RoleId.HasValue ? speaker.DisplayName : Localization.Format("Speaker.Number", index + 1),
                    Color = SpeakerVoiceLibraryService.SpeakerColor((uint)index)
                };
                return (speaker.SpeakerId, Role: role, speaker.MatchScore);
            }).ToDictionary(item => item.SpeakerId);
            var turns = result.Turns.Select(turn => new SpeakerTurnPreview(Guid.NewGuid(), roles[turn.SpeakerId].Role.Id,
                new(turn.StartTimeUs, 1_000_000), new(turn.EndTimeUs, 1_000_000), turn.Text, turn.IsOverlap,
                turn.ReviewReason, turn.IsolatedAudioPath is not null, turn.Index, roles[turn.SpeakerId].MatchScore)).ToArray();
            var preview = new SpeakerAnalysisPreview(result.ResultId, range.Start, range.End,
                roles.Values.Select(item => item.Role).DistinctBy(role => role.Id).ToArray(), turns);
            speakerAudio?.Dispose();
            speakerAudio = result;
            result = null;
            speakerSource = source;
            SpeakerPreview = preview;
        }
        finally
        {
            result?.Dispose();
            speakerAnalysisCancellation = null;
            pendingSpeakerSource = null;
            lifetime.Dispose();
            SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void CancelSpeakerAnalysis() => speakerAnalysisCancellation?.Cancel();

    internal SpeakerAnalysisPreview GetSpeakerPreview(Guid? resultId = null)
    {
        if (SpeakerPreview is not { } preview || (resultId.HasValue && preview.ResultId != resultId) || speakerSource is null)
        {
            throw new McpOperationException("speaker_result_unavailable", Localization.Get("Speaker.ResultUnavailable"));
        }
        VerifyMcpMediaSource(speakerSource);
        return preview;
    }

    internal static SpeakerTurnPreview FindSpeakerTurn(SpeakerAnalysisPreview preview, Guid turnId) =>
        preview.Turns.FirstOrDefault(turn => turn.Id == turnId) ??
        throw new McpOperationException("speaker_turn_missing", Localization.Get("Speaker.TurnMissing"));

    internal void AssignSpeakerTurn(Guid resultId, Guid turnId, Guid speakerId, string? text = null)
    {
        var preview = GetSpeakerPreview(resultId);
        var turn = FindSpeakerTurn(preview, turnId);
        var role = FindSpeaker(speakerId);
        if (text is not null)
        {
            ProjectValidator.ValidateText(text);
        }
        var saved = DocumentSnapshot.Subtitles.FirstOrDefault(line => line.Id == turnId);
        if (saved is not null)
        {
            EnsureMcpProjectEditAllowed();
            editor.Apply("Review speaker subtitle", document => ProjectEditingOperations.ReviewSpeakerSubtitle(document, turnId, role, text));
        }
        var changed = turn with { SpeakerId = role.Id, Text = text ?? saved?.Text ?? turn.Text, ReviewReason = null,
            HasTargetAudio = turn.SpeakerId == role.Id && turn.HasTargetAudio,
            VoiceMatchScore = turn.SpeakerId == role.Id ? turn.VoiceMatchScore : null };
        SpeakerPreview = preview with
        {
            Speakers = preview.Speakers.Append(role).DistinctBy(speaker => speaker.Id).ToArray(),
            Turns = preview.Turns.Select(item => item.Id == turnId ? changed : item).ToArray()
        };
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void AssignSubtitleSpeaker(Guid subtitleId, Guid speakerId)
    {
        EnsureMcpProjectEditAllowed();
        var speaker = FindSpeaker(speakerId);
        editor.Apply("Assign subtitle speaker", document => ProjectEditingOperations.ReviewSpeakerSubtitle(document, subtitleId, speaker));
    }

    internal Task ApplySpeakerAnalysisAsync(Guid resultId, IReadOnlyCollection<Guid>? turnIds = null,
        CancellationToken cancellationToken = default)
    {
        EnsureMcpProjectEditAllowed();
        var preview = GetSpeakerPreview(resultId);
        var requested = turnIds?.ToHashSet();
        var turns = preview.Turns.Where(turn => requested is null || requested.Contains(turn.Id)).ToArray();
        if (requested is not null && (turns.Length != requested.Count || turns.Any(turn => turn.NeedsReview || string.IsNullOrWhiteSpace(turn.Text))))
        {
            throw new McpOperationException("speaker_review_required", Localization.Get("Speaker.ReviewRequired"));
        }
        var lines = turns.Where(turn => !turn.NeedsReview && !string.IsNullOrWhiteSpace(turn.Text)).Select(turn =>
            new SubtitleLine { Id = turn.Id, Start = turn.Start, End = turn.End, Text = turn.Text, SpeakerId = turn.SpeakerId }).ToArray();
        if (lines.Length == 0)
        {
            throw new McpOperationException("speaker_result_empty", Localization.Get("Speaker.ReviewRequired"));
        }
        var known = DocumentSnapshot.Subtitles.Select(line => line.Id).ToHashSet();
        if (lines.All(line => known.Contains(line.Id)))
        {
            return Task.CompletedTask;
        }
        var speakerIds = lines.Select(line => line.SpeakerId).ToHashSet();
        cancellationToken.ThrowIfCancellationRequested();
        ViewModel.CancelGestures();
        InvalidateTimingSession();
        editor.Apply("Apply speaker subtitles", document => ProjectEditingOperations.AddSpeakerSubtitles(document,
            preview.Speakers.Where(profile => speakerIds.Contains(profile.Id)), lines));
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    private ProjectSpeaker FindSpeaker(Guid id) =>
        (SpeakerPreview?.Speakers ?? []).Concat(DocumentSnapshot.Speakers).Concat(SpeakerProfiles).FirstOrDefault(speaker => speaker.Id == id)
        ?? throw new McpOperationException("speaker_not_found", Localization.Get("Speaker.NotFound"));

    private void RefreshSpeakerContext()
    {
        if (pendingSpeakerSource is { } pending && !IsSpeakerSourceCurrent(pending))
        {
            CancelSpeakerAnalysis();
        }
        if (speakerSource is { } source && !IsSpeakerSourceCurrent(source))
        {
            speakerAuditionCancellation?.Cancel();
            speakerAudio?.Dispose();
            speakerAudio = null;
            SpeakerPreview = null;
            speakerSource = null;
            SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool IsSpeakerSourceCurrent(McpMediaSource source) =>
        !closing && source.ProjectGeneration == projectGeneration && source.MediaEpoch == controller.Snapshot.Epoch &&
        source.Binding == DocumentSnapshot.Media && PathsEqual(source.SourcePath, controller.Snapshot.FilePath);
}

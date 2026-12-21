using AegiNext.Application;
using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Inference;
using AegiNext.Desktop.Koumori;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Inference;
using AegiNext.Koumori;
using AegiNext.Mcp.Protocol;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private CancellationTokenSource? speakerAnalysisCancellation;
    private AegiTaskHandle? speakerAnalysisHandle;
    private AegiTaskSnapshot? lastPublishedSpeakerStatus;
    private McpMediaSource? pendingSpeakerSource;
    private McpMediaSource? speakerSource;
    private SpeakerAnalysisResult? speakerAudio;
    private Task speakerAnalysisCompletion = Task.CompletedTask;

    internal event EventHandler? SpeakerPreviewChanged;
    internal event EventHandler? SpeakerAnalysisStatusChanged;
    internal IReadOnlyList<ProjectSpeaker> SpeakerProfiles { get; private set; } = [];
    internal IReadOnlyList<ProjectSpeaker> SpeakerAnalysisProfiles { get; private set; } = [];
    internal SpeakerAnalysisPreview? SpeakerPreview { get; private set; }
    internal AegiTaskSnapshot? SpeakerAnalysisStatus => speakerAnalysisHandle?.Snapshot;
    internal bool IsSpeakerAnalysisRunning => speakerAnalysisCancellation is not null;
    internal bool IsSpeakerAnalysisCancelling => speakerAnalysisCancellation?.IsCancellationRequested == true ||
        SpeakerAnalysisStatus?.State is AegiTaskState.Cancelling or AegiTaskState.Cancelled;
    internal bool CanAnalyzeSpeakers => !closing && !closeRequested && !IsProjectBusy &&
        controller?.Snapshot is { IsOpening: false, Error: null, FilePath: not null, Duration: { } duration } &&
        duration > MediaTime.Zero && DocumentSnapshot.Media?.AudioStreamIndex is not null;

    internal Task RunSpeakerAnalysisAsync(MediaTimeRange? range = null, CancellationToken cancellationToken = default,
        bool extractOverlaps = true,
        IReadOnlyList<Guid>? targetRoleIds = null, Guid? timingResultId = null)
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
        RefreshKoumoriAnalysisContext();
        var timing = GetSpeakerTimingPreview(source, range, timingResultId);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken, KoumoriContextToken);
        speakerAnalysisCancellation = lifetime;
        pendingSpeakerSource = source;
        SpeakerAnalysisStatusChanged?.Invoke(this, EventArgs.Empty);
        speakerAnalysisCompletion = RunSpeakerAnalysisCoreAsync(source, range, extractOverlaps,
            targets, timing, lifetime);
        return speakerAnalysisCompletion;
    }

    internal KoumoriPreview? GetSpeakerTimingPreview(McpMediaSource source, MediaTimeRange range, Guid? timingResultId)
    {
        var requested = SpeakerTimingRanges.OnProjectGrid(range);
        if (timingResultId is not { } id)
        {
            if (CanReuse(mcpTimingPreview))
            {
                return mcpTimingPreview;
            }
            return CanReuse(speakerTimingPreview) ? speakerTimingPreview : null;
        }

        var timing = GetMcpTimingResult(id);
        if (!CanReuse(timing))
        {
            throw new McpOperationException("timing_result_unavailable",
                "The Koumori result must match the media binding and cover the entire requested range.");
        }
        return timing;

        bool CanReuse(KoumoriPreview? preview) =>
            preview is not null && preview.Document.Media == source.Binding && preview.Origin == source.Binding.MediaOrigin &&
            SpeakerTimingRanges.Covers(preview.Result.Range, requested) && IsKoumoriAnalysisSourceCurrent(preview);
    }

    private async Task<(KoumoriPreview? Preview, SpeakerPrecisionTiming Timing)> PrepareSpeakerTimingAsync(
        KoumoriPreview? cached, string? directory, KoumoriAnalysisRange requested,
        AegiTaskExecutionContext context, CancellationToken token)
    {
        if (cached is not null)
        {
            return (cached, SpeakerPrecisionTiming.FromResult(cached.Result, requested, cached.ResultId, true));
        }
        if (directory is null)
        {
            return (null, new("activity_only", null, null));
        }
        if (string.IsNullOrWhiteSpace(directory) || !File.Exists(Path.Combine(directory, "manifest.json")))
        {
            return (null, new("activity_only", "koumori_unavailable", null));
        }
        try
        {
            var preview = await AnalyzeKoumoriCoreAsync(requested, null, token, context);
            return (preview, SpeakerPrecisionTiming.FromResult(preview.Result, requested, preview.ResultId, false));
        }
        catch (Exception error) when (SpeakerPrecisionTiming.IsModelFailure(error))
        {
            System.Diagnostics.Trace.TraceWarning("Could not analyze speaker timing: {0}", error.Message);
            return (null, new("activity_only", "koumori_failed", null));
        }
    }

    private async Task<SpeakerPrecisionTiming> PrepareSpeakerInputAsync(string path, McpMediaSource source,
        KoumoriAnalysisRange requested, SpeakerPrecisionTiming timing, AegiTaskExecutionContext context, CancellationToken token)
    {
        await koumoriGate.WaitAsync(token);
        try
        {
            var audio = await GetKoumoriAudioAsync(source.SourcePath, source.Binding.AudioStreamIndex!.Value,
                source.Binding.MediaOrigin, source.Duration, source.MediaEpoch, source.FileLength, source.FileModified, token, context);
            await SpeakerWaveFile.WriteAnalysisInputAsync(path, audio, requested,
                (done, total) => context.ReportProgress(new("SpeechAnalysis.ProgressDecode", done, total)), token);
            return timing;
        }
        finally
        {
            koumoriGate.Release();
        }
    }

    private async Task RunSpeakerAnalysisCoreAsync(McpMediaSource source, MediaTimeRange range,
        bool extractOverlaps, IReadOnlySet<Guid>? targets, KoumoriPreview? timingPreview,
        CancellationTokenSource lifetime)
    {
        SpeakerAnalysisResult? result = null;
        var publishedPreview = false;
        try
        {
            var koumori = preferences.Koumori.Enabled ? KoumoriModelDirectory : null;
            var snapLimit = preferences.Koumori.MaximumSnapMilliseconds;
            var lifetimeToken = lifetime.Token;
            await applicationContext.Initialization.WaitAsync(lifetimeToken);
            var voices = applicationContext.EffectLibrary.Snapshot.Voices;
            var work = new SpeakerAnalysisTask(this, async context =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, context.CancellationToken);
                var token = linked.Token;
                context.ReportProgress(new("SpeechAnalysis.ProgressLoadModels"));
                var store = new SpeakerModelStore(PreferencesStore.DirectoryPath);
                var speakerBackend = InferencePreferences.Read(PreferencesStore.DirectoryPath, InferenceEngine.Speaker);
                var koumoriBackend = InferencePreferences.Read(PreferencesStore.DirectoryPath, InferenceEngine.Koumori);
                var useVoxLock = extractOverlaps || targets is not null;
                using var models = await Task.Run(() => store.AcquireActive(requireExtraction: targets is not null, includeExtraction: useVoxLock), token);
                var paths = new SpeakerAnalysisModels(models.SegmentationPath, models.EmbeddingPath, models.EnrollmentPath,
                    models.ExtractionPath, models.EmbeddingModelId);
                var package = store.Catalog.Single(item => item.Id == models.EmbeddingModelId);
                context.ReportProgress(new("SpeechAnalysis.ProgressReferences"));
                using var references = new McpMediaArtifactBatch(ScratchDirectory);
                var snapshot = await SpeakerVoiceSnapshot.PrepareAsync(voices, package, paths.VoxLockEnrollPath is not null,
                    applicationContext.SpeakerEmbeddings, references.Stage("voices"), token, targets);
                if (targets is not null && !targets.IsSubsetOf(snapshot.References
                        .Where(sample => sample.CanUseVoxLock)
                        .Select(sample => sample.RoleId)))
                {
                    throw new McpOperationException("speaker_reference_unavailable", Localization.Get("Speaker.ReferenceRequired"));
                }
                var request = new SpeakerAnalysisRequest(source.SourcePath, source.Binding.AudioStreamIndex!.Value,
                    source.Binding.MediaOrigin, range, paths, snapshot.References, koumori, ScratchDirectory, context.ReportProgress)
                {
                    VoiceSnapshot = snapshot,
                    SpeakerBackend = speakerBackend,
                    KoumoriBackend = koumoriBackend,
                    TargetRoleIds = targets?.ToArray(),
                    MaximumSnapMilliseconds = snapLimit,
                    MediaDuration = source.Duration
                };
                var requested = SpeakerTimingRanges.OnProjectGrid(range);
                var prepared = await PrepareSpeakerTimingAsync(timingPreview, koumori, requested, context, token);
                timingPreview = prepared.Preview;
                return await SpeakerAnalysisEngine.AnalyzeAsync(request, token, (path, cancellation) =>
                    PrepareSpeakerInputAsync(path, source, requested, prepared.Timing, context, cancellation));
            });
            var tasks = applicationContext.Tasks;
            var handle = tasks.Submit(work);
            using var cancel = lifetime.Token.Register(() => handle.RequestCancel());
            speakerAnalysisHandle = handle;
            tasks.Changed += OnSpeakerAnalysisTaskChanged;
            try
            {
                PublishSpeakerAnalysisStatus(handle);
                result = await handle.Completion;
            }
            finally
            {
                tasks.Changed -= OnSpeakerAnalysisTaskChanged;
            }

            lifetime.Token.ThrowIfCancellationRequested();
            VerifyMcpMediaSource(source);
            if (timingPreview is not null)
            {
                if (!IsKoumoriAnalysisSourceCurrent(timingPreview))
                {
                    throw new McpOperationException("timing_result_unavailable", "The Koumori timing context changed during analysis.");
                }
                if (!result.TimingReused)
                {
                    speakerTimingPreview = timingPreview;
                }
            }
            var profiles = DocumentSnapshot.Speakers.Concat(voices.Select(item => item.Speaker)).DistinctBy(speaker => speaker.Id).ToDictionary(speaker => speaker.Id);
            var preview = SpeakerAnalysisPreview.Create(result, range, profiles);
            var previous = speakerAudio;
            speakerAudio = result;
            result = null;
            speakerSource = source;
            SpeakerPreview = preview;
            publishedPreview = true;
            DisposeSpeakerAnalysisAudio(previous);
        }
        finally
        {
            DisposeSpeakerAnalysisAudio(result);
            speakerAnalysisHandle = null;
            Volatile.Write(ref lastPublishedSpeakerStatus, null);
            speakerAnalysisCancellation = null;
            pendingSpeakerSource = null;
            lifetime.Dispose();
            if (publishedPreview)
            {
                SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
            }

            SpeakerAnalysisStatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void CancelSpeakerAnalysis()
    {
        if (speakerAnalysisCancellation is { IsCancellationRequested: false } active)
        {
            active.Cancel();
            SpeakerAnalysisStatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void ClearSpeakerAnalysis()
    {
        CancelSpeakerAnalysis();
        ClearSpeakerPreview();
    }

    private void OnSpeakerAnalysisTaskChanged(object? sender, EventArgs args)
    {
        if (Volatile.Read(ref speakerAnalysisHandle) is not { } handle ||
            ReferenceEquals(Volatile.Read(ref lastPublishedSpeakerStatus), handle.Snapshot))
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            PublishSpeakerAnalysisStatus(handle);
        }
        else
        {
            Dispatcher.UIThread.Post(() => PublishSpeakerAnalysisStatus(handle));
        }
    }

    private void PublishSpeakerAnalysisStatus(AegiTaskHandle handle)
    {
        var snapshot = handle.Snapshot;
        if (ReferenceEquals(speakerAnalysisHandle, handle) && !ReferenceEquals(lastPublishedSpeakerStatus, snapshot))
        {
            Volatile.Write(ref lastPublishedSpeakerStatus, snapshot);
            SpeakerAnalysisStatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void DisposeSpeakerAnalysisAudio(SpeakerAnalysisResult? result)
    {
        try
        {
            result?.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogWarning("Speaker analysis", error.Message);
        }
    }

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
        var changed = turn.Assign(role.Id, individual: true) with { Text = text ?? saved?.Text ?? turn.Text };
        SpeakerPreview = preview with
        {
            Speakers = preview.Speakers.Append(role).DistinctBy(speaker => speaker.Id).ToArray(),
            Turns = preview.Turns.Select(item => item.Id == turnId ? changed : item).ToArray()
        };
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    internal (int UpdatedCount, int SkippedCount) AssignSpeakerGroup(Guid resultId, Guid? groupId, Guid speakerId,
        Guid? identityId = null)
    {
        var preview = GetSpeakerPreview(resultId);
        if (groupId.HasValue == identityId.HasValue)
        {
            throw new McpOperationException("invalid_arguments", "Choose exactly one groupId or identityId.");
        }

        var matched = 0;
        var role = FindSpeaker(speakerId);
        var saved = DocumentSnapshot.Subtitles.Select(line => line.Id).ToHashSet();
        var count = 0;
        var turns = preview.Turns.Select(turn =>
        {
            if (groupId.HasValue ? turn.GroupId != groupId : turn.IdentityId != identityId)
            {
                return turn;
            }

            matched++;
            if (!turn.CanAssignGroup(role.Id) || saved.Contains(turn.Id) ||
                (turn.CanApply && turn.SpeakerId == role.Id))
            {
                return turn;
            }

            var changed = turn.Assign(role.Id, individual: false);
            if (changed != turn)
            {
                count++;
            }
            return changed;
        }).ToArray();
        if (matched == 0)
        {
            throw new McpOperationException(groupId.HasValue ? "speaker_group_missing" : "speaker_identity_missing",
                Localization.Get("Speaker.TurnMissing"));
        }
        if (count > 0)
        {
            SpeakerPreview = preview with
            {
                Speakers = preview.Speakers.Append(role).DistinctBy(item => item.Id).ToArray(),
                Turns = turns
            };
            SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
        return (count, matched - count);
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
        if (requested is not null && (turns.Length != requested.Count || turns.Any(turn => !turn.CanApply)))
        {
            throw new McpOperationException("speaker_review_required", Localization.Get("Speaker.ReviewRequired"));
        }
        var lines = turns.Where(turn => turn.CanApply).Select(turn =>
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
            ClearSpeakerPreview();
        }
    }

    private void ClearSpeakerPreview()
    {
        if (SpeakerPreview is null)
        {
            return;
        }

        speakerAuditionCancellation?.Cancel();
        var audio = speakerAudio;
        speakerAudio = null;
        SpeakerPreview = null;
        speakerSource = null;
        DisposeSpeakerAnalysisAudio(audio);
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsSpeakerSourceCurrent(McpMediaSource source) =>
        !closing && source.ProjectGeneration == projectGeneration && source.MediaEpoch == controller.Snapshot.Epoch &&
        source.Binding == DocumentSnapshot.Media && PathsEqual(source.SourcePath, controller.Snapshot.FilePath);
}

using AegiNext.Application;
using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Koumori;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Koumori;
using AegiNext.Mcp.Protocol;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private readonly SpeakerNemotronCache nemotronCache = new();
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
    internal SpeakerAnalysisPreview? SpeakerPreview { get; private set; }
    internal AegiTaskSnapshot? SpeakerAnalysisStatus => speakerAnalysisHandle?.Snapshot;
    internal bool IsSpeakerAnalysisRunning => speakerAnalysisCancellation is not null;
    internal bool IsSpeakerAnalysisCancelling => speakerAnalysisCancellation?.IsCancellationRequested == true ||
        SpeakerAnalysisStatus?.State is AegiTaskState.Cancelling or AegiTaskState.Cancelled;
    internal bool CanAnalyzeSpeakers => !closing && !closeRequested && !IsProjectBusy &&
        controller?.Snapshot is { IsOpening: false, Error: null, FilePath: not null, Duration: { } duration } &&
        duration > MediaTime.Zero && DocumentSnapshot.Media?.AudioStreamIndex is not null;

    internal Task RunSpeakerAnalysisAsync(MediaTimeRange? range = null, CancellationToken cancellationToken = default,
        Guid? timingResultId = null,
        IReadOnlySet<Guid>? roster = null, int? expectedSpeakerCount = null)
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
        if (expectedSpeakerCount is < 1)
        {
            throw new McpOperationException("invalid_arguments", "expectedSpeakerCount must be positive.");
        }
        RefreshKoumoriAnalysisContext();
        var timing = GetSpeakerTimingPreview(source, range, timingResultId);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken, KoumoriContextToken);
        speakerAnalysisCancellation = lifetime;
        pendingSpeakerSource = source;
        SpeakerAnalysisStatusChanged?.Invoke(this, EventArgs.Empty);
        speakerAnalysisCompletion = RunSpeakerAnalysisCoreAsync(source, range, timing, lifetime,
            roster?.ToHashSet(), expectedSpeakerCount);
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

    private async Task<(KoumoriPreview Preview, SpeakerPrecisionTiming Timing)> PrepareSpeakerTimingAsync(
        KoumoriPreview? cached, KoumoriAnalysisRange requested,
        AegiTaskExecutionContext context, CancellationToken token)
    {
        if (cached is not null)
        {
            return (cached, SpeakerPrecisionTiming.FromResult(cached.Result, requested, cached.ResultId, true, cached.Coverage));
        }
        var progress = new SpeakerTimingProgress(context.ReportProgress);
        var preview = await AnalyzeKoumoriCoreAsync(requested, progress, token, context, joint: true,
            retainSpeakerTiming: true);
        return (preview, SpeakerPrecisionTiming.FromResult(preview.Result, requested, preview.ResultId, preview.ReusedTiming, preview.Coverage));
    }

    private async Task PrepareSpeakerInputAsync(string path, McpMediaSource source,
        KoumoriAnalysisRange requested, AegiTaskExecutionContext context, CancellationToken token)
    {
        await koumoriGate.WaitAsync(token);
        try
        {
            var audio = await GetKoumoriAudioAsync(source.SourcePath, source.Binding.AudioStreamIndex!.Value,
                source.Binding.MediaOrigin, source.Duration, source.MediaEpoch, source.FileLength, source.FileModified, token, context);
            await SpeakerWaveFile.WriteAnalysisInputAsync(path, audio, requested,
                (done, total) => context.ReportProgress(new("SpeechAnalysis.ProgressDecode", done, total)), token);
        }
        finally
        {
            koumoriGate.Release();
        }
    }

    private async Task RunSpeakerAnalysisCoreAsync(McpMediaSource source, MediaTimeRange range,
        KoumoriPreview? timingPreview, CancellationTokenSource lifetime, IReadOnlySet<Guid>? roster, int? expectedSpeakerCount)
    {
        SpeakerAnalysisResult? result = null;
        var publishedPreview = false;
        try
        {
            var koumori = preferences.Koumori.Enabled ? KoumoriModelDirectory : null;
            var lifetimeToken = lifetime.Token;
            await applicationContext.Initialization.WaitAsync(lifetimeToken);
            var library = applicationContext.EffectLibrary.Snapshot.Voices;
            if (roster is { Count: > 0 } && !roster.IsSubsetOf(library.Select(v => v.Speaker.Id)))
            {
                throw new McpOperationException("speaker_not_found", Localization.Get("Speaker.NotFound"));
            }
            var voices = library.Where(v => roster is not { Count: > 0 } || roster.Contains(v.Speaker.Id)).ToArray();
            var work = new SpeakerAnalysisTask(this, async context =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, context.CancellationToken);
                var token = linked.Token;
                context.ReportProgress(new("SpeechAnalysis.ProgressLoadModels"));
                var store = new SpeakerModelStore(PreferencesStore.DirectoryPath);
                SpeakerModelCatalog.RequireAnalysisWeights(store.ApplicationModelsDirectory, key => Localization.Get(key));
                var package = store.Catalog.Single(item => item.Id == SpeakerModelCatalog.CAM_PLUS_ID);
                if (!store.IsInstalled(package))
                {
                    throw new InvalidOperationException(Localization.Get("SpeechAnalysis.JointNeedsCam"));
                }
                SpeakerTimingResolver.RequireKoumori(koumori);
                using var cam = await Task.Run(() => store.AcquireEmbedding(package, token), token);
                var paths = new SpeakerAnalysisModels(SpeakerNemotron.Model, cam.Path, null, null, package.Id);
                context.ReportProgress(new("SpeechAnalysis.ProgressReferences"));
                using var references = new McpMediaArtifactBatch(ScratchDirectory);
                var snapshot = await SpeakerVoiceSnapshot.PrepareAsync(voices, package, includeAudio: true,
                    applicationContext.SpeakerEmbeddings, references.Stage("voices"), token);
                var request = new SpeakerAnalysisRequest(range, paths, snapshot, nemotronCache, expectedSpeakerCount,
                    ScratchDirectory, context.ReportProgress);
                var requested = SpeakerTimingRanges.OnProjectGrid(range);
                var prepared = await PrepareSpeakerTimingAsync(timingPreview, requested, context, token);
                timingPreview = prepared.Preview;
                return await SpeakerAnalysisEngine.AnalyzeAsync(request, prepared.Timing,
                    (path, cancellation) => PrepareSpeakerInputAsync(path, source, requested, context, cancellation), token);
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
                if (!result.TimingReused || timingPreview.ReusedTiming)
                {
                    speakerTimingPreview = timingPreview;
                }
            }
            var profiles = DocumentSnapshot.Speakers.Concat(voices.Select(item => item.Speaker)).DistinctBy(speaker => speaker.Id).ToDictionary(speaker => speaker.Id);
            var preview = SpeakerAnalysisPreview.Create(result, range, profiles, number => Localization.Format("Speaker.Number", number))
                with
                {
                    ExpectedSpeakerCount = expectedSpeakerCount,
                    RosterRoleIds = roster is { Count: > 0 } ? voices.Select(v => v.Speaker.Id).ToArray() : []
                };
            var previous = speakerAudio;
            speakerAudio = result;
            result = null;
            speakerSource = source;
            ResetSpeakerEdits();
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
        AssignSpeakerTurn(preview, turn, FindSpeaker(speakerId), text);
    }

    internal void CreateAnonymousSpeaker(Guid resultId, Guid turnId)
    {
        var preview = GetSpeakerPreview(resultId);
        var turn = FindSpeakerTurn(preview, turnId);
        if (preview.TimingMode != "koumori_joint" || turn.SpeakerId != Guid.Empty ||
            DocumentSnapshot.Subtitles.Any(line => line.Id == turnId))
        {
            return;
        }
        var names = preview.Speakers.Concat(DocumentSnapshot.Speakers).Concat(SpeakerProfiles)
            .Select(speaker => speaker.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = preview.Speakers.Count + 1;
        var name = Localization.Format("Speaker.Number", number);
        for (var i = 0; i < names.Count && names.Contains(name); i++)
        {
            name = Localization.Format("Speaker.Number", ++number);
        }
        // Keep this identity in the review preview until subtitles are applied.
        var role = new ProjectSpeaker
        {
            Id = Guid.NewGuid(), Name = name, Color = SpeakerVoiceLibraryService.SpeakerColor((uint)(number - 1))
        };
        AssignSpeakerTurn(preview, turn, role, null);
    }

    private void AssignSpeakerTurn(SpeakerAnalysisPreview preview, SpeakerTurnPreview turn, ProjectSpeaker role, string? text)
    {
        var turnId = turn.Id;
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
        if (saved is null)
        {
            RememberSpeakerEdit(preview);
        }
        else
        {
            ResetSpeakerEdits();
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

        var role = FindSpeaker(speakerId);
        var saved = DocumentSnapshot.Subtitles.Select(line => line.Id).ToHashSet();
        var (turns, count, matched) = SpeakerReview.AssignGroup(preview, groupId, identityId, role, saved);
        if (matched == 0)
        {
            throw new McpOperationException(groupId.HasValue ? "speaker_group_missing" : "speaker_identity_missing",
                Localization.Get("Speaker.TurnMissing"));
        }
        if (count > 0)
        {
            RememberSpeakerEdit(preview);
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
        var lines = SpeakerReview.SelectSubtitles(preview, turnIds)
            ?? throw new McpOperationException("speaker_review_required", Localization.Get("Speaker.ReviewRequired"));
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
        ResetSpeakerEdits();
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
        ResetSpeakerEdits();
        SpeakerPreview = null;
        speakerSource = null;
        DisposeSpeakerAnalysisAudio(audio);
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsSpeakerSourceCurrent(McpMediaSource source) =>
        !closing && source.ProjectGeneration == projectGeneration && source.MediaEpoch == controller.Snapshot.Epoch &&
        source.Binding == DocumentSnapshot.Media && PathsEqual(source.SourcePath, controller.Snapshot.FilePath);
}

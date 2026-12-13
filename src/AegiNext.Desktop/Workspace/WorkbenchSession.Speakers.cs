using AegiNext.Application;
using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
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
        IReadOnlyList<KoumoriAnalysisRange>? precomputedRanges = null;
        if (timingResultId is { } id)
        {
            var timing = GetMcpTimingResult(id);
            if (timing.Document.Media != source.Binding)
            {
                throw new McpOperationException("timing_result_unavailable", "No completed Koumori result matches the current project and media.");
            }

            precomputedRanges = SpeakerTimingRanges.ToRequestSamples(timing.Result.Segments, timing.Origin,
                source.Binding.MediaOrigin, range);
        }

        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken);
        speakerAnalysisCancellation = lifetime;
        pendingSpeakerSource = source;
        SpeakerAnalysisStatusChanged?.Invoke(this, EventArgs.Empty);
        speakerAnalysisCompletion = RunSpeakerAnalysisCoreAsync(source, range, extractOverlaps,
            targets, precomputedRanges, lifetime);
        return speakerAnalysisCompletion;
    }

    private async Task RunSpeakerAnalysisCoreAsync(McpMediaSource source, MediaTimeRange range,
        bool extractOverlaps, IReadOnlySet<Guid>? targets, IReadOnlyList<KoumoriAnalysisRange>? precomputedRanges,
        CancellationTokenSource lifetime)
    {
        SpeakerAnalysisResult? result = null;
        var publishedPreview = false;
        try
        {
            var koumori = preferences.Koumori.Enabled ? KoumoriModelDirectory : null;
            var snapLimit = preferences.Koumori.MaximumSnapMilliseconds;
            var work = new SpeakerAnalysisTask(this, async context =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, context.CancellationToken);
                var token = linked.Token;
                context.ReportProgress(new("SpeechAnalysis.ProgressReferences"));
                using var references = new McpMediaArtifactBatch(ScratchDirectory);
                var samples = await applicationContext.EffectLibrary.CaptureVoiceSamplesAsync(references.Stage("voices"), token);
                if (targets is not null && !targets.IsSubsetOf(samples
                        .Where(sample => targets.Contains(sample.Speaker.Id) &&
                            new SpeakerWaveFile(sample.AudioPath).SampleCount >= SpeakerVoxLock.MINIMUM_REFERENCE_SAMPLES)
                        .Select(sample => sample.Speaker.Id)))
                {
                    throw new McpOperationException("speaker_reference_unavailable", Localization.Get("Speaker.ReferenceRequired"));
                }
                context.ReportProgress(new("SpeechAnalysis.ProgressLoadModels"));
                var store = new SpeakerModelStore(PreferencesStore.DirectoryPath);
                var useVoxLock = extractOverlaps || targets is not null;
                using var models = await Task.Run(() => store.AcquireActive(requireExtraction: targets is not null, includeExtraction: useVoxLock), token);
                var paths = new SpeakerAnalysisModels(models.SegmentationPath, models.EmbeddingPath, models.EnrollmentPath,
                    models.ExtractionPath, models.EmbeddingModelId);
                var request = new SpeakerAnalysisRequest(source.SourcePath, source.Binding.AudioStreamIndex!.Value,
                    source.Binding.MediaOrigin, range, paths, samples.Select(sample =>
                        new SpeakerVoiceReference(sample.Speaker.Id, sample.Speaker.Name, sample.AudioPath)).ToArray(),
                    koumori, ScratchDirectory, context.ReportProgress)
                {
                    TargetRoleIds = targets?.ToArray(),
                    MaximumSnapMilliseconds = snapLimit,
                    PrecomputedRanges = precomputedRanges
                };
                return await SpeakerAnalysisEngine.AnalyzeAsync(request, token);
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
            var profiles = DocumentSnapshot.Speakers.Concat(SpeakerProfiles).DistinctBy(speaker => speaker.Id).ToDictionary(speaker => speaker.Id);
            var identities = new Dictionary<int, ProjectSpeaker>();
            var groups = new Dictionary<string, (Guid GroupId, ProjectSpeaker Role, AnalyzedSpeaker Evidence)>(StringComparer.Ordinal);
            foreach (var speaker in result.Speakers)
            {
                var identity = speaker.IdentityIndex ?? groups.Count;
                if (!identities.TryGetValue(identity, out var role))
                {
                    role = speaker.RoleId is { } id && profiles.TryGetValue(id, out var known) ? known : new ProjectSpeaker
                    {
                        Id = speaker.RoleId ?? Guid.NewGuid(),
                        Name = speaker.RoleId.HasValue ? speaker.DisplayName : Localization.Format("Speaker.Number", identities.Count + 1),
                        Color = SpeakerVoiceLibraryService.SpeakerColor((uint)identities.Count)
                    };
                    identities.Add(identity, role);
                }
                groups.Add(speaker.SpeakerId, (Guid.NewGuid(), role, speaker));
            }
            var turns = result.Turns.Select(turn =>
            {
                var found = groups.TryGetValue(turn.SpeakerId, out var group);
                var evidence = group.Evidence;
                return new SpeakerTurnPreview(Guid.NewGuid(), group.Role?.Id ?? Guid.Empty,
                    turn.Start, turn.End, string.Empty, turn.IsOverlap,
                    turn.ReviewReason, turn.IsolatedAudioPath is not null, turn.Index, evidence?.MatchScore)
                {
                    GroupId = found ? group.GroupId : null,
                    SuggestedSpeakerId = turn.SuggestedSpeakerId ?? evidence?.SuggestedSpeakerId,
                    LocalCandidates = turn.LocalCandidates,
                    Candidates = evidence?.Candidates ?? [],
                    SampleEvidence = evidence?.SampleEvidence ?? [],
                    EvidenceSamples = evidence?.EvidenceSamples ?? 0,
                    EvidenceCount = evidence?.EvidenceCount ?? 0
                };
            }).ToArray();
            var preview = new SpeakerAnalysisPreview(result.ResultId, range.Start, range.End,
                identities.Values.DistinctBy(role => role.Id).ToArray(), turns)
            {
                TimingMode = result.TimingMode,
                TimingFallbackReason = result.TimingFallbackReason
            };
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

    internal int AssignSpeakerGroup(Guid resultId, Guid groupId, Guid speakerId)
    {
        var preview = GetSpeakerPreview(resultId);
        if (!preview.Turns.Any(item => item.GroupId == groupId))
        {
            throw new McpOperationException("speaker_group_missing", Localization.Get("Speaker.TurnMissing"));
        }

        var role = FindSpeaker(speakerId);
        var saved = DocumentSnapshot.Subtitles.Select(line => line.Id).ToHashSet();
        var count = 0;
        var turns = preview.Turns.Select(turn =>
        {
            if (turn.GroupId != groupId || turn.IsIndividuallyReviewed || saved.Contains(turn.Id))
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
        if (count > 0)
        {
            SpeakerPreview = preview with
            {
                Speakers = preview.Speakers.Append(role).DistinctBy(item => item.Id).ToArray(),
                Turns = turns
            };
            SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
        return count;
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

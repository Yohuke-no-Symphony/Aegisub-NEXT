using System.Security.Cryptography;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Inference;
using AegiNext.Desktop.Koumori;
using AegiNext.Desktop.Speech;
using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private readonly SemaphoreSlim koumoriGate = new(1, 1);
    private readonly KoumoriSnapCache koumoriSnapCache = new();
    private CancellationTokenSource? koumoriSnapCancellation;
    private Task koumoriSnapCompletion = Task.CompletedTask;
    private KoumoriAnalyzer? koumoriAnalyzer;
    private string? koumoriModelIdentity;
    private InferenceBackend? koumoriBackendPreference;
    private InferenceBackend? koumoriLoadedPreference;
    private bool koumoriBackendInitialized;
    private KoumoriMediaSource? koumoriAudioSource;
    private string? koumoriAudioIdentity;
    private long koumoriAudioEpoch;
    private int koumoriForegroundRequests;
    private CancellationTokenSource koumoriContextCancellation = new();
    internal CancellationToken KoumoriContextToken => koumoriContextCancellation.Token;
    private string? koumoriContextIdentity;

    internal event EventHandler? KoumoriContextChanged;

    internal bool CanAnalyzeKoumori => !closing && preferences.Koumori.Enabled &&
        controller.MediaInfo?.AudioStreamIndex is not null && controller.Snapshot.FilePath is not null &&
        !controller.Snapshot.IsOpening && controller.Snapshot.Error is null &&
        controller.Snapshot.Duration is { } duration && duration > MediaTime.Zero;

    private string KoumoriModelDirectory => preferences.Koumori.ResolvedModelDirectory;

    internal void RefreshKoumoriBackend()
    {
        var preference = InferencePreferences.Read(PreferencesStore.DirectoryPath, InferenceEngine.Koumori);
        koumoriBackendInitialized = true;
        if (koumoriBackendPreference == preference || closing)
        {
            return;
        }

        koumoriBackendPreference = preference;
        mcpTimingPreview = null;
        speakerTimingPreview = null;
        koumoriSnapCancellation?.Cancel();
        ResetKoumoriSnapContext();
        var release = ReleaseObsoleteKoumoriAnalyzerAsync();
        koumoriSnapCompletion = koumoriSnapCompletion.IsCompleted ? release : Task.WhenAll(koumoriSnapCompletion, release);
        QueueKoumoriSnapAnalysis();
    }

    private async Task ReleaseObsoleteKoumoriAnalyzerAsync()
    {
        await koumoriGate.WaitAsync();
        try
        {
            if (koumoriAnalyzer is not null && koumoriLoadedPreference != koumoriBackendPreference)
            {
                var obsolete = koumoriAnalyzer;
                koumoriAnalyzer = null;
                koumoriModelIdentity = null;
                await obsolete.DisposeAsync();
            }
        }
        finally
        {
            koumoriGate.Release();
        }
    }

    internal async Task<KoumoriPreview> AnalyzeKoumoriAsync(CancellationToken cancellationToken, IProgress<double>? progress,
        bool commitDrafts = true, Action<AegiTaskHandle<KoumoriPreview>>? observeTask = null)
    {
        if (!CanAnalyzeKoumori || (commitDrafts ? !TryCommitDrafts() : HasProjectDrafts))
        {
            throw new InvalidOperationException(Localization.Get("Koumori.Unavailable"));
        }
        RefreshKoumoriAnalysisContext();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, koumoriContextCancellation.Token);
        var token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        koumoriSnapCancellation?.Cancel();
        koumoriSnapCache.CancelPending();
        koumoriForegroundRequests++;
        try
        {
            var handle = applicationContext.Tasks.Submit(new KoumoriAnalysisTask(this, token, progress));
            using var cancellation = token.Register(() => handle.RequestCancel());
            observeTask?.Invoke(handle);
            var preview = await handle.Completion;
            token.ThrowIfCancellationRequested();
            if (IsKoumoriAnalysisSourceCurrent(preview))
            {
                mcpTimingPreview = preview;
            }

            return preview;
        }
        finally
        {
            koumoriForegroundRequests--;
            QueueKoumoriSnapAnalysis();
        }
    }

    internal async Task<KoumoriPreview> ExecuteKoumoriAnalysisAsync(AegiTaskExecutionContext context,
        CancellationToken cancellationToken, IProgress<double>? progress)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken,
            cancellationToken, ProjectOperationsToken);
        return await AnalyzeKoumoriCoreAsync(null, new Progress<KoumoriAnalysisProgress>(value =>
        {
            context.ReportProgress(new("SpeechAnalysis.ProgressTiming", value.CompletedFrames, value.TotalFrames));
            progress?.Report(value.Fraction);
        }), lifetime.Token, context);
    }

    private async Task<KoumoriPreview> AnalyzeKoumoriCoreAsync(KoumoriAnalysisRange? range,
        IProgress<KoumoriAnalysisProgress>? progress, CancellationToken cancellationToken, AegiTaskExecutionContext? stages = null,
        bool joint = false, bool retainSpeakerTiming = false)
    {
        RefreshKoumoriAnalysisContext();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, koumoriContextCancellation.Token);
        cancellationToken = lifetime.Token;
        if (!CanAnalyzeKoumori)
        {
            throw new InvalidOperationException(Localization.Get("Koumori.Unavailable"));
        }
        var snapshot = controller.Snapshot;
        var path = snapshot.FilePath!;
        var media = controller.MediaInfo!;
        var source = editor.Snapshot;
        var binding = workflow.IsPreviewBindingSynchronized() ? source.Media : null;
        var streamIndex = binding?.AudioStreamIndex ?? media.AudioStreamIndex!.Value;
        var origin = binding?.MediaOrigin ?? media.Start ?? MediaTime.Zero;
        var duration = snapshot.Duration!.Value;
        var generation = projectGeneration;
        var directory = KoumoriModelDirectory;
        var preference = koumoriBackendPreference;
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException(Localization.Get("Koumori.ManualDirectoryRequired"));
        }
        var stamp = new FileInfo(path);
        var length = stamp.Length;
        var modified = stamp.LastWriteTimeUtc;
        await koumoriGate.WaitAsync(cancellationToken);
        try
        {
            stages?.ReportProgress(new("SpeechAnalysis.ProgressLoadModels"));
            var manifest = await File.ReadAllBytesAsync(Path.Combine(directory, "manifest.json"), cancellationToken);
            var identity = directory + ":" + Convert.ToHexString(SHA256.HashData(manifest));
            if (koumoriAnalyzer is null || identity != koumoriModelIdentity || preference != koumoriLoadedPreference)
            {
                var loaded = await KoumoriAnalyzer.LoadWithBackendAsync(directory, preference, cancellationToken,
                    InferencePreferences.CoreMLCacheDirectory);
                if (koumoriAnalyzer is not null)
                {
                    await koumoriAnalyzer.DisposeAsync();
                }
                koumoriAnalyzer = loaded;
                koumoriModelIdentity = identity;
                koumoriLoadedPreference = preference;
            }
            var analyzer = koumoriAnalyzer;
            var audio = await GetKoumoriAudioAsync(path, streamIndex, origin, duration, snapshot.Epoch,
                length, modified, cancellationToken, stages);
            if (range is { } requested)
            {
                range = new(Math.Clamp(requested.StartSample, 0, audio.SampleCount), Math.Clamp(requested.EndSample, 0, audio.SampleCount));
            }
            stages?.ReportProgress(new("SpeechAnalysis.ProgressTiming"));
            SpeakerTimingCache? cache = null;
            SpeakerFrameCoverage? coverage = null;
            KoumoriAnalysisResult result;
            var reused = false;
            if (joint && range is { } selection)
            {
                if (retainSpeakerTiming)
                {
                    cache = new(PreferencesStore.DirectoryPath, path, streamIndex, length, modified, origin, duration,
                        selection, identity, analyzer.ModelId, preference);
                }
                var hit = cache is null ? null : await cache.ReadAsync(cancellationToken);
                reused = hit is not null;
                coverage = hit?.Coverage;
                result = hit?.Result ?? await analyzer.AnalyzeSpeakerTimingAsync(audio, selection, progress, cancellationToken);
            }
            else
            {
                result = await analyzer.AnalyzeAsync(audio, range, progress, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            stamp.Refresh();
            if (!stamp.Exists || stamp.Length != length || stamp.LastWriteTimeUtc != modified || closing ||
                generation != projectGeneration || snapshot.Epoch != controller.Snapshot.Epoch ||
                path != controller.Snapshot.FilePath || directory != KoumoriModelDirectory || identity != ReadKoumoriModelIdentity(directory))
            {
                throw new OperationCanceledException(Localization.Get("Koumori.ContextChanged"), cancellationToken);
            }
            if (!reused && cache is not null && SpeakerFrameCoverage.Capture(result, cancellationToken) is { } frames)
            {
                coverage = frames;
                await cache.WriteAsync(result, frames, cancellationToken);
            }
            return new(source, generation, snapshot.Epoch, path, origin, duration, directory, identity, length, modified, result)
            {
                BackendPreference = preference, ReusedTiming = reused, Coverage = coverage
            };
        }
        finally
        {
            koumoriGate.Release();
        }
    }

    private async Task<KoumoriMediaSource> GetKoumoriAudioAsync(string path, int streamIndex, MediaTime origin,
        MediaTime duration, long epoch, long length, DateTime modified, CancellationToken token, AegiTaskExecutionContext? stages)
    {
        var identity = FormattableString.Invariant($"{KoumoriMediaSource.PCM_CONTRACT}|{Path.GetFullPath(path)}|{streamIndex}|{origin}|{duration}|{length}|{modified.Ticks}|{epoch}");
        if (koumoriAudioSource is null || koumoriAudioSource.IsCanceled || identity != koumoriAudioIdentity)
        {
            stages?.ReportProgress(new("SpeechAnalysis.ProgressDecode"));
            await ReleaseKoumoriAudioSourceAsync();
            var cacheName = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity))) + ".f32";
            koumoriAudioSource = await KoumoriMediaSource.OpenAsync(path, streamIndex, origin, duration,
                Path.Combine(ScratchDirectory, "koumori", cacheName), token);
            koumoriAudioIdentity = identity;
            koumoriAudioEpoch = epoch;
        }

        return koumoriAudioSource;
    }

    internal bool IsKoumoriPreviewCurrent(KoumoriPreview preview) =>
        ReferenceEquals(preview.Document, editor.Snapshot) && !HasProjectDrafts && SceneEditing.GestureTarget is null &&
        IsKoumoriAnalysisSourceCurrent(preview);

    internal bool IsKoumoriPreviewContextCurrent(KoumoriPreview preview) => CanAnalyzeKoumori &&
        preview.Generation == projectGeneration && preview.MediaEpoch == controller.Snapshot.Epoch &&
        preview.Document.Media == editor.Snapshot.Media && preview.Duration == controller.Snapshot.Duration &&
        preview.MediaPath == controller.Snapshot.FilePath && preview.ModelDirectory == KoumoriModelDirectory &&
        preview.BackendPreference == koumoriBackendPreference;

    private bool IsKoumoriAnalysisSourceCurrent(KoumoriPreview preview) => !IsProjectBusy &&
        IsKoumoriPreviewContextCurrent(preview) && IsKoumoriPreviewFilesCurrent(preview);

    private static string ReadKoumoriModelIdentity(string directory)
    {
        using var stream = File.OpenRead(Path.Combine(directory, "manifest.json"));
        return directory + ":" + Convert.ToHexString(SHA256.HashData(stream));
    }

    private static bool IsKoumoriPreviewFilesCurrent(KoumoriPreview preview)
    {
        try
        {
            var file = new FileInfo(preview.MediaPath);
            return file.Exists && file.Length == preview.FileLength && file.LastWriteTimeUtc == preview.LastWriteTimeUtc &&
                ReadKoumoriModelIdentity(preview.ModelDirectory) == preview.ModelIdentity;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string KoumoriModelStamp()
    {
        if (string.IsNullOrWhiteSpace(KoumoriModelDirectory))
        {
            return "unconfigured";
        }
        try
        {
            var file = new FileInfo(Path.Combine(KoumoriModelDirectory, "manifest.json"));
            return file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "missing";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "unavailable";
        }
    }

    internal int ApplyKoumoriPreview(KoumoriPreview preview, IReadOnlyList<MediaTimeRange> intervals)
    {
        if (!IsKoumoriPreviewCurrent(preview))
        {
            throw new InvalidOperationException(Localization.Get("Koumori.ContextChanged"));
        }
        if (intervals.Any(value => value.Start < MediaTime.Zero || value.End > preview.Duration))
        {
            throw new InvalidDataException(Localization.Get("Koumori.InvalidInterval"));
        }
        ViewModel.CancelGestures();
        InvalidateTimingSession();
        var result = KoumoriProjectBuilder.Add(preview.Document, intervals, Localization.Get("Koumori.Track"));
        editor.Apply("Automatic subtitle timing", _ => result);
        return intervals.Count;
    }

    internal async Task AuditionKoumoriAsync(KoumoriPreview preview, MediaTimeRange interval, CancellationToken cancellationToken)
    {
        if (!IsKoumoriPreviewCurrent(preview))
        {
            throw new InvalidOperationException(Localization.Get("Koumori.ContextChanged"));
        }
        await controller.PlayRangeAsync(preview.Origin + interval.Start, preview.Origin + interval.End, false, cancellationToken);
    }

    private void QueueKoumoriSnapAnalysis()
    {
        if (closing)
        {
            return;
        }
        RefreshKoumoriAnalysisContext();
        var timeline = ViewModel.Timeline;
        timeline.IsKoumoriAvailable = preferences.Koumori.Enabled;
        timeline.KoumoriMaximumSnapMilliseconds = preferences.Koumori.MaximumSnapMilliseconds;
        if (!CanAnalyzeKoumori || (!preferences.Koumori.SnapEnabled && !timeline.IsClassicTimingEnabled &&
            koumoriPreparationRequest is null))
        {
            koumoriSnapCancellation?.Cancel();
            koumoriSnapCache.CancelPending();
            timeline.KoumoriBoundaries = [];
            timeline.SetKoumoriSnapStatus(KoumoriSnapState.Idle);
            return;
        }
        var sampleCount = controller.Snapshot.Duration!.Value.ToTimestamp(new(1, KoumoriAnalyzer.SAMPLE_RATE), MediaTimeRounding.TO_EVEN).Value;
        var required = KoumoriSnapCache.RequiredRange(timeline.ViewStart, timeline.VisibleDuration,
            preferences.Koumori.MaximumSnapMilliseconds, sampleCount);
        if (koumoriForegroundRequests > 0)
        {
            PublishKoumoriSnapState(required, true);
            return;
        }
        if (!koumoriSnapCache.TryRequest(required, sampleCount, out var request))
        {
            PublishKoumoriSnapState(required);
            return;
        }
        koumoriSnapCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ProjectOperationsToken, koumoriContextCancellation.Token);
        koumoriSnapCancellation = cancellation;
        PublishKoumoriSnapState(required);
        var operation = UpdateKoumoriSnapAsync(request!, cancellation);
        koumoriSnapCompletion = koumoriSnapCompletion.IsCompleted ? operation : Task.WhenAll(koumoriSnapCompletion, operation);
    }

    private void PublishKoumoriSnapState(KoumoriAnalysisRange required, bool foreground = false)
    {
        var timeline = ViewModel.Timeline;
        timeline.KoumoriBoundaries = koumoriSnapCache.Boundaries;
        var state = koumoriSnapCache.GetState(required);
        if (foreground && state == KoumoriSnapState.Idle)
        {
            state = KoumoriSnapState.Analyzing;
        }
        timeline.SetKoumoriSnapStatus(state,
            koumoriSnapCache.HasCandidates(required, KoumoriBoundaryKind.Start),
            koumoriSnapCache.HasCandidates(required, KoumoriBoundaryKind.End),
            koumoriSnapCache.Error);
    }

    private void RefreshKoumoriAnalysisContext()
    {
        RefreshSpeakerContext();
        if (!koumoriBackendInitialized && preferences.Koumori.Enabled)
        {
            koumoriBackendPreference = InferencePreferences.Read(PreferencesStore.DirectoryPath, InferenceEngine.Koumori);
            koumoriBackendInitialized = true;
        }
        var snapshot = controller.Snapshot;
        if (koumoriAudioSource is not null && snapshot.Epoch != koumoriAudioEpoch)
        {
            koumoriAudioSource.Cancel();
        }
        var modelStamp = preferences.Koumori.Enabled ? KoumoriModelStamp() : "disabled";
        var binding = editor.Snapshot.Media;
        var identity = $"{projectGeneration}:{snapshot.Epoch}:{snapshot.FilePath}:{snapshot.Duration}:{binding?.MediaOrigin}:" +
            $"{binding?.AudioStreamIndex}:{KoumoriModelDirectory}:{modelStamp}:{preferences.Koumori.Enabled}";
        if (identity == koumoriContextIdentity)
        {
            return;
        }
        koumoriContextIdentity = identity;
        mcpTimingPreview = null;
        speakerTimingPreview = null;
        koumoriPreparationRequest = null;
        koumoriSnapCancellation?.Cancel();
        koumoriContextCancellation.Cancel();
        koumoriContextCancellation.Dispose();
        koumoriContextCancellation = new();
        ResetKoumoriSnapContext();
        ViewModel.CancelGestures();
        KoumoriContextChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ResetKoumoriSnapContext()
    {
        koumoriSnapCache.SetContext($"{koumoriContextIdentity}:{koumoriBackendPreference}");
        ViewModel.Timeline.KoumoriBoundaries = [];
        ViewModel.Timeline.SetKoumoriSnapStatus(KoumoriSnapState.Idle);
    }

    private async ValueTask ReleaseKoumoriAudioSourceAsync()
    {
        var source = koumoriAudioSource;
        koumoriAudioSource = null;
        koumoriAudioIdentity = null;
        if (source is not null)
        {
            await source.DisposeAsync();
        }
    }

    private async Task UpdateKoumoriSnapAsync(KoumoriSnapRequest request, CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(350, cancellation.Token);
            var preview = await AnalyzeKoumoriCoreAsync(request.Range, null, cancellation.Token);
            if (closing || !koumoriSnapCache.Complete(request, preview.Result.Boundaries))
            {
                return;
            }
            QueueKoumoriSnapAnalysis();
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(koumoriSnapCache.PendingRequest, request))
            {
                koumoriSnapCache.CancelPending();
            }
        }
        catch (Exception error)
        {
            if (!closing && koumoriSnapCache.Fail(request, error.Message))
            {
                QueueKoumoriSnapAnalysis();
            }
        }
        finally
        {
            if (ReferenceEquals(koumoriSnapCancellation, cancellation))
            {
                koumoriSnapCancellation = null;
            }
            cancellation.Dispose();
        }
    }
}

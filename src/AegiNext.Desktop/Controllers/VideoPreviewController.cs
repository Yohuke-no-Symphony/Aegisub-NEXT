using AegiNext.Core.Timing;
using AegiNext.Media.Audio;
using AegiNext.Media.Decoding;
using AegiNext.Media.Playback;
using AegiNext.Media.Preview;
using AegiNext.Desktop.Rendering;

namespace AegiNext.Desktop.Controllers;

/// <summary>
/// Connect media sessions to the UI; prepare the serial conversion for optimal performance. Independent deliveries should be verified against the main clock to ensure accurate frame intervals.
/// The file identity, playback count, and preview revisions all contribute to the rejection of outdated images.
/// </summary>
public sealed partial class VideoPreviewController : IAsyncDisposable
{
    private readonly Func<string, CancellationToken, Task<VideoPreviewMedia>> probe;
    private readonly Func<string, int, Func<MediaTime?>?, VideoDecoderOptions, VideoPlaybackSession> sessionFactory;
    private readonly Func<string, int, MediaTime, CancellationToken, Task<AudioPlaybackSession>>? audioFactory;
    private readonly Func<IVideoPreviewConverter> converterFactory;
    private readonly Func<Action, CancellationToken, Task> dispatch;
    private readonly Action<VideoPreviewUpdate> present;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly SemaphoreSlim dispatchGate = new(1, 1);
    private VideoPreviewRun? current;
    private VideoPreviewSnapshot? terminalSnapshot;
    private string? requestedPath;
    private long epoch;
    private long revision;
    private long commandSequence;
    private Task? pendingSeek;
    private MediaTime pendingSeekTarget;
    private bool pendingSeekResumePlayback;
    private VideoPreviewSeekMode pendingSeekMode;
    private long pendingSeekEpoch;
    private long pendingSeekSequence;
    private long pendingSeekPresentationRevision;
    private bool opening;
    private bool closed;
    private Task? closeTask;
    private TaskCompletionSource<bool>? operationsDrained;
    private int activeOperations;
    private int disposed;
    private float volume = 1;

    /// <summary>The size of the screen used for audio media placeholders comes from this source. The workbench is provided in the dimensions of a project canvas, ensuring that the subtitle overlay is consistent with the video project.</summary>
    internal Func<(int Width, int Height)> AudioOnlyCanvas { get; set; } = static () => (1920, 1080);

    private VideoPlaybackSession CreateAudioOnlySession(VideoPreviewMedia media, Func<MediaTime?>? audioClock)
    {
        var (width, height) = AudioOnlyCanvas();
        var start = media.Start ?? MediaTime.Zero;
        var duration = media.Duration;
        return new(_ => new AudioOnlyFrameSource(width, height, start, duration), externalPosition: audioClock);
    }
    private bool muted;
    private VideoDecodeMode decodeMode;
    private bool switchingDecodeMode;

    /// <summary>
    /// Use real detection, decoding, and SDR conversion services to create controllers; UI scheduling must return tasks that can be waited for completion.
    /// The image retrieval process must be completed quickly. Do not wait synchronously for the asynchronous operations of this controller.
    /// </summary>
    public VideoPreviewController(Func<Action, CancellationToken, Task> dispatch, Action<VideoPreviewUpdate> present,
        Func<IVideoPreviewConverter>? converterFactory = null)
        : this(VideoPreviewProbe.ProbeAsync,
            (path, index, clock, options) => new(token => VideoFrameNavigator.Open(path, index, options, token), externalPosition: clock),
            converterFactory ?? (static () => new AudioOnlyPreviewConverter(new SdrVideoConverter())), dispatch, present, AudioPlaybackSession.OpenAsync)
    {
    }

    /// <summary>
    /// Services that do not rely on the window system are injected into the system. The session factory must return new instances that have not yet been opened.
    /// The image retrieval process must be completed quickly. Do not wait synchronously for the asynchronous operations of this controller.
    /// </summary>
    public VideoPreviewController(
        Func<string, CancellationToken, Task<VideoPreviewMedia>> probe,
        Func<string, int, VideoPlaybackSession> sessionFactory,
        Func<IVideoPreviewConverter> converterFactory,
        Func<Action, CancellationToken, Task> dispatch,
        Action<VideoPreviewUpdate> present)
        : this(probe, (path, index, _, _) => sessionFactory(path, index), converterFactory, dispatch, present)
    {
        ArgumentNullException.ThrowIfNull(sessionFactory);
    }

    /// <summary>
    /// The audio and video sessions and the main audio clock were injected; audio creation failed, but it was made available through the snapshot. The video remains available.
    /// </summary>
    public VideoPreviewController(
        Func<string, CancellationToken, Task<VideoPreviewMedia>> probe,
        Func<string, int, Func<MediaTime?>?, VideoPlaybackSession> sessionFactory,
        Func<IVideoPreviewConverter> converterFactory,
        Func<Action, CancellationToken, Task> dispatch,
        Action<VideoPreviewUpdate> present,
        Func<string, int, MediaTime, CancellationToken, Task<AudioPlaybackSession>>? audioFactory)
        : this(probe, (path, index, clock, _) => sessionFactory(path, index, clock), converterFactory, dispatch, present, audioFactory)
    {
        ArgumentNullException.ThrowIfNull(sessionFactory);
    }

    /// <summary>The session factory is configured to receive decoding options. This allows for the simultaneous activation and switching between different decoding backends within the same workflow.</summary>
    public VideoPreviewController(
        Func<string, CancellationToken, Task<VideoPreviewMedia>> probe,
        Func<string, int, Func<MediaTime?>?, VideoDecoderOptions, VideoPlaybackSession> sessionFactory,
        Func<IVideoPreviewConverter> converterFactory,
        Func<Action, CancellationToken, Task> dispatch,
        Action<VideoPreviewUpdate> present,
        Func<string, int, MediaTime, CancellationToken, Task<AudioPlaybackSession>>? audioFactory = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(converterFactory);
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(present);
        this.probe = probe;
        this.sessionFactory = sessionFactory;
        this.audioFactory = audioFactory;
        this.converterFactory = converterFactory;
        this.dispatch = dispatch;
        this.present = present;
    }

    /// <summary>Obtains the currently effective decoding mode. This information is used for the next time when the media is opened.</summary>
    public VideoDecodeMode DecodeMode
    {
        get
        {
            lock (gate)
            {
                return decodeMode;
            }
        }
    }

    internal void ConfigureDecodeMode(VideoDecodeMode mode)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (requestedPath is not null || opening)
            {
                throw new InvalidOperationException("Once media is open, use the decoder-switching workflow to change the decoding mode.");
            }

            decodeMode = mode;
        }
    }

    public VideoPreviewSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                return GetSnapshotUnderLock();
            }
        }
    }

    public VideoPreviewMedia? MediaInfo
    {
        get
        {
            lock (gate)
            {
                return opening ? null : current?.Media;
            }
        }
    }

    internal void InvalidatePreview()
    {
        lock (gate)
        {
            if (!closed)
            {
                revision++;
                current?.ConversionCancellation?.Cancel();
                ClearPreparedFramesUnderLock(current);
                if (current is { } run)
                {
                    PulsePresentationUnderLock(run);
                }
            }
        }
    }

    internal Task RefreshPausedPreviewAsync()
    {
        lock (gate)
        {
            if (closed || opening || current is not { Error: null, Session: { } session } run)
            {
                return Task.CompletedTask;
            }

            if (pendingSeek is { IsCompleted: false } seek)
            {
                return RefreshAfterPendingSeekAsync(run, revision, seek);
            }
            if (session.Snapshot.State != VideoPlaybackState.PAUSED)
            {
                return Task.CompletedTask;
            }
            return SeekAsync(session.Snapshot.Position);
        }
    }

    /// <summary>
    /// Immediately disable the processing of old files. Wait for the old resources to be recycled, then detect and open the new files.
    /// </summary>
    public async Task OpenAsync(string filePath, CancellationToken cancellationToken = default)
    {
        VideoDecodeMode mode;
        lock (gate)
        {
            mode = decodeMode;
        }

        await OpenCoreAsync(filePath, mode, null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<VideoPreviewRun> OpenCoreAsync(string filePath, VideoDecodeMode mode,
        MediaTime? initialPosition, CancellationToken cancellationToken, VideoPreviewOpenRequest? request = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.GetFullPath(filePath);
        long requestedEpoch;
        VideoPreviewRun? previous;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (request is not null)
            {
                ThrowIfObsoleteUnderLock(request.ExpectedEpoch);
            }
            CancelPlaybackRangeUnderLock();
            requestedEpoch = ++epoch;
            mediaRangeInstalled = false;
            if (request is not null)
            {
                request.AllocatedEpoch = requestedEpoch;
            }
            revision++;
            pendingSeek = null;
            requestedPath = path;
            opening = true;
            terminalSnapshot = null;
            previous = current;
            ClearPresentationMeasurementUnderLock(previous);
            BeginOperationUnderLock();
        }

        VideoPreviewRun? run = null;
        var acquired = false;
        try
        {
            _ = previous?.Stop();
            await operationGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            acquired = true;
            await RetireAsync(previous).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                ThrowIfObsoleteUnderLock(requestedEpoch);
                run = new(requestedEpoch, path);
                current = run;
            }

            using var registration = cancellationToken.UnsafeRegister(static value => { _ = ((VideoPreviewRun)value!).Stop(); }, run);
            await DispatchAsync(run, null, null, true, run.Token).ConfigureAwait(false);
            var media = await probe(path, run.Token).ConfigureAwait(false);
            run.Token.ThrowIfCancellationRequested();
            if (audioFactory is not null && media.AudioStreamIndex is { } audioIndex)
            {
                try
                {
                    var audio = await audioFactory(path, audioIndex, media.Start ?? MediaTime.Zero, run.Token).ConfigureAwait(false);
                    try
                    {
                        lock (gate)
                        {
                            audio.ConfigureCalibration(audioCalibration);
                            audio.SetGain(muted ? 0 : volume);
                        }

                        run.AttachAudio(audio);
                    }
                    catch
                    {
                        await audio.DisposeAsync().ConfigureAwait(false);
                        throw;
                    }
                }
                catch (Exception audioError) when (audioError is not OperationCanceledException)
                {
                    run.AudioError = audioError;
                }
            }

            Func<MediaTime?>? audioClock = media.AudioStreamIndex is not null && audioFactory is not null
                ? () => run.Audio?.Position : null;
            var session = media.VideoStreamIndex is { } videoIndex
                ? sessionFactory(path, videoIndex, audioClock, new() { Mode = mode })
                : CreateAudioOnlySession(media, audioClock);
            try
            {
                run.Attach(session);
            }
            catch
            {
                await session.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            lock (gate)
            {
                run.Media = media;
            }

            session.ConfigurePreparation(new());
            await session.OpenAsync(run.Token).ConfigureAwait(false);
            var decodedStart = session.Snapshot.DisplayTime;
            if (initialPosition is { } target)
            {
                await session.SeekAsync(target, run.Token).ConfigureAwait(false);
            }
            if (run.Audio is { } openedAudio)
            {
                await TryAudioAsync(run, openedAudio, () => openedAudio.SeekAsync(session.Snapshot.Position)).ConfigureAwait(false);
            }
            lock (gate)
            {
                ThrowIfObsoleteUnderLock(requestedEpoch);
                opening = false;
                run.Media = media with { Start = media.Start ?? decodedStart };
                // The lifetime of the preview callback is independent of the task that opens the media.
                using (ExecutionContext.SuppressFlow())
                {
                    run.Pump = Task.Run(() => PumpAsync(run, session), CancellationToken.None);
                }
            }

            await DispatchAsync(run, null, null, false, run.Token).ConfigureAwait(false);
            return run;
        }
        catch (Exception error)
        {
            if (run is not null)
            {
                bool report;
                lock (gate)
                {
                    report = IsCurrentUnderLock(run) && !run.Token.IsCancellationRequested && error is not OperationCanceledException;
                    if (report)
                    {
                        run.Error = error;
                    }

                    if (IsCurrentUnderLock(run))
                    {
                        opening = false;
                    }
                }

                try
                {
                    if (report)
                    {
                        await DispatchAsync(run, null, null, true, run.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
                {
                }
                finally
                {
                    await RetireAsync(run).ConfigureAwait(false);
                }
            }

            lock (gate)
            {
                ThrowIfObsoleteUnderLock(requestedEpoch);
            }

            throw;
        }
        finally
        {
            if (acquired)
            {
                operationGate.Release();
            }
            lock (gate)
            {
                if (epoch == requestedEpoch)
                {
                    opening = false;
                }

                CompleteOperationUnderLock();
            }
        }
    }

    /// <summary>
    /// Rebuild the decoding session at the current media position. After confirming that the first frame after the conversion has been delivered, resume playback. If the attempt fails, return to the original mode and playback state.
    /// When the media has not been opened yet, only the mode used for the next opening will be updated.
    /// </summary>
    public async Task SwitchDecodeModeAsync(VideoDecodeMode mode, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        cancellationToken.ThrowIfCancellationRequested();
        VideoPreviewSnapshot previous;
        VideoDecodeMode previousMode;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (switchingDecodeMode)
            {
                throw new InvalidOperationException("The video decoding mode is being switched.");
            }
            if (mode == decodeMode)
            {
                return;
            }
            if (opening)
            {
                throw new InvalidOperationException("Please wait for the video to load completely before switching the decoding mode.");
            }

            previousMode = decodeMode;
            previous = GetSnapshotUnderLock();
            if (previous.FilePath is null)
            {
                decodeMode = mode;
                return;
            }

            switchingDecodeMode = true;
            BeginOperationUnderLock();
        }

        var request = new VideoPreviewOpenRequest(previous.Epoch);
        try
        {
            var run = await OpenCoreAsync(previous.FilePath, mode, previous.Position, cancellationToken, request).ConfigureAwait(false);
            await WaitForFirstPresentationAsync(run, cancellationToken).ConfigureAwait(false);
            if (previous.State == VideoPlaybackState.PLAYING)
            {
                await ResumeRunAsync(run).ConfigureAwait(false);
            }

            lock (gate)
            {
                ThrowIfObsoleteUnderLock(run.Epoch);
                decodeMode = mode;
            }
        }
        catch (Exception switchError)
        {
            bool restore;
            lock (gate)
            {
                restore = !closed && request.AllocatedEpoch is { } attemptedEpoch && epoch == attemptedEpoch;
            }
            if (restore)
            {
                var restoration = new VideoPreviewOpenRequest(request.AllocatedEpoch!.Value);
                try
                {
                    var restored = await OpenCoreAsync(previous.FilePath, previousMode, previous.Position,
                        CancellationToken.None, restoration).ConfigureAwait(false);
                    await WaitForFirstPresentationAsync(restored, CancellationToken.None).ConfigureAwait(false);
                    if (previous.State == VideoPlaybackState.PLAYING)
                    {
                        await ResumeRunAsync(restored).ConfigureAwait(false);
                    }
                }
                catch (Exception) when (IsOpenRequestObsolete(restoration))
                {
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException("Failed to switch the video decoding mode. An error occurred when trying to restore the original preview settings.", switchError, restoreError);
                }
            }

            throw;
        }
        finally
        {
            lock (gate)
            {
                switchingDecodeMode = false;
                CompleteOperationUnderLock();
            }
        }
    }

    private bool IsOpenRequestObsolete(VideoPreviewOpenRequest request)
    {
        lock (gate)
        {
            return closed || epoch != (request.AllocatedEpoch ?? request.ExpectedEpoch);
        }
    }

    private static Task<bool> WaitForFirstPresentationAsync(VideoPreviewRun run, CancellationToken cancellationToken)
    {
        if (run.Session?.Snapshot.DisplayTime is null)
        {
            throw new InvalidDataException("The video does not have a first frame that can be converted.");
        }

        return run.FirstPresentation.Task.WaitAsync(cancellationToken);
    }

    private Task ResumeRunAsync(VideoPreviewRun run)
    {
        lock (gate)
        {
            ThrowIfObsoleteUnderLock(run.Epoch);
            return PlayAsync();
        }
    }

    /// <summary>
    /// Cancel the currently open media resources and free up storage space. The controller remains available for reopening media sources in the future.
    /// </summary>
    public async Task CloseMediaAsync()
    {
        VideoPreviewRun? previous;
        long requestedEpoch;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            CancelPlaybackRangeUnderLock();
            requestedEpoch = ++epoch;
            mediaRangeInstalled = false;
            revision++;
            pendingSeek = null;
            opening = false;
            requestedPath = null;
            terminalSnapshot = null;
            previous = current;
            current = null;
            ClearPresentationMeasurementUnderLock(previous);
            BeginOperationUnderLock();
        }

        try
        {
            _ = previous?.Stop();
            await operationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await RetireAsync(previous).ConfigureAwait(false);
            }
            finally
            {
                operationGate.Release();
            }

            await dispatchGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await dispatch(() =>
                {
                    VideoPreviewSnapshot snapshot;
                    lock (gate)
                    {
                        if (closed || epoch != requestedEpoch || current is not null)
                        {
                            return;
                        }
                        snapshot = GetSnapshotUnderLock();
                    }
                    present(new(snapshot, null, true));
                }, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                dispatchGate.Release();
            }
        }
        finally
        {
            lock (gate)
            {
                CompleteOperationUnderLock();
            }
        }
    }

    /// <summary>
    /// The video playback will start at normal speed. When available audio tracks are present, the video will be synchronized with the audio device using the clock mechanism.
    /// </summary>
    public Task PlayAsync()
    {
        lock (gate)
        {
            CancelPlaybackRangeUnderLock();
        }
        return ExecuteAsync(async (run, session, operationRevision) =>
        {
            await ClearMediaRangeAsync(run, session, operationRevision).ConfigureAwait(false);
            await SubmitAudioCommandAsync(run, operationRevision, audio => audio.PlayAsync()).ConfigureAwait(false);

            Task playback;
            lock (gate)
            {
                ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                run.SeekPreviewState = null;
                if (run.PauseGeneration is not null)
                {
                    run.PauseGeneration = null;
                    ClearPreparedFramesUnderLock(run, preservePauseHandoff: run.PauseHandoff?.IsHolding == true);
                }
                playback = session.PlayAsync();
            }

            await playback.ConfigureAwait(false);
        }, false);
    }

    /// <summary>
    /// This will immediately invalidate the previous conversion results and reset the system to the paused frame.
    /// </summary>
    public Task PauseAsync()
    {
        return ExecuteAsync(async (run, session, operationRevision) =>
        {
            Task pause;
            lock (gate)
            {
                ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                pause = Task.WhenAll(SubmitAudioCommandAsync(run, operationRevision, audio => audio.PauseAsync()), session.PauseAsync());
                run.PauseGeneration = session.Snapshot.Generation;
            }
            await pause.ConfigureAwait(false);
        }, invalidate: true, pausing: true);
    }

    /// <summary>
    /// The previous conversion results are immediately invalidated. The positioning is carried out based on the original media time. After completion, the process remains paused.
    /// Requests for the same target during transit share a single location; the completed requests still re-render the project style.
    /// </summary>
    public Task SeekAsync(MediaTime target)
    {
        return SeekCoreAsync(target, false);
    }

    /// <summary>Set the preview volume to a range of 0 to 1.</summary>
    public void SetVolume(float value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1);
        if (!float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        lock (gate)
        {
            volume = value;
            current?.Audio?.SetGain(muted ? 0 : volume);
        }
    }

    /// <summary>Switch to mute mode, retain the user's volume settings, and continue playing the audio clock.</summary>
    public void SetMuted(bool value)
    {
        lock (gate)
        {
            muted = value;
            current?.Audio?.SetGain(muted ? 0 : volume);
        }
    }

    /// <summary>
    /// Terminate the process of opening, converting, and playing media. After recycling is completed, clear the UI. Continuously call this function until the process is terminated.
    /// </summary>
    public Task CloseAsync()
    {
        lock (gate)
        {
            if (closeTask is not null)
            {
                return closeTask;
            }
            CancelPlaybackRangeUnderLock();
            closed = true;
            mediaRangeInstalled = false;
            opening = false;
            epoch++;
            revision++;
            pendingSeek = null;
            var run = current;
            ClearPresentationMeasurementUnderLock(run);
            _ = run?.Stop();
            closeTask = CloseCoreAsync(run);
            return closeTask;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            operationGate.Dispose();
            dispatchGate.Dispose();
        }
    }

    private async Task ExecuteAsync(Func<VideoPreviewRun, VideoPlaybackSession, long, Task> command, bool invalidate,
        bool pausing = false)
    {
        VideoPreviewRun run;
        Task result;
        long operationRevision;
        long presentationRevision;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            run = current ?? throw new InvalidOperationException("The video has not been opened yet.");
            if (opening || run.Error is not null || run.Session is not { } session || run.Token.IsCancellationRequested)
            {
                throw new InvalidOperationException("The video is not ready yet.");
            }

            if (pausing)
            {
                if (session.Snapshot.State == VideoPlaybackState.PLAYING)
                {
                    run.PauseHandoff?.Begin();
                }
                CancelPlaybackRangeUnderLock();
            }
            if (invalidate)
            {
                revision++;
                run.ConversionCancellation?.Cancel();
                ClearPresentationMeasurementUnderLock(run, pausing);
            }

            presentationRevision = revision;
            operationRevision = ++commandSequence;
            PulsePresentationUnderLock(run);
            result = command(run, session, operationRevision);
            BeginOperationUnderLock();
            PulseResumeUnderLock(run);
        }

        try
        {
            await result.ConfigureAwait(false);
            await DispatchAsync(run, null, null, false, run.Token, presentationRevision).ConfigureAwait(false);
        }
        catch (Exception) when (pausing)
        {
            lock (gate)
            {
                if (operationRevision == commandSequence && presentationRevision == revision)
                {
                    run.EndPauseHandoff();
                }
            }
            throw;
        }
        finally
        {
            lock (gate)
            {
                PulseResumeUnderLock(run);
                CompleteOperationUnderLock();
            }
        }
    }

    private async Task PumpAsync(VideoPreviewRun run, VideoPlaybackSession session)
    {
        try
        {
            await using var conversionWorker = new SynchronousMediaWorker("AegiNext preview conversion");
            var converter = await conversionWorker.ExecuteAsync(converterFactory, run.Token).ConfigureAwait(false);
            try
            {
                lock (gate)
                {
                    run.CachedConverter = converter as ICachedVideoPreviewConverter;
                    run.ConversionWorker = conversionWorker;
                }
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
                var preparation = Task.Run(() => CancelCompanionOnExitAsync(
                    () => PrepareFramesAsync(run, session, converter, conversionWorker, cancellation.Token), cancellation), CancellationToken.None);
                var presentation = Task.Run(() => CancelCompanionOnExitAsync(
                    () => PresentPreparedFramesAsync(run, session, cancellation.Token), cancellation), CancellationToken.None);
                await Task.WhenAll(preparation, presentation).ConfigureAwait(false);
            }
            finally
            {
                Task cachedPreview;
                lock (gate)
                {
                    run.CachedConverter = null;
                    run.ConversionWorker = null;
                    cachedPreview = run.CachedPreviewOperation;
                }
                try
                {
                    await cachedPreview.ConfigureAwait(false);
                }
                finally
                {
                    await conversionWorker.ExecuteAsync(converter.Dispose).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            lock (gate)
            {
                if (!IsCurrentUnderLock(run))
                {
                    return;
                }

                run.Error = error;
                run.EndPauseHandoff();
                run.FirstPresentation.TrySetException(error);
                PulsePresentationUnderLock(run);
            }

            try
            {
                await DispatchAsync(run, null, null, false, run.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
            {
            }
            finally
            {
                await session.CloseAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            lock (gate)
            {
                ClearPreparedFramesUnderLock(run);
            }
        }
    }

    private async Task<VideoPreviewDispatchStatus> DispatchAsync(VideoPreviewRun run,
        VideoPreviewDelivery? identity,
        SdrVideoFrame? frame, bool clear, CancellationToken cancellationToken, long? commandRevision = null,
        PreparedVideoPreviewDelivery? preparedDelivery = null)
    {
        lock (gate)
        {
            if (!IsCurrentUnderLock(run) || commandRevision is { } beforeQueue && beforeQueue != revision)
            {
                return VideoPreviewDispatchStatus.DISCARDED;
            }
        }

        var dispatchStarted = identity?.Session.TimeProvider.GetTimestamp();
        var dispatchWasQueued = false;
        await dispatchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (gate)
            {
                if (preparedDelivery is not null)
                {
                    SelectPreparedFrameUnderLock(run, preparedDelivery, preparedDelivery.Prepared.Identity.Session.Snapshot.Position);
                    identity = preparedDelivery.Prepared.Identity;
                    frame = preparedDelivery.Prepared.Frame;
                }
                if (!CanDispatchUnderLock(run, identity) || commandRevision is { } beforeDispatch && beforeDispatch != revision)
                {
                    if (identity is { } expired && IsDeliveryIdentityCurrentUnderLock(run, expired))
                    {
                        run.Diagnostics.ExpiredBeforeDispatch++;
                        run.Diagnostics.Record(new("expired-before-dispatch", expired.Time, expired.NextTime, expired.Session.Snapshot.Position, MediaTime.Zero));
                    }
                    return VideoPreviewDispatchStatus.DISCARDED;
                }
                if (preparedDelivery is not null && identity is { } queuedDelivery)
                {
                    run.ActivePreparedDispatch = queuedDelivery;
                    run.ActivePreparedDispatchStarted = queuedDelivery.Session.TimeProvider.GetTimestamp();
                    RefreshPreparationLeadUnderLock(run, queuedDelivery.Session);
                }
            }

            var result = VideoPreviewDispatchStatus.DISCARDED;
            dispatchWasQueued = true;
            var dispatched = dispatch(() =>
            {
                VideoPreviewSnapshot snapshot;
                PlaybackPauseHandoff? handoff = null;
                lock (gate)
                {
                    snapshot = GetSnapshotUnderLock();
                    if (preparedDelivery is not null)
                    {
                        SelectPreparedFrameUnderLock(run, preparedDelivery, snapshot.Position);
                        identity = preparedDelivery.Prepared.Identity;
                        frame = preparedDelivery.Prepared.Frame;
                    }
                    if (!CanDispatchUnderLock(run, identity) || commandRevision is { } beforePresent && beforePresent != revision)
                    {
                        if (identity is { } expired && IsDeliveryIdentityCurrentUnderLock(run, expired))
                        {
                            run.Diagnostics.ExpiredInCallback++;
                            run.Diagnostics.Record(new("expired-in-callback", expired.Time, expired.NextTime, expired.Session.Snapshot.Position, MediaTime.Zero));
                        }
                        return;
                    }

                    if (identity is { } earlyDelivery && earlyDelivery.Time > snapshot.Position)
                    {
                        run.Diagnostics.Early++;
                        run.Diagnostics.Record(new("early", earlyDelivery.Time, earlyDelivery.NextTime, snapshot.Position, MediaTime.Zero));
                        result = VideoPreviewDispatchStatus.EARLY;
                        return;
                    }
                    if (identity is { NextTime: { } end } && snapshot.Position >= end)
                    {
                        return;
                    }
                    if (identity is { } delivery && frame is not null)
                    {
                        if (snapshot.State == VideoPlaybackState.PLAYING)
                        {
                            if (run.PauseHandoff is null or { IsHolding: true })
                            {
                                run.PauseHandoff = new(run.PauseHandoff);
                            }
                            handoff = run.PauseHandoff;
                        }
                        snapshot = snapshot with
                        {
                            PresentedFrameTime = delivery.Time,
                            PresentedFrameEnd = delivery.NextTime,
                            PresentedAtPosition = snapshot.Position,
                            PresentedGeneration = delivery.Generation
                        };
                    }
                }

                present(new(snapshot, frame, clear)
                {
                    PauseHandoff = handoff,
                    PlaybackPresentationLifetime = snapshot.State == VideoPlaybackState.PLAYING && frame is not null && identity is { } accepted
                        ? accepted.PreparationToken : default
                });
                result = VideoPreviewDispatchStatus.PRESENTED;
                lock (gate)
                {
                    if (identity is { } completed && frame is not null && IsDeliveryIdentityCurrentUnderLock(run, completed))
                    {
                        run.Diagnostics.Presented++;
                        run.Diagnostics.Record(new("presented", completed.Time, completed.NextTime, snapshot.Position, MediaTime.Zero));
                        run.PresentedFrameTime = snapshot.PresentedFrameTime;
                        run.PresentedFrameEnd = snapshot.PresentedFrameEnd;
                        run.PresentedAtPosition = snapshot.PresentedAtPosition;
                        run.PresentedGeneration = snapshot.PresentedGeneration;
                        run.PresentedRevision = completed.Revision;
                        run.FirstPresentation.TrySetResult(true);
                        PulsePresentationUnderLock(run);
                    }
                    else if (clear && IsCurrentUnderLock(run))
                    {
                        ClearPresentationMeasurementUnderLock(run);
                    }
                }
            }, cancellationToken);
            preparedDelivery?.Prepared.Submitted.TrySetResult();
            await dispatched.ConfigureAwait(false);
            return result;
        }
        finally
        {
            if (dispatchWasQueued && identity is { } measured && dispatchStarted is { } started)
            {
                var elapsed = MediaTime.FromTimeSpan(measured.Session.TimeProvider.GetElapsedTime(started));
                lock (gate)
                {
                    if (preparedDelivery is not null)
                    {
                        run.ActivePreparedDispatch = null;
                    }
                    if (IsCurrentUnderLock(run))
                    {
                        run.Diagnostics.LastDispatchCost = elapsed;
                        ObservePreparationCostUnderLock(run, measured.Session, elapsed, true);
                    }
                }
            }
            dispatchGate.Release();
        }
    }

    private bool CanDispatchUnderLock(VideoPreviewRun run, VideoPreviewDelivery? identity)
    {
        if (!IsCurrentUnderLock(run) || identity is { } value && !IsPresentationCurrentUnderLock(run, value))
        {
            return false;
        }
        if (identity is not { } delivery)
        {
            return true;
        }
        var playback = delivery.Session.Snapshot;
        return delivery.NextTime is not { } next || playback.Position < next;
    }

    private async Task TryAudioAsync(VideoPreviewRun run, AudioPlaybackSession audio, Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            lock (gate)
            {
                if (IsCurrentUnderLock(run) && ReferenceEquals(run.Audio, audio))
                {
                    run.AudioError = exception;
                }
            }
        }
    }

    private bool IsPresentationCurrentUnderLock(VideoPreviewRun run, VideoPreviewDelivery delivery)
    {
        var playback = delivery.Session.Snapshot;
        return IsDeliveryIdentityCurrentUnderLock(run, delivery) &&
            (run.PresentedGeneration != delivery.Generation || run.PresentedFrameTime is not { } previous || delivery.Time >= previous) &&
            (playback.State != VideoPlaybackState.ENDED || playback.DisplayTime == delivery.Time);
    }

    private bool IsDeliveryIdentityCurrentUnderLock(VideoPreviewRun run, VideoPreviewDelivery delivery)
    {
        return IsCurrentUnderLock(run) && run.Error is null && !delivery.PreparationToken.IsCancellationRequested &&
            ReferenceEquals(run.Session, delivery.Session) && delivery.Session.Snapshot.Generation == delivery.Generation && revision == delivery.Revision;
    }

    private static void ClearPresentationMeasurementUnderLock(VideoPreviewRun? run, bool pausing = false)
    {
        if (run is null)
        {
            return;
        }

        ClearPreparedFramesUnderLock(run, pausing);
        run.PresentedFrameTime = null;
        run.PresentedFrameEnd = null;
        run.PresentedAtPosition = null;
        run.PresentedGeneration = null;
        run.PresentedRevision = null;
        PulsePresentationUnderLock(run);
    }

    private bool IsCurrentUnderLock(VideoPreviewRun run)
    {
        return !closed && ReferenceEquals(current, run) && epoch == run.Epoch;
    }

    private void ThrowIfCommandObsoleteUnderLock(VideoPreviewRun run, long operationRevision)
    {
        if (!IsCurrentUnderLock(run) || commandSequence != operationRevision)
        {
            throw new OperationCanceledException("The audio/video control request was superseded or closed.");
        }
    }

    private void ThrowIfObsoleteUnderLock(long requestedEpoch)
    {
        if (closed || epoch != requestedEpoch)
        {
            throw new OperationCanceledException("The preview request has been replaced or closed.");
        }
    }

    private VideoPreviewSnapshot GetSnapshotUnderLock()
    {
        if (!opening && current is null && terminalSnapshot is { } terminal && terminal.Epoch == epoch)
        {
            return terminal with { State = closed ? VideoPlaybackState.CLOSED : terminal.State, Volume = volume, IsMuted = muted };
        }

        var playback = current?.Session?.Snapshot;
        var state = closed ? VideoPlaybackState.CLOSED : opening ? VideoPlaybackState.OPENING :
            current?.Error is not null ? VideoPlaybackState.FAULTED : playback?.State ?? VideoPlaybackState.CREATED;
        var audioAuditionActive = !closed && !opening && current is { Error: null, AudioError: null, Audio: { Error: null } } &&
            playback is { Error: null } && rangeCancellation is { IsCancellationRequested: false } && audioOnlyRangeInstalled;
        var playbackRangeInstalled = !closed && !opening && playback is not null && mediaRangeInstalled;
        return new(requestedPath, state, opening, playback?.Position ?? MediaTime.Zero,
            opening ? null : current?.Media?.Start, opening ? null : current?.Media?.Duration,
            opening ? null : current?.Error ?? playback?.Error, epoch,
            current?.PresentedFrameTime, current?.PresentedAtPosition, current?.PresentedGeneration,
            current?.Audio is not null, current?.AudioError ?? current?.Audio?.Error, volume, muted,
            current?.Session?.DecodeSessionInfo, audioAuditionActive, playbackRangeInstalled,
            current?.PresentedFrameEnd, current?.PreparedFrameCount ?? 0, current?.PreparedBytes ?? 0,
            playback?.PreparationPendingCount ?? 0, playback?.PreparationPendingBytes ?? 0)
        {
            MediaInfo = opening || closed ? null : current?.Media
        };
    }

    private void BeginOperationUnderLock()
    {
        if (activeOperations++ == 0)
        {
            operationsDrained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void CompleteOperationUnderLock()
    {
        if (--activeOperations == 0)
        {
            operationsDrained!.TrySetResult(true);
        }
    }

    private static void PulseResumeUnderLock(VideoPreviewRun run)
    {
        var previous = run.Resume;
        run.Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult(true);
    }

    private async Task RetireAsync(VideoPreviewRun? run)
    {
        if (run is null)
        {
            return;
        }

        lock (gate)
        {
            if (ReferenceEquals(current, run))
            {
                if (!closed && !opening && run.Error is not null && epoch == run.Epoch)
                {
                    terminalSnapshot = GetSnapshotUnderLock() with
                    {
                        AudioAvailable = false,
                        AudioAuditionActive = false,
                        PlaybackRangeInstalled = false,
                        PresentedFrameTime = null,
                        PresentedFrameEnd = null,
                        PresentedAtPosition = null,
                        PresentedGeneration = null,
                        PreparedFrameCount = 0,
                        PreparedBytes = 0,
                        PreparationPendingCount = 0,
                        PreparationPendingBytes = 0
                    };
                }
                current = null;
            }
        }

        try
        {
            await run.Stop().ConfigureAwait(false);
            await run.Pump.ConfigureAwait(false);
        }
        finally
        {
            try
            {
                await Task.WhenAll(run.Session?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                    run.Audio?.DisposeAsync().AsTask() ?? Task.CompletedTask).ConfigureAwait(false);
            }
            finally
            {
                run.Dispose();
            }
        }
    }

    private async Task CloseCoreAsync(VideoPreviewRun? run)
    {
        Task pending;
        Task playbackRange;
        Task playbackStop;
        lock (gate)
        {
            pending = operationsDrained?.Task ?? Task.CompletedTask;
            playbackRange = rangeWorker;
            playbackStop = rangeStop;
        }

        await pending.ConfigureAwait(false);
        await Task.WhenAll(playbackRange, playbackStop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await RetireAsync(run).ConfigureAwait(false);
        }
        finally
        {
            operationGate.Release();
        }

        await dispatchGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await dispatch(() => present(new(Snapshot, null, true)), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            dispatchGate.Release();
        }
    }
}

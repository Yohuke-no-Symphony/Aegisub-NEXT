using AegiNext.Core.Timing;
using AegiNext.Media.Decoding;

namespace AegiNext.Media.Playback;

/// <summary>
/// Serially manage video sources, play the playback clock monotonously, and manage bounded display queues. After positioning is completed, pause the process, and terminate and recycle the source responsible for this process.
/// </summary>
public sealed partial class VideoPlaybackSession : IAsyncDisposable
{
    private readonly Func<CancellationToken, IVideoFrameSource> sourceFactory;
    private readonly TimeProvider timeProvider;
    private readonly long timestampFrequency;
    private readonly int presentationCapacity;
    private readonly Func<MediaTime?>? externalPosition;
    private readonly Lock gate = new();
    private readonly Lock cancellationGate = new();
    private readonly Queue<PlaybackRequest> requests = new();
    private readonly Queue<VideoPresentation> presentations = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task worker;
    private readonly SynchronousMediaWorker decodeWorker;
    private TaskCompletionSource<bool> commandChanged = CreateSignal();
    private TaskCompletionSource<bool> presentationChanged = CreateSignal();
    private VideoPlaybackSnapshot snapshot = new(VideoPlaybackState.CREATED, 0, MediaTime.Zero, null, null);
    private IVideoFrameSource? source;
    private MediaTime clockOriginPosition;
    private long clockOriginTimestamp;
    private MediaTime? nextFrameTime;
    private bool reachedEnd;
    private bool needsResynchronization;
    private bool closeRequested;
    private Task? closeTask;
    private int disposed;
    private MediaTimeRange? playbackRange;

    /// <summary>
    /// Creating a session that is not yet open; all frame reading operations are performed by a single background thread.
    /// </summary>
    public VideoPlaybackSession(
        Func<CancellationToken, IVideoFrameSource> sourceFactory,
        TimeProvider? timeProvider = null,
        int presentationCapacity = 2,
        Func<MediaTime?>? externalPosition = null)
    {
        ArgumentNullException.ThrowIfNull(sourceFactory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(presentationCapacity);
        this.sourceFactory = sourceFactory;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        timestampFrequency = this.timeProvider.TimestampFrequency;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timestampFrequency);
        this.presentationCapacity = presentationCapacity;
        this.externalPosition = externalPosition;
        decodeWorker = new("AegiNext video decode");
        worker = Task.Run(RunWorkerAsync);
    }

    public VideoPlaybackSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                UpdatePreparedTimingUnderLock();
                return snapshot with
                {
                    Position = GetPositionUnderLock(),
                    PreparationPendingCount = preparationPendingCount,
                    PreparationPendingBytes = preparationPendingBytes
                };
            }
        }
    }

    /// <summary>Obtained the actual decoding backend used by the current frame source; the non-native frame sources injected do not have backend information.</summary>
    public VideoDecodeSessionInfo? DecodeSessionInfo
    {
        get
        {
            lock (gate)
            {
                return source is VideoFrameNavigator navigator ? navigator.SessionInfo : null;
            }
        }
    }

    /// <summary>Limit the delivery of subsequent frames to the playback clock; it is allowed to overwrite the previous frame at the starting point, but no frames after the end point should be delivered.</summary>
    public void SetPlaybackRange(MediaTimeRange? range)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closeRequested, this);
            playbackRange = range;
            ClearPresentationsUnderLock();
            needsResynchronization |= preparationOptions is not null;
            PulseCommandUnderLock();
        }
    }

    /// <summary>
    /// Open the source and deliver the first frame, then pause. Canceling the token only rolls back the commands that have not been executed. Once execution begins, it will be terminated by closing the operation.
    /// </summary>
    public Task OpenAsync(CancellationToken cancellationToken = default)
    {
        return Submit(PlaybackOperation.OPEN, MediaTime.Zero, cancellationToken);
    }

    /// <summary>
    /// Open the local video file and resume the session where the first frame was delivered. If there is a failure, wait for all session resources to be reclaimed.
    /// </summary>
    public static async Task<VideoPlaybackSession> OpenAsync(
        string filePath,
        int videoStreamIndex,
        TimeProvider? timeProvider = null,
        int presentationCapacity = 2,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegative(videoStreamIndex);
        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.GetFullPath(filePath);
        var session = new VideoPlaybackSession(token => VideoFrameNavigator.Open(path, videoStreamIndex, token), timeProvider, presentationCapacity);
        try
        {
            await session.OpenAsync(cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Play at the original speed from the current media position; for sources that have already ended, replay requires positioning first.
    /// </summary>
    public Task PlayAsync(CancellationToken cancellationToken = default)
    {
        return Submit(PlaybackOperation.PLAY, MediaTime.Zero, cancellationToken);
    }

    /// <summary>
    /// Freeze the media position when committing, and locate the paused frame; the started source operations will not be interrupted by the commit token.
    /// </summary>
    public Task PauseAsync(CancellationToken cancellationToken = default)
    {
        return Submit(PlaybackOperation.PAUSE, MediaTime.Zero, cancellationToken);
    }

    /// <summary>
    /// Locate the frame within the semi-open interval and pause it. Pauses or locations made at a later time may render the old results ineffective.
    /// </summary>
    public async Task<VideoSeekResult> SeekAsync(MediaTime target, CancellationToken cancellationToken = default)
    {
        return (await Submit(PlaybackOperation.SEEK, target, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Step one frame from the display frame where the original media is located, and pause at the starting point of the target frame. Stop at the corresponding boundary frames when reaching the beginning and end of the sequence.</summary>
    public Task StepFrameAsync(MediaTime position, bool forward, CancellationToken cancellationToken = default)
    {
        return Submit(forward ? PlaybackOperation.NEXT_FRAME : PlaybackOperation.PREVIOUS_FRAME, position, cancellationToken);
    }

    /// <summary>
    /// Wait and take over the display frame. If the process ends normally or is terminated, return null. If there is a source failure, an exception will be thrown. Canceling the read operation does not affect the session.
    /// </summary>
    public ValueTask<VideoPresentation?> ReadPresentationAsync(CancellationToken cancellationToken = default)
    {
        return ReadPresentationCoreAsync(false, cancellationToken);
    }

    private async ValueTask<VideoPresentation?> ReadPresentationCoreAsync(bool preparation, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (preparation != (preparationOptions is not null))
            {
                throw new InvalidOperationException("In the preparation mode, read operations must be performed using the preparation method. In the normal mode, display-based read operations are required.");
            }
        }
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task changed;
            lock (gate)
            {
                if (snapshot.Error is { } error)
                {
                    throw new InvalidOperationException("The video playback session failed.", error);
                }

                while (presentations.TryDequeue(out var presentation))
                {
                    var expiredWhilePlaying = snapshot.State == VideoPlaybackState.PLAYING &&
                        presentation.PositionedFrame.NextFrameTime is { } next && next <= GetPositionUnderLock();
                    var obsoleteAtEnd = snapshot.State == VideoPlaybackState.ENDED &&
                        presentation.PositionedFrame.Time != snapshot.DisplayTime;
                    if (!expiredWhilePlaying && !obsoleteAtEnd)
                    {
                        PulseCommandUnderLock();
                        return presentation;
                    }

                    presentation.Dispose();
                }

                if (closeRequested || snapshot.State is VideoPlaybackState.CLOSED or VideoPlaybackState.ENDED)
                {
                    return null;
                }

                changed = presentationChanged.Task;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Terminate the source operation. Wait for the workflow to complete, and release any frames that have not been delivered yet. This function can be called concurrently or repeatedly.
    /// </summary>
    public Task CloseAsync()
    {
        lock (cancellationGate)
        {
            IVideoFrameSource? activeSource;
            lock (gate)
            {
                if (closeRequested)
                {
                    return closeTask ?? worker;
                }

                closeRequested = true;
                activeSource = source;
                ClearPresentationsUnderLock();
                PulseCommandUnderLock();
                PulsePresentationUnderLock();
            }

            Exception? failure = null;
            try
            {
                lifetime.Cancel();
            }
            catch (Exception error)
            {
                failure = error;
            }

            try
            {
                activeSource?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception error)
            {
                failure = failure is null ? error : new AggregateException(failure, error);
            }

            closeTask = CompleteCloseAsync(failure);
            return closeTask;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (cancellationGate)
            {
                if (Interlocked.Exchange(ref disposed, 1) == 0)
                {
                    lifetime.Dispose();
                }
            }
        }
    }

    private Task<VideoSeekResult?> Submit(PlaybackOperation operation, MediaTime target, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<VideoSeekResult?>(cancellationToken);
        }

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closeRequested, this);
            if (snapshot.Error is { } error)
            {
                return Task.FromException<VideoSeekResult?>(new InvalidOperationException("The video playback session failed.", error));
            }

            if (operation == PlaybackOperation.OPEN)
            {
                if (snapshot.State != VideoPlaybackState.CREATED)
                {
                    throw new InvalidOperationException("The video playback session has begun.");
                }

                snapshot = snapshot with { State = VideoPlaybackState.OPENING };
            }
            else if (snapshot.State is VideoPlaybackState.CREATED or VideoPlaybackState.OPENING)
            {
                throw new InvalidOperationException("The video playback session has not been opened yet.");
            }

            if (operation is not (PlaybackOperation.OPEN or PlaybackOperation.PLAY))
            {
                if (operation == PlaybackOperation.PAUSE)
                {
                    target = GetPositionUnderLock();
                }

                snapshot = snapshot with { Generation = checked(snapshot.Generation + 1) };
                source?.SupersedeSeek();
                ClearPresentationsUnderLock();
            }

            var request = new PlaybackRequest(operation, snapshot.Generation, target, cancellationToken);
            requests.Enqueue(request);
            PulseCommandUnderLock();
            return request.Completion;
        }
    }

    private async Task RunWorkerAsync()
    {
        PlaybackRequest? activeRequest = null;
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                Task changed;
                MediaTime? due;
                long generation;
                var prepareAdvance = false;
                lock (gate)
                {
                    requests.TryDequeue(out activeRequest);
                    changed = commandChanged.Task;
                    generation = snapshot.Generation;
                    due = preparationOptions is not null
                        ? GetPreparationDueUnderLock(out prepareAdvance)
                        : snapshot.State == VideoPlaybackState.PLAYING ? nextFrameTime - GetPositionUnderLock() : null;
                    if (preparationOptions is null && snapshot.State == VideoPlaybackState.PLAYING && playbackRange is { } range)
                    {
                        var boundary = range.End - GetPositionUnderLock();
                        due = due is { } frameDue && frameDue < boundary ? frameDue : boundary;
                    }
                }

                if (activeRequest is not null)
                {
                    using (activeRequest)
                    {
                        if (activeRequest.TryStart())
                        {
                            var request = activeRequest;
                            await decodeWorker.ExecuteAsync(() => ExecuteRequest(request), lifetime.Token).ConfigureAwait(false);
                        }
                        else if (activeRequest.Operation == PlaybackOperation.OPEN)
                        {
                            lock (gate)
                            {
                                snapshot = snapshot with { State = VideoPlaybackState.CREATED };
                            }
                        }
                        else if (activeRequest.Operation != PlaybackOperation.PLAY)
                        {
                            bool restore;
                            lock (gate)
                            {
                                restore = !closeRequested && activeRequest.Generation == snapshot.Generation;
                                needsResynchronization |= restore;
                            }

                            if (restore)
                            {
                                if (preparationOptions is null)
                                {
                                    var restoreGeneration = activeRequest.Generation;
                                    await decodeWorker.ExecuteAsync(() => AdvancePlayback(restoreGeneration), lifetime.Token).ConfigureAwait(false);
                                }
                                else
                                {
                                    var restoreGeneration = activeRequest.Generation;
                                    await decodeWorker.ExecuteAsync(() => AdvancePreparation(restoreGeneration), lifetime.Token).ConfigureAwait(false);
                                }
                            }
                        }
                    }

                    activeRequest = null;
                    continue;
                }

                if (due is { } remaining)
                {
                    if (preparationOptions is not null && prepareAdvance)
                    {
                        await decodeWorker.ExecuteAsync(() => AdvancePreparation(generation), lifetime.Token).ConfigureAwait(false);
                        continue;
                    }
                    if (preparationOptions is null && (needsResynchronization || remaining <= MediaTime.Zero))
                    {
                        await decodeWorker.ExecuteAsync(() => AdvancePlayback(generation), lifetime.Token).ConfigureAwait(false);
                        continue;
                    }
                    if (remaining <= MediaTime.Zero)
                    {
                        continue;
                    }

                    await WaitForCommandOrTimeAsync(changed, remaining).ConfigureAwait(false);
                }
                else
                {
                    await changed.WaitAsync(lifetime.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            activeRequest?.Supersede();
        }
        catch (Exception error)
        {
            SetFault(error);
            activeRequest?.Fail(error);
        }
        finally
        {
            activeRequest?.Dispose();
            IVideoFrameSource? ownedSource;
            lock (gate)
            {
                ownedSource = source;
                source = null;
            }

            try
            {
                if (ownedSource is not null)
                {
                    await decodeWorker.ExecuteAsync(ownedSource.Dispose).ConfigureAwait(false);
                }
            }
            catch (Exception error)
            {
                SetFault(error);
            }
            finally
            {
                await decodeWorker.DisposeAsync().ConfigureAwait(false);
            }

            lock (gate)
            {
                while (requests.TryDequeue(out var request))
                {
                    if (snapshot.Error is { } error)
                    {
                        request.Fail(error);
                    }
                    else
                    {
                        request.Supersede();
                    }

                    request.Dispose();
                }

                ClearPresentationsUnderLock();
                if (closeRequested)
                {
                    snapshot = snapshot with { State = VideoPlaybackState.CLOSED, Position = GetPositionUnderLock() };
                }

                PulsePresentationUnderLock();
            }
        }
    }

    private void ExecuteRequest(PlaybackRequest request)
    {
        lock (gate)
        {
            if (closeRequested || request.Generation != snapshot.Generation)
            {
                request.Supersede();
                return;
            }
        }

        if (request.Operation == PlaybackOperation.OPEN)
        {
            var openedSource = sourceFactory(lifetime.Token) ?? throw new InvalidDataException("The video source factory returned an empty instance.");
            lock (gate)
            {
                source = openedSource;
                if (closeRequested)
                {
                    request.Supersede();
                    return;
                }
            }

            var first = openedSource.ReadFrame(lifetime.Token);
            CommitPosition(request, first, first?.Time ?? MediaTime.Zero);
            return;
        }

        if (request.Operation == PlaybackOperation.PLAY)
        {
            lock (gate)
            {
                if (closeRequested || request.Generation != snapshot.Generation)
                {
                    request.Supersede();
                    return;
                }

                if (snapshot.State != VideoPlaybackState.PLAYING)
                {
                    clockOriginPosition = snapshot.Position;
                    clockOriginTimestamp = timeProvider.GetTimestamp();
                    snapshot = snapshot with { State = reachedEnd ? VideoPlaybackState.ENDED : VideoPlaybackState.PLAYING };
                    PulsePresentationUnderLock();
                }

                request.Complete();
            }

            return;
        }

        try
        {
            var frames = source!;
            bool Obsolete() => IsSuperseded(request.Generation);
            var frame = frames.SeekFrame(request.Target, Obsolete, lifetime.Token);
            if (frame is not null && request.Operation is PlaybackOperation.PREVIOUS_FRAME or PlaybackOperation.NEXT_FRAME)
            {
                frame = ReadAdjacentFrame(frames, frame, request.Operation == PlaybackOperation.NEXT_FRAME, Obsolete);
                CommitPosition(request, frame, frame.Time);
            }
            else
            {
                CommitPosition(request, frame, request.Target);
            }
        }
        catch (Exception) when (IsSuperseded(request.Generation))
        {
            needsResynchronization = true;
            request.Supersede();
        }
    }

    private PositionedVideoFrame ReadAdjacentFrame(IVideoFrameSource frames, PositionedVideoFrame current, bool forward,
        Func<bool> isSuperseded)
    {
        if (forward && current.ReachedEnd || !forward && current.IsBeforeFirst)
        {
            return current;
        }

        var boundary = current.Time;
        MediaTime target;
        using (current)
        {
            if (forward)
            {
                target = current.NextFrameTime ?? throw new InvalidDataException("The current frame lacks the boundary of the next frame.");
            }
            else
            {
                var timeBase = current.Frame.Info.DisplayTiming?.Timestamp.TimeBase ?? MediaTimeBase.TimeSpanTicks;
                target = boundary - new MediaTime(timeBase.Numerator, timeBase.Denominator);
            }
        }

        var candidate = frames.SeekFrame(target, isSuperseded, lifetime.Token);
        while (!forward && candidate?.NextFrameTime is { } next && next < boundary)
        {
            candidate.Dispose();
            candidate = frames.SeekFrame(next, isSuperseded, lifetime.Token);
        }
        return candidate ?? throw new InvalidDataException("Unable to obtain the adjacent display frames.");
    }

    private void CommitPosition(PlaybackRequest request, PositionedVideoFrame? frame, MediaTime requestedPosition)
    {
        try
        {
            ValidateFrame(frame);
            lock (gate)
            {
                if (closeRequested || request.Generation != snapshot.Generation)
                {
                    needsResynchronization = true;
                    request.Supersede();
                    return;
                }

                var position = frame is { IsBeforeFirst: true } || frame is { ReachedEnd: true } && playbackRange is null
                    ? frame.Time : requestedPosition;
                reachedEnd = frame is null || frame.ReachedEnd && playbackRange is null;
                nextFrameTime = frame?.NextFrameTime ?? playbackRange?.End;
                needsResynchronization = false;
                snapshot = snapshot with
                {
                    State = frame is null ? VideoPlaybackState.ENDED : VideoPlaybackState.PAUSED,
                    Position = position,
                    DisplayTime = frame?.Time
                };
                var result = new VideoSeekResult(requestedPosition, frame?.Time, frame?.NextFrameTime, request.Generation,
                    frame?.IsBeforeFirst ?? false, reachedEnd);
                if (frame is not null)
                {
                    PublishUnderLock(frame, request.Generation);
                    frame = null;
                }

                PulsePresentationUnderLock();
                request.Complete(request.Operation == PlaybackOperation.SEEK ? result : null);
            }
        }
        finally
        {
            frame?.Dispose();
        }
    }

    private void AdvancePlayback(long generation)
    {
        PositionedVideoFrame? frame = null;
        try
        {
            MediaTime position;
            lock (gate)
            {
                position = GetPositionUnderLock();
                if (playbackRange is { } range && position >= range.End)
                {
                    CompleteRangeUnderLock(range);
                    return;
                }
            }

            frame = needsResynchronization
                ? source!.SeekFrame(position, () => IsSuperseded(generation), lifetime.Token)
                : source!.ReadFrame(lifetime.Token);
            while (true)
            {
                ValidateFrame(frame);
                lock (gate)
                {
                    if (closeRequested || generation != snapshot.Generation)
                    {
                        needsResynchronization = true;
                        return;
                    }

                    position = GetPositionUnderLock();
                    if (playbackRange is { } range && (position >= range.End || frame is not null && frame.Time >= range.End))
                    {
                        CompleteRangeUnderLock(range);
                        return;
                    }
                    if (frame is null)
                    {
                        reachedEnd = true;
                        nextFrameTime = null;
                        snapshot = snapshot with { State = VideoPlaybackState.ENDED, Position = snapshot.DisplayTime ?? snapshot.Position };
                        PulsePresentationUnderLock();
                        return;
                    }

                    if (frame.NextFrameTime is null || frame.NextFrameTime > position)
                    {
                        reachedEnd = frame.ReachedEnd && playbackRange is null;
                        nextFrameTime = frame.NextFrameTime ?? playbackRange?.End;
                        needsResynchronization = false;
                        snapshot = snapshot with { DisplayTime = frame.Time };
                        if (reachedEnd && snapshot.State == VideoPlaybackState.PLAYING)
                        {
                            snapshot = snapshot with { State = VideoPlaybackState.ENDED, Position = frame.Time };
                        }

                        PublishUnderLock(frame, generation);
                        frame = null;
                        PulsePresentationUnderLock();
                        return;
                    }
                }

                frame.Dispose();
                frame = source!.ReadFrame(lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (IsSuperseded(generation))
        {
            needsResynchronization = true;
        }
        finally
        {
            frame?.Dispose();
        }
    }

    private async Task WaitForCommandOrTimeAsync(Task command, MediaTime remaining)
    {
        var maximumDelay = MediaTime.FromTimeSpan(TimeSpan.FromDays(1));
        var bounded = remaining < maximumDelay ? remaining : maximumDelay;
        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var delay = Task.Delay(bounded.ToTimeSpan(MediaTimeRounding.CEILING), timeProvider, delayCancellation.Token);
        await Task.WhenAny(command, delay).ConfigureAwait(false);
        await delayCancellation.CancelAsync().ConfigureAwait(false);
    }

    private bool IsSuperseded(long generation)
    {
        lock (gate)
        {
            return closeRequested || generation != snapshot.Generation;
        }
    }

    private async Task CompleteCloseAsync(Exception? error)
    {
        try
        {
            await worker.ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                snapshot = snapshot with { State = VideoPlaybackState.CLOSED, Position = GetPositionUnderLock() };
                PulsePresentationUnderLock();
            }
        }

        if (error is not null)
        {
            await Task.FromException(error).ConfigureAwait(false);
        }
    }

    private void SetFault(Exception error)
    {
        lock (gate)
        {
            snapshot = snapshot with { State = VideoPlaybackState.FAULTED, Position = GetPositionUnderLock(), Error = error };
            ClearPresentationsUnderLock();
            PulsePresentationUnderLock();
        }
    }

    private MediaTime GetPositionUnderLock()
    {
        if (snapshot.State != VideoPlaybackState.PLAYING)
        {
            return snapshot.Position;
        }

        if (externalPosition?.Invoke() is { } position)
        {
            clockOriginPosition = position;
            clockOriginTimestamp = timeProvider.GetTimestamp();
            return playbackRange is { } range && position > range.End ? range.End : position;
        }

        var elapsed = unchecked(timeProvider.GetTimestamp() - clockOriginTimestamp);
        if (elapsed < 0)
        {
            throw new InvalidOperationException("The playback clock must increase monotonically.");
        }

        var result = clockOriginPosition + new MediaTime(elapsed, timestampFrequency);
        return playbackRange is { } bounded && result > bounded.End ? bounded.End : result;
    }

    private void PublishUnderLock(PositionedVideoFrame frame, long generation)
    {
        if (playbackRange is { } range && (frame.Time >= range.End || frame.NextFrameTime is { } next && next <= range.Start))
        {
            frame.Dispose();
            return;
        }
        while (presentations.Count >= presentationCapacity)
        {
            presentations.Dequeue().Dispose();
        }

        if (preparationOptions is null)
        {
            presentations.Enqueue(new(frame, generation));
        }
        else
        {
            var bytes = GetPreparationFrameBytes(frame.Frame);
            preparationPendingCount++;
            preparationPendingBytes += bytes;
            presentations.Enqueue(new(frame, generation, () => ReleasePreparation(bytes)));
        }
        PulsePresentationUnderLock();
    }

    private void CompleteRangeUnderLock(MediaTimeRange range)
    {
        reachedEnd = true;
        nextFrameTime = null;
        snapshot = snapshot with { State = VideoPlaybackState.ENDED, Position = range.End };
        PulsePresentationUnderLock();
    }

    private void ClearPresentationsUnderLock()
    {
        preparedTimings.Clear();
        while (presentations.TryDequeue(out var presentation))
        {
            presentation.Dispose();
        }
    }

    private void PulseCommandUnderLock()
    {
        var previous = commandChanged;
        commandChanged = CreateSignal();
        previous.TrySetResult(true);
    }

    private void PulsePresentationUnderLock()
    {
        var previous = presentationChanged;
        presentationChanged = CreateSignal();
        previous.TrySetResult(true);
    }

    private static TaskCompletionSource<bool> CreateSignal()
    {
        return new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static void ValidateFrame(PositionedVideoFrame? frame)
    {
        if (frame is null)
        {
            return;
        }

        if (frame.NextFrameTime is { } next && next <= frame.Time)
        {
            throw new InvalidDataException("The time of the next frame in the sequence must increase strictly.");
        }

        if (frame.ReachedEnd != (frame.NextFrameTime is null))
        {
            throw new InvalidDataException("The end marker of the current frame does not match the time of the next frame.");
        }
    }
}

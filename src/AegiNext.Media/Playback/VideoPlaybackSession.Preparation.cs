using AegiNext.Core.Timing;
using AegiNext.Media.Decoding;
using AegiNext.Media.Preview;

namespace AegiNext.Media.Playback;

public sealed partial class VideoPlaybackSession
{
    private readonly Queue<PreparedVideoTiming> preparedTimings = new();
    private readonly Queue<VideoPreparationCostObservation> decodeCosts = new();
    private VideoPreparationOptions? preparationOptions;
    private MediaTime downstreamPreparationLead;
    private MediaTime minimumPreparationLead;
    private MediaTime preparationLead;
    private int preparationPendingCount;
    private long preparationPendingBytes;

    /// <summary>The session is used to obtain the same monotonic time provider that is utilized for scheduling and processing duration measurements.</summary>
    public TimeProvider TimeProvider => timeProvider;

    /// <summary>The advance time used by the scheduler has been obtained. This value is limited to the maximum allowable range specified in the configuration.</summary>
    public MediaTime PreparationLead
    {
        get
        {
            lock (gate)
            {
                RefreshDecodePreparationLeadUnderLock();
                return preparationLead;
            }
        }
    }

    /// <summary>The maximum preparation advance range that can be obtained is used for cost estimation and delivery scheduling, ensuring that these processes remain within the same boundary.</summary>
    public MediaTime MaximumPreparationAhead
    {
        get
        {
            lock (gate)
            {
                return (preparationOptions ?? throw new InvalidOperationException("Frame preparation has not been configured for this session.")).MaximumAhead;
            }
        }
    }

    /// <summary>Select the pre-prepared mode before opening the file. The original frames and decoding pointers remain exclusive to this session.</summary>
    public void ConfigurePreparation(VideoPreparationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closeRequested, this);
            if (snapshot.State != VideoPlaybackState.CREATED)
            {
                throw new InvalidOperationException("Frame preparation can only be configured before opening the video.");
            }
            preparationOptions = options;
        }
    }

    /// <summary>The preparation scope should be adjusted based on the measured costs of decoding, conversion, and delivery. It is necessary to allow a minimum lead time so that the delivery pipeline can continue to function normally.</summary>
    public void SetPreparationLead(MediaTime lead, MediaTime? minimumLead = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lead, MediaTime.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumLead ?? lead, MediaTime.Zero);
        lock (gate)
        {
            var options = preparationOptions ?? throw new InvalidOperationException("Frame preparation has not been configured for this session.");
            downstreamPreparationLead = lead < options.MaximumAhead ? lead : options.MaximumAhead;
            var minimum = minimumLead ?? lead;
            minimumPreparationLead = minimum < downstreamPreparationLead ? minimum : downstreamPreparationLead;
            RefreshDecodePreparationLeadUnderLock();
            PulseCommandUnderLock();
        }
    }

    /// <summary>One frame is reserved for early conversion purposes. It's possible that the frame hasn't yet reached the display time. Therefore, the caller must schedule the presentation based on the actual interval.</summary>
    public ValueTask<VideoPresentation?> ReadPreparationAsync(CancellationToken cancellationToken = default)
    {
        return ReadPresentationCoreAsync(true, cancellationToken);
    }

    /// <summary>Wait for the original media clock to reach the target position. Pauses, terminates, or requests changes will be returned so that the caller can re-verify their identity.</summary>
    public Task WaitForPositionAsync(MediaTime target, CancellationToken cancellationToken = default)
    {
        return WaitForPositionAsync(target, Snapshot.Generation, cancellationToken);
    }

    /// <summary>Wait for the target only in the specified iteration. Any new positioning or pause will immediately terminate the waiting process for the old frame.</summary>
    public async Task WaitForPositionAsync(MediaTime target, long generation, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task changed;
            MediaTime remaining;
            lock (gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                remaining = target - GetPositionUnderLock();
                if (closeRequested || snapshot.Generation != generation || snapshot.State != VideoPlaybackState.PLAYING || remaining <= MediaTime.Zero)
                {
                    return;
                }
                changed = commandChanged.Task;
            }
            using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            var delay = Task.Delay(remaining.ToTimeSpan(MediaTimeRounding.CEILING), timeProvider, delayCancellation.Token);
            await Task.WhenAny(changed, delay).WaitAsync(cancellationToken).ConfigureAwait(false);
            await delayCancellation.CancelAsync().ConfigureAwait(false);
        }
    }

    private MediaTime? GetPreparationDueUnderLock(out bool advance)
    {
        advance = false;
        RefreshDecodePreparationLeadUnderLock();
        UpdatePreparedTimingUnderLock();
        if (snapshot.State != VideoPlaybackState.PLAYING)
        {
            return null;
        }
        var position = GetPositionUnderLock();
        MediaTime? due = preparedTimings.TryPeek(out var timing) ? timing.Time - position : null;
        var hasRoom = preparationPendingCount < preparationOptions!.PendingCapacity;
        if (hasRoom && (needsResynchronization || nextFrameTime is not null))
        {
            var preparationDue = needsResynchronization ? MediaTime.Zero : nextFrameTime!.Value - position - preparationLead;
            if (preparationDue <= MediaTime.Zero)
            {
                advance = true;
                return MediaTime.Zero;
            }
            due = due is { } existing && existing < preparationDue ? existing : preparationDue;
        }
        if (playbackRange is { } range)
        {
            var boundary = range.End - position;
            due = due is { } existing && existing < boundary ? existing : boundary;
        }
        return due;
    }

    private void UpdatePreparedTimingUnderLock()
    {
        if (preparationOptions is null || snapshot.State != VideoPlaybackState.PLAYING)
        {
            return;
        }
        var position = GetPositionUnderLock();
        if (playbackRange is { } range && position >= range.End)
        {
            CompleteRangeUnderLock(range);
            return;
        }
        while (preparedTimings.TryPeek(out var timing) && timing.Time <= position)
        {
            preparedTimings.Dequeue();
            snapshot = snapshot with { DisplayTime = timing.Time };
            if (timing.ReachedEnd && playbackRange is null)
            {
                reachedEnd = true;
                snapshot = snapshot with { State = VideoPlaybackState.ENDED, Position = timing.Time };
                PulsePresentationUnderLock();
                return;
            }
        }
    }

    private void AdvancePreparation(long generation)
    {
        PositionedVideoFrame? frame = null;
        try
        {
            MediaTime target;
            lock (gate)
            {
                RefreshDecodePreparationLeadUnderLock();
                target = GetPositionUnderLock() + (needsResynchronization ? preparationLead : minimumPreparationLead);
            }
            var resynchronized = needsResynchronization;
            frame = ReadPreparationFrame(generation, target, resynchronized, out var readCost);
            while (true)
            {
                ValidateFrame(frame);
                var resynchronize = false;
                lock (gate)
                {
                    if (closeRequested || generation != snapshot.Generation)
                    {
                        needsResynchronization = true;
                        return;
                    }
                    var position = GetPositionUnderLock();
                    if (playbackRange is { } range && (position >= range.End || frame is not null && frame.Time >= range.End))
                    {
                        nextFrameTime = null;
                        needsResynchronization = false;
                        if (position >= range.End)
                        {
                            CompleteRangeUnderLock(range);
                        }
                        return;
                    }
                    if (frame is null)
                    {
                        nextFrameTime = null;
                        needsResynchronization = false;
                        return;
                    }
                    if (playbackRange is { } bounded && target >= bounded.End)
                    {
                        target = position;
                    }
                    var behindClock = frame.NextFrameTime is { } end && end <= position;
                    if (!resynchronized && behindClock && frame.NextFrameTime is { } next && readCost >= next - frame.Time)
                    {
                        target = position + downstreamPreparationLead;
                        if (playbackRange is { } seekBounded && target >= seekBounded.End)
                        {
                            target = position;
                        }
                        resynchronize = true;
                    }
                    else if (resynchronized || frame.NextFrameTime is null || frame.NextFrameTime > target)
                    {
                        nextFrameTime = frame.NextFrameTime;
                        needsResynchronization = behindClock;
                        preparedTimings.Enqueue(new(frame.Time, frame.NextFrameTime, frame.ReachedEnd));
                        PublishUnderLock(frame, generation);
                        frame = null;
                        UpdatePreparedTimingUnderLock();
                        return;
                    }
                }
                frame.Dispose();
                resynchronized |= resynchronize;
                frame = ReadPreparationFrame(generation, target, resynchronize, out readCost);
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

    private PositionedVideoFrame? ReadPreparationFrame(long generation, MediaTime target, bool seek, out MediaTime elapsed)
    {
        var started = timeProvider.GetTimestamp();
        try
        {
            return seek
                ? source!.SeekFrame(target, () => IsSuperseded(generation), lifetime.Token)
                : source!.ReadFrame(lifetime.Token);
        }
        finally
        {
            elapsed = MediaTime.FromTimeSpan(timeProvider.GetElapsedTime(started));
            lock (gate)
            {
                decodeCosts.Enqueue(new(elapsed, timeProvider.GetTimestamp()));
                while (decodeCosts.Count > 16)
                {
                    decodeCosts.Dequeue();
                }
                RefreshDecodePreparationLeadUnderLock();
            }
        }
    }

    private void RefreshDecodePreparationLeadUnderLock()
    {
        if (preparationOptions is not { } options)
        {
            return;
        }
        var timestamp = timeProvider.GetTimestamp();
        var maximumAge = options.MaximumAhead.ToTimeSpan(MediaTimeRounding.CEILING);
        while (decodeCosts.TryPeek(out var cost) && timeProvider.GetElapsedTime(cost.Timestamp, timestamp) >= maximumAge)
        {
            decodeCosts.Dequeue();
        }
        var decodeLead = decodeCosts.Count == 0 ? MediaTime.Zero : decodeCosts.Max(cost => cost.Cost);
        var lead = downstreamPreparationLead + decodeLead;
        preparationLead = lead < options.MaximumAhead ? lead : options.MaximumAhead;
    }

    private long GetPreparationFrameBytes(IVideoFrame frame)
    {
        if (frame is AudioOnlyVideoFrame)
        {
            return 0;
        }

        var bytes = 0L;
        for (var index = 0; index < frame.Info.PlaneCount; index++)
        {
            var plane = frame.GetPlaneInfo(index);
            bytes = checked(bytes + Math.Max(plane.RowBytes, Math.Abs((long)plane.SourceStride)) * plane.Height);
        }
        var options = preparationOptions!;
        if (bytes > options.MaximumPendingBytes / options.PendingCapacity)
        {
            throw new NotSupportedException("The source video frames exceed the per-frame memory budget for preparation.");
        }
        return bytes;
    }

    private void ReleasePreparation(long bytes)
    {
        lock (gate)
        {
            preparationPendingCount--;
            preparationPendingBytes -= bytes;
            PulseCommandUnderLock();
        }
    }
}

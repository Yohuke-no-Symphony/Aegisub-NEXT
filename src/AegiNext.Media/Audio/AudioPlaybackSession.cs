using AegiNext.Core.Timing;
using System.Diagnostics;

namespace AegiNext.Media.Audio;

/// <summary>
/// The audio master clock is calibrated using the system output clock and device settings; the PCM device queue has a maximum capacity of 250ms.
/// </summary>
public sealed class AudioPlaybackSession : IAsyncDisposable
{
    private const int SAMPLE_RATE = 48000;
    private const int TARGET_FRAMES = 9600;
    private readonly IAudioSampleSource source;
    private readonly IAudioOutput output;
    private Func<AudioOutputClockSnapshot, MediaTime>? calibration;
    private readonly Lock stateGate = new();
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task worker;
    private readonly float[] silence = new float[8192];
    private AudioSampleBlock? pending;
    private int pendingOffset;
    private long originSample;
    private long submitted;
    private long nextSample;
    private MediaTime position;
    private bool playing;
    private bool closed;
    private bool eof;
    private Exception? error;
    private Task? closeTask;
    private Task commands = Task.CompletedTask;
    private long controlRevision;
    private MediaTimeRange? playbackRange;
    private bool reachedPlaybackRangeEnd;
    private long? rangeDrainedAt;
    private AudioOutputClockSnapshot clockSnapshot = new(0, 0, 1, "unknown", "estimated", 0, AudioClockQuality.ESTIMATED, 0);
    private long clockEpoch;
    private string clockDeviceId = "unknown";

    /// <summary>
    /// Take over the created sources and outputs; the caller constructs them in a background thread, pauses the initial device, and locates it to the original timeline target.
    /// </summary>
    public AudioPlaybackSession(IAudioSampleSource source, IAudioOutput output, MediaTime initialPosition,
        Func<AudioOutputClockSnapshot, MediaTime>? calibration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        if (source.Format.SampleRate != SAMPLE_RATE || source.Format.Channels != 2)
        {
            throw new ArgumentException("The playback source must be 48kHz stereo.", nameof(source));
        }

        this.source = source;
        this.output = output;
        this.calibration = calibration;
        source.Seek(initialPosition);
        output.SetPaused(true);
        output.Clear();
        ResetPosition(initialPosition);
        worker = Task.Run(RunAsync);
    }

    public MediaTime Position
    {
        get
        {
            lock (stateGate)
            {
                try
                {
                    return ReadPositionUnderLock();
                }
                catch (Exception exception)
                {
                    RecordFailureUnderLock(exception);
                    return position;
                }
            }
        }
    }

    public Exception? Error
    {
        get
        {
            lock (stateGate)
            {
                return error;
            }
        }
    }

    public AudioOutputClockSnapshot ClockSnapshot
    {
        get
        {
            lock (stateGate)
            {
                _ = Position;
                return error is null ? clockSnapshot : clockSnapshot with { Quality = AudioClockQuality.UNAVAILABLE };
            }
        }
    }

    /// <summary>During pauses, the calibration read by device is replaced. The caller then reconstructs the output time mapping using the original position seek method.</summary>
    public void ConfigureCalibration(Func<AudioOutputClockSnapshot, MediaTime>? provider)
    {
        lock (stateGate)
        {
            ThrowIfUnavailable();
            if (playing)
            {
                throw new InvalidOperationException("Please pause the playback before changing the audio device settings.");
            }
            calibration = provider;
        }
    }

    public int BufferedFrames
    {
        get
        {
            lock (stateGate)
            {
                return closed ? 0 : output.QueuedFrames;
            }
        }
    }

    public bool ReachedPlaybackRangeEnd
    {
        get
        {
            lock (stateGate)
            {
                return reachedPlaybackRangeEnd;
            }
        }
    }

    /// <summary>Pause and reposition the playback range. Clear any old buffers. If set to null, it will revert to a mode where there is no specific playback range, but the process remains paused.</summary>
    public Task SetPlaybackRangeAsync(MediaTimeRange? range)
    {
        lock (stateGate)
        {
            ThrowIfUnavailable();
            controlRevision++;
            output.SetPaused(true);
            var target = ReadPositionUnderLock();
            playing = false;
            return EnqueueUnderLock(async () =>
            {
                await operationGate.WaitAsync(lifetime.Token).ConfigureAwait(false);
                try
                {
                    lock (stateGate)
                    {
                        playbackRange = range;
                    }
                    ResetDecoder(range?.Start ?? target);
                }
                finally
                {
                    operationGate.Release();
                }
            });
        }
    }

    /// <summary>Open the default output device and the specified audio track in the background. Initially, everything is paused.</summary>
    public static Task<AudioPlaybackSession> OpenAsync(string path, int streamIndex, MediaTime initialPosition,
        CancellationToken cancellationToken = default)
    {
        return OpenAsync(path, streamIndex, initialPosition, null, cancellationToken);
    }

    /// <summary>Turn on the system's output devices, and use the corresponding devices to perform additional adjustments to the audio delay settings.</summary>
    public static Task<AudioPlaybackSession> OpenAsync(string path, int streamIndex, MediaTime initialPosition,
        Func<AudioOutputClockSnapshot, MediaTime>? calibration, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var source = FfmpegAudioDecoder.Open(path, streamIndex, cancellationToken: cancellationToken);
            SystemAudioOutput? output = null;
            try
            {
                using var registration = cancellationToken.UnsafeRegister(static state => ((IAudioSampleSource)state!).Cancel(), source);
                output = new SystemAudioOutput();
                cancellationToken.ThrowIfCancellationRequested();
                return new AudioPlaybackSession(source, output, initialPosition, calibration);
            }
            catch
            {
                output?.Dispose();
                source.Dispose();
                throw;
            }
        }, cancellationToken);
    }

    /// <summary>After filling the limited pre-buffers, the device consumption can be resumed.</summary>
    public Task PlayAsync()
    {
        lock (stateGate)
        {
            ThrowIfUnavailable();
            var requestedRevision = ++controlRevision;
            return EnqueueUnderLock(() => PlayCoreAsync(requestedRevision));
        }
    }

    private async Task PlayCoreAsync(long requestedRevision)
    {
        await operationGate.WaitAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            Fill();
            lock (stateGate)
            {
                ThrowIfUnavailable();
                if (requestedRevision != controlRevision)
                {
                    throw new OperationCanceledException("The audio recovery request has been paused or replaced by a new operation.");
                }

                output.SetPaused(false);
                playing = true;
            }
        }
        finally
        {
            operationGate.Release();
        }
    }

    /// <summary>Pause the device immediately and freeze the consumption clock, ensuring that samples that have not been consumed are retained.</summary>
    public Task PauseAsync()
    {
        lock (stateGate)
        {
            if (closed)
            {
                return Task.CompletedTask;
            }

            controlRevision++;
            output.SetPaused(true);
            _ = ReadPositionUnderLock();
            playing = false;
            rangeDrainedAt = null;
        }

        return Task.CompletedTask;
    }

    /// <summary>Pause and clear data from the old device. Undecode the content, and cut off the desired portion based on the sample precision.</summary>
    public Task SeekAsync(MediaTime target)
    {
        lock (stateGate)
        {
            ThrowIfUnavailable();
            controlRevision++;
            output.SetPaused(true);
            _ = ReadPositionUnderLock();
            playing = false;
            return EnqueueUnderLock(() => SeekCoreAsync(target));
        }
    }

    private async Task SeekCoreAsync(MediaTime target)
    {
        await operationGate.WaitAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            ResetDecoder(target);
        }
        finally
        {
            operationGate.Release();
        }
    }

    private void ResetDecoder(MediaTime target)
    {
        source.Seek(target, lifetime.Token);
        lock (stateGate)
        {
            ThrowIfUnavailable();
            output.Clear();
            ResetPosition(target);
            reachedPlaybackRangeEnd = false;
            rangeDrainedAt = null;
        }
        pending = null;
        pendingOffset = 0;
        eof = false;
        Fill();
    }

    /// <summary>Set the volume; muting can be achieved through zero gain, without changing the playback clock.</summary>
    public void SetGain(float gain)
    {
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            output.SetGain(gain);
        }
    }

    /// <summary>Cancel blocking reads, pause output, and wait for the work cycle to complete. All operations are now canceled.</summary>
    public Task CloseAsync()
    {
        lock (stateGate)
        {
            if (closeTask is not null)
            {
                return closeTask;
            }

            closed = true;
            playing = false;
            controlRevision++;
            closeTask = Task.Run(() => CloseCoreAsync(commands));
            return closeTask;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                await operationGate.WaitAsync(lifetime.Token).ConfigureAwait(false);
                try
                {
                    Fill();
                }
                finally
                {
                    operationGate.Release();
                }

                await Task.Delay(5, lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            lock (stateGate)
            {
                RecordFailureUnderLock(exception);
            }
        }
    }

    private void Fill()
    {
        while (!lifetime.IsCancellationRequested)
        {
            var capacity = Math.Min(4096, TARGET_FRAMES - output.QueuedFrames);
            if (playbackRange is { } range)
            {
                var endSample = range.End.ToTimestamp(new(1, SAMPLE_RATE), MediaTimeRounding.CEILING).Value;
                capacity = (int)Math.Min(capacity, Math.Max(0, endSample - nextSample));
                if (nextSample >= endSample && output.QueuedFrames == 0)
                {
                    lock (stateGate)
                    {
                        if (playing)
                        {
                            rangeDrainedAt ??= Stopwatch.GetTimestamp();
                            var clock = output.ReadClock();
                            var tail = clock.Quality == AudioClockQuality.SYSTEM
                                ? Math.Max(0, (calibration?.Invoke(clock) ?? MediaTime.Zero).ToTimeSpan(MediaTimeRounding.CEILING).TotalSeconds)
                                : (double)output.LatencyFrames / SAMPLE_RATE;
                            if (Stopwatch.GetElapsedTime(rangeDrainedAt.Value).TotalSeconds >= tail)
                            {
                                position = range.End;
                                playing = false;
                                reachedPlaybackRangeEnd = true;
                                output.SetPaused(true);
                            }
                        }
                    }
                }
            }
            if (capacity <= 0)
            {
                return;
            }

            if (pending is null && !eof)
            {
                pending = source.Read(lifetime.Token);
                pendingOffset = 0;
                eof = pending is null;
            }

            var blockSample = pending?.Start.ToTimestamp(new(1, SAMPLE_RATE), MediaTimeRounding.CEILING).Value ?? nextSample;
            if (pending is not null && blockSample + pendingOffset < nextSample)
            {
                pendingOffset += (int)Math.Min(pending.FrameCount - pendingOffset, nextSample - blockSample - pendingOffset);
                if (pendingOffset == pending.FrameCount)
                {
                    pending = null;
                    continue;
                }
            }

            int frames;
            if (pending is null || blockSample + pendingOffset > nextSample)
            {
                frames = pending is null ? capacity : (int)Math.Min(capacity, blockSample + pendingOffset - nextSample);
                output.Write(silence.AsSpan(0, frames * 2));
            }
            else
            {
                frames = Math.Min(capacity, pending.FrameCount - pendingOffset);
                output.Write(pending.Samples.Span.Slice(pendingOffset * 2, frames * 2));
                pendingOffset += frames;
                if (pendingOffset == pending.FrameCount)
                {
                    pending = null;
                }
            }

            nextSample += frames;
            lock (stateGate)
            {
                submitted += frames;
            }
        }
    }

    private MediaTime ReadPositionUnderLock()
    {
        if (playing && !closed && error is null)
        {
            clockSnapshot = output.ReadClock();
            if (clockSnapshot.Quality == AudioClockQuality.UNAVAILABLE || clockSnapshot.Epoch != clockEpoch ||
                clockSnapshot.DeviceId != clockDeviceId || clockSnapshot.PlayedFrames < 0 || clockSnapshot.HostFrequency <= 0)
            {
                throw new IOException("The audio output clock is invalid or the device has changed. It is necessary to restart the playback device.");
            }

            var consumed = clockSnapshot.Quality == AudioClockQuality.SYSTEM
                ? Math.Clamp(clockSnapshot.PlayedFrames, 0, submitted)
                : Math.Max(0, submitted - clockSnapshot.QueuedFrames - output.LatencyFrames);
            if (consumed == 0)
            {
                return position;
            }
            var estimated = new MediaTime(checked(originSample + consumed), SAMPLE_RATE);
            estimated -= calibration?.Invoke(clockSnapshot) ?? MediaTime.Zero;
            if (estimated > position)
            {
                position = playbackRange is { } range && estimated > range.End ? range.End : estimated;
            }
        }

        return position;
    }

    private void ResetPosition(MediaTime target)
    {
        originSample = target.ToTimestamp(new(1, SAMPLE_RATE), MediaTimeRounding.CEILING).Value;
        nextSample = originSample;
        submitted = 0;
        position = target;
        clockSnapshot = output.ReadClock();
        if (clockSnapshot.Quality == AudioClockQuality.UNAVAILABLE)
        {
            throw new IOException("The audio output device does not have a playback clock available.");
        }
        clockEpoch = clockSnapshot.Epoch;
        clockDeviceId = clockSnapshot.DeviceId;
    }

    private void ThrowIfUnavailable()
    {
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (error is not null)
            {
                throw new InvalidOperationException("Audio playback failed.", error);
            }
        }
    }

    private Task EnqueueUnderLock(Func<Task> operation)
    {
        var previous = commands;
        commands = Task.Run(async () =>
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try
            {
                await operation().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && exception is not ObjectDisposedException)
            {
                lock (stateGate)
                {
                    RecordFailureUnderLock(exception);
                }

                throw;
            }
        });
        return commands;
    }

    private void RecordFailureUnderLock(Exception exception)
    {
        error = exception;
        playing = false;
        try
        {
            output.SetPaused(true);
        }
        catch (Exception pauseError)
        {
            error = new AggregateException(exception, pauseError);
        }
    }

    private async Task CloseCoreAsync(Task pendingCommands)
    {
        var failures = new List<Exception>();
        try
        {
            lifetime.Cancel();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        try
        {
            source.Cancel();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        try
        {
            output.SetPaused(true);
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        await pendingCommands.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await worker.ConfigureAwait(false);
        try
        {
            source.Dispose();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        try
        {
            output.Dispose();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        pending = null;
        operationGate.Dispose();
        lifetime.Dispose();
        if (failures.Count > 0)
        {
            throw new AggregateException("An error occurred while shutting down the audio system. All available resources have been tried for recycling.", failures);
        }
    }
}

using AegiNext.Core.Timing;
using AegiNext.Media.Analysis;

namespace AegiNext.Media.Tests.Analysis;

/// <summary>Validation of the viewport replacement only cancels the read wait; the complete cache construction and independent detail decoding can continue as usual.</summary>
public sealed class AudioAnalysisCancellationTests
{
    /// <summary>Reject the cancellation request before acceptance. Do not replace the currently active viewport, nor restart the full scan process.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AlreadyCanceledRequestsCannotReplaceActiveOrQueuedLatestWork(bool overview, bool queued)
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = BlockFirstRead(_ => 0.5F, WaveformAnalyzer.SAMPLE_RATE * 4L, entered, release);
        await using var session = new AudioAnalysisSession(_ => source, new(MediaTime.Zero), new(4));
        var active = Submit(session, new(MediaTime.Zero, 512, 64), overview);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var latest = queued ? Submit(session, new(new(2), 512, 64), overview) : active;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Task rejected;
        try
        {
            rejected = Submit(session, new(new(1), 512, 64), overview, canceled.Token);
            Assert.False(latest.IsCompleted);
            Assert.True(rejected.IsCanceled);
        }
        finally
        {
            release.Set();
        }
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rejected);
        Assert.Equal(canceled.Token, error.CancellationToken);
        await latest.WaitAsync(TimeSpan.FromSeconds(5));
        if (queued)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        }
        await session.PrepareCacheAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, source.CancelCount);
        Assert.Equal(1, source.SeekCount);
        Assert.Equal(4L * WaveformAnalyzer.SAMPLE_RATE, source.FramesRead);
    }

    /// <summary>Even when the entrance is closed, exceptions for releasing resources are still prioritized. The original contract remains unchanged, regardless of any cancellation tokens provided.</summary>
    [Fact]
    public async Task ClosedSessionsKeepTheirDisposedContractEvenForAlreadyCanceledRequests()
    {
        await using var session = new AudioAnalysisSession(_ => throw new InvalidOperationException("Do not open the PCM source."),
            new(MediaTime.Zero), new(4));
        await session.DisposeAsync();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var request = new WaveformAnalysisRequest(MediaTime.Zero, 512, 64);
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = session.GetLayersAsync(request, true, true, canceled.Token);
        });
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = session.GetOverviewAsync(request, true, canceled.Token);
        });
    }

    /// <summary>The viewport cancels the pending operations, allowing the cache construction to continue and serving subsequent valid requests.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterAdmissionLeavesTheSingleCacheScanUsable(bool overview)
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = BlockFirstRead(_ => 0.5F, WaveformAnalyzer.SAMPLE_RATE * 4L, entered, release);
        await using var session = new AudioAnalysisSession(_ => source, new(MediaTime.Zero), new(4));
        using var cancellation = new CancellationTokenSource();
        var pending = Submit(session, new(MediaTime.Zero, 512, 64), overview, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(0, source.CancelCount);
        }
        finally
        {
            release.Set();
        }
        await session.PrepareCacheAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var reads = source.ReadCount;
        var latest = await session.GetWindowAsync(new(new(2), 512, 64), false).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0.5F, latest.Waveform.Peaks.Span[1]);
        Assert.Equal(reads, source.ReadCount);
        Assert.Equal(1, source.SeekCount);
        Assert.Equal(0, source.CancelCount);
    }

    /// <summary>For hour-level media, the extremely fine waveforms only read the final local range, without initiating full-copy caching.</summary>
    [Theory]
    [InlineData(7200)]
    [InlineData(10800)]
    public async Task RapidFineWaveformReplacementsDeliverTheCompleteFinalLongMediaWindow(int duration)
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        static float Sample(long index) => (float)(0.5 * Math.Sin(index * 2 * Math.PI * 1000 / WaveformAnalyzer.SAMPLE_RATE));
        var source = BlockFirstRead(Sample, (long)duration * WaveformAnalyzer.SAMPLE_RATE, entered, release);
        const long CACHE_BYTES = 8L * 1024 * 1024;
        var builds = 0;
        await using var session = new AudioAnalysisSession(_ =>
        {
            Interlocked.Increment(ref builds);
            throw new InvalidOperationException("The extremely fine waveform cannot be opened from a complete scan source.");
        }, new(MediaTime.Zero), new(duration), CACHE_BYTES, detailSourceFactory: _ => source);
        var first = session.GetWindowAsync(new(new(duration / 2), 32, 64), false);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var superseded = new List<Task<AudioAnalysisWindow>>();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var finalRequest = new WaveformAnalysisRequest(new(duration - 2), 32, 2048);
        Task<AudioAnalysisWindow> final;
        try
        {
            for (var index = 0; index < 40; index++)
            {
                var request = new WaveformAnalysisRequest(new((duration - 10) * 8L + index, 8), 1 << index % 8, 64);
                superseded.Add(session.GetWindowAsync(request, false));
                _ = session.GetLayersAsync(request, true, false, canceled.Token);
            }
            final = session.GetWindowAsync(finalRequest, false);
            var rejected = session.GetLayersAsync(new(MediaTime.Zero, 512, 64), true, true, canceled.Token);
            Assert.True(rejected.IsCanceled);
            Assert.False(final.IsCompleted);
        }
        finally
        {
            release.Set();
        }
        var result = await final.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        foreach (var task in superseded)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }
        Assert.Equal(finalRequest, result.Waveform.Request);
        var peaks = result.Waveform.Peaks.ToArray();
        Assert.Equal(finalRequest.BucketCount * 2, peaks.Length);
        for (var bucket = 0; bucket < finalRequest.BucketCount; bucket++)
        {
            Assert.True(peaks[bucket * 2] < -0.25F || peaks[bucket * 2 + 1] > 0.25F);
        }
        Assert.Null(result.Spectrogram);
        Assert.InRange(source.FramesRead, 1, 250000);
        Assert.InRange(source.SeekCount, 1, 3);
        Assert.InRange(session.CachedBytes, 1, CACHE_BYTES);
        Assert.Equal(0, source.CancelCount);
        Assert.Equal(0, builds);
        Assert.False(session.IsCacheComplete);
    }

    private static WindowAudioSource BlockFirstRead(Func<long, float> sample, long endSample,
        TaskCompletionSource entered, ManualResetEventSlim release)
    {
        var reads = 0;
        return new(sample, endSample)
        {
            BeforeRead = token =>
            {
                if (Interlocked.Increment(ref reads) == 1)
                {
                    entered.TrySetResult();
                    release.Wait(token);
                }
            }
        };
    }

    private static Task Submit(AudioAnalysisSession session, WaveformAnalysisRequest request, bool overview,
        CancellationToken cancellationToken = default)
    {
        if (overview)
        {
            return session.GetOverviewAsync(request, true, cancellationToken);
        }
        return session.GetLayersAsync(request, true, true, cancellationToken);
    }
}

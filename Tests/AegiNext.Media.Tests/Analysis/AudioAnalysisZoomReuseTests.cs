using AegiNext.Core.Timing;
using AegiNext.Media.Analysis;

namespace AegiNext.Media.Tests.Analysis;

/// <summary>Verifying that the persistence is accurate: Only read from the cache when switching between full, partial, and resolution modes.</summary>
public sealed class AudioAnalysisZoomReuseTests
{
    private const long CACHE_BYTES = 2L * 1024 * 1024;

    /// <summary>When the complete rough view and the detailed local view alternate, restoring the complete view does not result in any new PCM reads or positioning operations.</summary>
    [Fact]
    public async Task FullWindowAndLocalOrdinaryZoomShareTheCompletedCacheWithoutAdditionalIo()
    {
        const int SECONDS = 8;
        var source = new WindowAudioSource(Tone, (long)SECONDS * WaveformAnalyzer.SAMPLE_RATE);
        await using var session = new AudioAnalysisSession(_ => source, new(MediaTime.Zero), new(SECONDS), CACHE_BYTES);
        var request = FullRequest(SECONDS, 16384);
        var full = await session.GetWindowAsync(request, true);
        await session.PrepareCacheAsync();
        var reads = source.ReadCount;
        var frames = source.FramesRead;
        var seeks = source.SeekCount;

        await session.GetWindowAsync(new(new(4), 512, 256), true);
        var restored = await session.GetWindowAsync(request, true);

        Assert.Equal(reads, source.ReadCount);
        Assert.Equal(frames, source.FramesRead);
        Assert.Equal(seeks, source.SeekCount);
        Assert.Equal(full.Waveform.Peaks.ToArray(), restored.Waveform.Peaks.ToArray());
        Assert.Equal(full.Spectrogram!.Levels.ToArray(), restored.Spectrogram!.Levels.ToArray());
        Assert.InRange(session.CachedBytes, 0, CACHE_BYTES);
    }

    /// <summary>The basic waveform summary retains the peak value of each sample. There is no need for re-decoding when converting between fine and coarse resolutions within the analyzed range.</summary>
    [Fact]
    public async Task WaveformSummariesPreserveBoundaryImpulsesAcrossCoarserAndFinerResolutionsWithoutIo()
    {
        const int SECONDS = 8;
        static float Sample(long index) => index switch
        {
            8191 => -0.8F,
            8192 => 0.7F,
            32767 => -0.6F,
            32768 => 0.4F,
            192000 => 0.9F,
            383999 => -0.75F,
            _ => 0
        };
        var source = new WindowAudioSource(Sample, (long)SECONDS * WaveformAnalyzer.SAMPLE_RATE);
        await using var session = new AudioAnalysisSession(_ => source, new(MediaTime.Zero), new(SECONDS), CACHE_BYTES);
        await session.GetWindowAsync(FullRequest(SECONDS, 8192), false);
        await session.PrepareCacheAsync();
        var reads = source.ReadCount;
        var frames = source.FramesRead;
        var seeks = source.SeekCount;
        var impulses = new (long Sample, float Value)[]
        {
            (8191, -0.8F), (8192, 0.7F), (32767, -0.6F), (32768, 0.4F),
            (192000, 0.9F), (383999, -0.75F)
        };
        foreach (var resolution in new[] { 32768, 4096, 512, 8192 })
        {
            var result = await session.GetWindowAsync(FullRequest(SECONDS, resolution), false);
            var expected = new float[result.Waveform.BucketCount * 2];
            foreach (var impulse in impulses)
            {
                var bucket = (int)(impulse.Sample / resolution);
                expected[bucket * 2] = Math.Min(expected[bucket * 2], impulse.Value);
                expected[bucket * 2 + 1] = Math.Max(expected[bucket * 2 + 1], impulse.Value);
            }
            Assert.Equal(expected, result.Waveform.Peaks.ToArray());
            Assert.Equal(reads, source.ReadCount);
            Assert.Equal(frames, source.FramesRead);
            Assert.Equal(seeks, source.SeekCount);
            Assert.InRange(session.CachedBytes, 0, CACHE_BYTES);
        }
    }

    /// <summary>The coarser spectrum column reuse yields similar FFT results compared to the finer media center grid. There is no need for further positioning or reading.</summary>
    [Fact]
    public async Task CoarserSpectrumCopiesTheFineCenterSubsetWithoutAdditionalIo()
    {
        const int SECONDS = 8;
        var source = new WindowAudioSource(Tone, (long)SECONDS * WaveformAnalyzer.SAMPLE_RATE);
        await using var session = new AudioAnalysisSession(_ => source, new(MediaTime.Zero), new(SECONDS), CACHE_BYTES);
        var fineResult = await session.GetLayersAsync(FullRequest(SECONDS, 2048), false, true);
        var fine = Assert.IsType<SpectrogramData>(fineResult.Spectrogram);
        await session.PrepareCacheAsync();
        var reads = source.ReadCount;
        var frames = source.FramesRead;
        var seeks = source.SeekCount;

        var coarseResult = await session.GetLayersAsync(FullRequest(SECONDS, 8192), false, true);

        var coarse = Assert.IsType<SpectrogramData>(coarseResult.Spectrogram);
        Assert.True(coarse.ColumnDuration > fine.ColumnDuration);
        Assert.Contains(coarse.Levels.ToArray(), value => value > 100);
        var firstFineCenter = fine.Start + fine.ColumnDuration / 2;
        for (var column = 0; column < coarse.Width; column++)
        {
            var center = coarse.Start + coarse.ColumnDuration * column + coarse.ColumnDuration / 2;
            if (center >= new MediaTime(SECONDS))
            {
                for (var row = 0; row < coarse.Height; row++)
                {
                    Assert.Equal(0, coarse.Levels.Span[row * coarse.Width + column]);
                }
                continue;
            }
            var fineColumn = checked((int)((center - firstFineCenter)
                .ToTimestamp(new(fine.ColumnDuration.Numerator, fine.ColumnDuration.Denominator), MediaTimeRounding.FLOOR).Value));
            Assert.InRange(fineColumn, 0, fine.Width - 1);
            Assert.Equal(center, firstFineCenter + fine.ColumnDuration * fineColumn);
            for (var row = 0; row < coarse.Height; row++)
            {
                Assert.Equal(fine.Levels.Span[row * fine.Width + fineColumn], coarse.Levels.Span[row * coarse.Width + column]);
            }
        }
        Assert.Equal(reads, source.ReadCount);
        Assert.Equal(frames, source.FramesRead);
        Assert.Equal(seeks, source.SeekCount);
        Assert.InRange(session.CachedBytes, 0, CACHE_BYTES);
    }

    /// <summary>When reusing the summary, PTS gaps remain silent. It has been confirmed that requests after EOF and the restoration of coarse full segments do not require re-reading the source data.</summary>
    [Fact]
    public async Task SummaryReuseKeepsTimestampGapsAndConfirmedEofSilentWithoutAdditionalIo()
    {
        var source = new WindowAudioSource(_ => 0.25F, 3L * WaveformAnalyzer.SAMPLE_RATE)
        {
            Gap = (WaveformAnalyzer.SAMPLE_RATE, 2L * WaveformAnalyzer.SAMPLE_RATE)
        };
        await using var session = new AudioAnalysisSession(_ => source, new(MediaTime.Zero), new(8), CACHE_BYTES);
        await session.GetWindowAsync(FullRequest(8, 8192), true);
        await session.PrepareCacheAsync();
        var reads = source.ReadCount;
        var frames = source.FramesRead;
        var seeks = source.SeekCount;
        var gap = await session.GetWindowAsync(new(new(5, 4), 512, 64), true);
        Assert.All(gap.Waveform.Peaks.ToArray(), value => Assert.Equal(0, value));
        Assert.All(gap.Spectrogram!.Levels.ToArray(), value => Assert.Equal(0, value));
        var pastEnd = await session.GetWindowAsync(new(new(4), 512, 128), true);
        Assert.All(pastEnd.Waveform.Peaks.ToArray(), value => Assert.Equal(0, value));
        Assert.All(pastEnd.Spectrogram!.Levels.ToArray(), value => Assert.Equal(0, value));
        var coarse = await session.GetWindowAsync(FullRequest(8, 8192), true);
        var waveform = coarse.Waveform;
        var bucketDuration = new MediaTime(waveform.SamplesPerBucket, WaveformAnalyzer.SAMPLE_RATE);
        for (var bucket = 0; bucket < waveform.BucketCount; bucket++)
        {
            var start = waveform.Start + bucketDuration * bucket;
            if (start >= new MediaTime(3) || start >= new MediaTime(1) && start + bucketDuration <= new MediaTime(2))
            {
                Assert.Equal(0, waveform.Peaks.Span[bucket * 2]);
                Assert.Equal(0, waveform.Peaks.Span[bucket * 2 + 1]);
            }
        }
        var spectrum = Assert.IsType<SpectrogramData>(coarse.Spectrogram);
        for (var column = 0; column < spectrum.Width; column++)
        {
            var center = spectrum.Start + spectrum.ColumnDuration * column + spectrum.ColumnDuration / 2;
            if (center < new MediaTime(3) && (center < new MediaTime(11, 10) || center > new MediaTime(19, 10)))
            {
                continue;
            }
            for (var row = 0; row < spectrum.Height; row++)
            {
                Assert.Equal(0, spectrum.Levels.Span[row * spectrum.Width + column]);
            }
        }
        Assert.Equal(reads, source.ReadCount);
        Assert.Equal(frames, source.FramesRead);
        Assert.Equal(seeks, source.SeekCount);
        Assert.InRange(session.CachedBytes, 0, CACHE_BYTES);
    }

    private static WaveformAnalysisRequest FullRequest(int seconds, int samplesPerBucket)
    {
        var samples = (long)seconds * WaveformAnalyzer.SAMPLE_RATE;
        return new(MediaTime.Zero, samplesPerBucket, checked((int)((samples + samplesPerBucket - 1) / samplesPerBucket)));
    }

    private static float Tone(long sample)
    {
        return (float)(0.5 * Math.Sin(sample * 2 * Math.PI * 1000 / WaveformAnalyzer.SAMPLE_RATE));
    }
}

using AegiNext.Core.Timing;
using AegiNext.Media.Analysis;
using AegiNext.Media.Audio;
using AegiNext.Media.Tests.Audio;
using AegiNext.Media.Tests.Decoding;
using Xunit.Abstractions;

namespace AegiNext.Media.Tests.Analysis;

/// <summary>Verified that compressed audio retains the beginning and end data, as well as continuous PCM intervals during full low-resolution analysis.</summary>
[Collection(nameof(NativeDecoderTestGroup))]
public sealed class AudioAnalysisFullRangeTests(ITestOutputHelper output)
{
    /// <summary>After five minutes, AAC resampling from 44.1 kHz to 48 kHz and maintaining the continuity until the end of the actual file.</summary>
    [AudioFact]
    public async Task FiveMinuteAacDecodesThroughItsTailWithoutPcmTimestampRegressionOrEarlyEof()
    {
        using var fixture = await AacFullRangeFixture.CreateAsync();
        using var decoder = FfmpegAudioDecoder.Open(fixture.MediaPath, 0, new(WaveformAnalyzer.SAMPLE_RATE, 1));
        decoder.Seek(MediaTime.Zero);
        MediaTime? next = null;
        long frames = 0;
        while (decoder.Read() is { } block)
        {
            Assert.Equal(new AudioSampleFormat(WaveformAnalyzer.SAMPLE_RATE, 1), block.Format);
            if (next is { } expected)
            {
                Assert.Equal(expected, block.Start);
            }
            else
            {
                var firstFrameLimit = new MediaTime(1024, 44100)
                    .ToTimestamp(new(1, WaveformAnalyzer.SAMPLE_RATE), MediaTimeRounding.CEILING).Value;
                Assert.True(block.Start >= MediaTime.Zero);
                Assert.True(block.Start <= new MediaTime(firstFrameLimit, WaveformAnalyzer.SAMPLE_RATE));
            }
            foreach (var value in block.Samples.Span)
            {
                Assert.True(float.IsFinite(value));
            }
            frames += block.FrameCount;
            next = block.Start + new MediaTime(block.FrameCount, WaveformAnalyzer.SAMPLE_RATE);
        }

        var expectedFrames = fixture.Duration.ToTimestamp(new(1, WaveformAnalyzer.SAMPLE_RATE), MediaTimeRounding.CEILING).Value;
        Assert.InRange(frames, expectedFrames - 4096, expectedFrames + 4096);
        decoder.Seek(fixture.Duration - new MediaTime(1));
        var tail = Assert.IsType<AudioSampleBlock>(decoder.Read());
        Assert.Equal(fixture.Duration - new MediaTime(1), tail.Start);
        Assert.Contains(tail.Samples.ToArray(), value => value > 0.05F);
        Assert.Contains(tail.Samples.ToArray(), value => value < -0.05F);
    }

    /// <summary>After the local results were replaced by the overall request, both layers and the independent spectrum layer covered the first and last five minutes of AAC.</summary>
    [AudioFact]
    public async Task FiveMinuteAacZoomOutReplacesTheOldLocalLayersAndPreservesSpectrumOnlyTailEnergy()
    {
        using var fixture = await AacFullRangeFixture.CreateAsync();
        await using var session = AudioAnalysisSession.Open(fixture.MediaPath, 0, new(MediaTime.Zero), fixture.Duration);
        var initial = await session.GetWindowAsync(new(new(150), 512, 256), true);
        Assert.True(initial.Waveform.Start > MediaTime.Zero);
        const int SAMPLES_PER_BUCKET = 32768;
        var sampleCount = fixture.Duration.ToTimestamp(new(1, WaveformAnalyzer.SAMPLE_RATE), MediaTimeRounding.CEILING).Value;
        var request = new WaveformAnalysisRequest(MediaTime.Zero, SAMPLES_PER_BUCKET,
            checked((int)((sampleCount + SAMPLES_PER_BUCKET - 1) / SAMPLES_PER_BUCKET)));

        var full = await session.GetWindowAsync(request, true);

        Assert.Equal(request, full.Waveform.Request);
        Assert.Equal(MediaTime.Zero, full.Waveform.Start);
        Assert.True(full.Waveform.End >= fixture.Duration);
        for (var bucket = 0; bucket < full.Waveform.BucketCount; bucket++)
        {
            Assert.True(full.Waveform.Peaks.Span[bucket * 2] < -0.05F, $"The {bucket}th waveform bucket lacks a negative peak.");
            Assert.True(full.Waveform.Peaks.Span[bucket * 2 + 1] > 0.05F, $"The {bucket}th waveform bucket lacks a positive peak value.");
        }
        var fullSpectrum = Assert.IsType<SpectrogramData>(full.Spectrogram);
        AssertToneCoverage(fullSpectrum, fixture.Duration);
        var spectrumOnly = await session.GetLayersAsync(request, false, true);
        Assert.Null(spectrumOnly.Waveform);
        var spectrum = Assert.IsType<SpectrogramData>(spectrumOnly.Spectrogram);
        AssertToneCoverage(spectrum, fixture.Duration);
        Assert.Equal(fullSpectrum.Start, spectrum.Start);
        Assert.Equal(fullSpectrum.End, spectrum.End);
        Assert.Equal(fullSpectrum.Levels.ToArray(), spectrum.Levels.ToArray());
    }

    /// <summary>AAC When the adjacent frame declared by the container is shorter than the decoded frame, the local version is still returned as a complete file. PCM There should be no overlap between the two versions.</summary>
    [AudioFact]
    public async Task ShortAacPacketDurationsDoNotTurnAFullRangeRequestIntoOverlappingPcm()
    {
        using var fixture = await AacFullRangeFixture.CreateAsync(1, shortPacketDurations: true, sampleRate: 48000);
        await using var session = AudioAnalysisSession.Open(fixture.MediaPath, 0, new(MediaTime.Zero), fixture.Duration);
        var initial = await session.GetWindowAsync(new(new(1, 2), 512, 16), true);
        Assert.Contains(initial.Waveform.Peaks.ToArray(), value => value > 0.05F);
        var full = await session.GetWindowAsync(new(MediaTime.Zero, 512, 94), true);
        Assert.Equal(MediaTime.Zero, full.Waveform.Start);
        Assert.True(full.Waveform.End >= fixture.Duration);
        Assert.Contains(full.Waveform.Peaks.ToArray(), value => value > 0.05F);
        var spectrum = Assert.IsType<SpectrogramData>(full.Spectrogram);
        var row = (int)(Math.Log(1000.0 / 40) / Math.Log(8000.0 / 40) * spectrum.Height);
        for (var column = 0; column < spectrum.Width; column++)
        {
            var center = spectrum.Start + spectrum.ColumnDuration * column + spectrum.ColumnDuration / 2;
            if (center < new MediaTime(1, 20) || center > new MediaTime(9, 10))
            {
                continue;
            }
            Assert.True(spectrum.Levels.Span[row * spectrum.Width + column] > 100,
                $"Column {column} ({center}) is missing spectral energy after the compressed frame duration boundary.");
        }
    }

    /// <summary>44.1 The compressed frame duration of kHz and AAC remains continuous after being resampled 16 times at kHz. The rounding at the end is limited to two samples.</summary>
    [AudioFact]
    public async Task ShortAacPacketDurationsRemainContinuousWhenResampledToSixteenKilohertz()
    {
        await AssertResampledShortPacketDurationsAsync(16000);
    }

    /// <summary>44.1 The compressed frame duration of kHz and AAC remains continuous after being resampled to 48 kHz. The rounding at the end is limited to two samples.</summary>
    [AudioFact]
    public async Task ShortAacPacketDurationsRemainContinuousWhenResampledToFortyEightKilohertz()
    {
        await AssertResampledShortPacketDurationsAsync(48000);
    }

    private static async Task AssertResampledShortPacketDurationsAsync(int sampleRate)
    {
        using var fixture = await AacFullRangeFixture.CreateAsync(1, shortPacketDurations: true, sampleRate: 44100);
        using var decoder = FfmpegAudioDecoder.Open(fixture.MediaPath, 0, new(sampleRate, 1));
        decoder.Seek(MediaTime.Zero);
        MediaTime? next = null;
        long firstSample = 0;
        long frames = 0;
        double maximumAmplitude = 0;
        while (decoder.Read() is { } block)
        {
            Assert.Equal(new AudioSampleFormat(sampleRate, 1), block.Format);
            if (next is { } expected)
            {
                Assert.Equal(expected, block.Start);
            }
            else
            {
                firstSample = block.Start.ToTimestamp(new(1, sampleRate), MediaTimeRounding.FLOOR).Value;
                var initialFrameLimit = new MediaTime(1024, 44100)
                    .ToTimestamp(new(1, sampleRate), MediaTimeRounding.CEILING).Value;
                Assert.InRange(firstSample, 0, initialFrameLimit);
            }
            frames += block.FrameCount;
            next = block.Start + new MediaTime(block.FrameCount, sampleRate);
            foreach (var value in block.Samples.Span)
            {
                Assert.True(float.IsFinite(value));
                maximumAmplitude = Math.Max(maximumAmplitude, Math.Abs(value));
            }
        }
        var expectedEndSample = fixture.Duration.ToTimestamp(new(1, sampleRate), MediaTimeRounding.TO_EVEN).Value;
        Assert.InRange(firstSample + frames, expectedEndSample - 2, expectedEndSample + 2);
        Assert.True(maximumAmplitude > 0.05);
    }

    private void AssertToneCoverage(SpectrogramData spectrum, MediaTime duration)
    {
        Assert.True(spectrum.Start <= MediaTime.Zero);
        Assert.True(spectrum.End >= duration);
        var row = (int)(Math.Log(1000.0 / 40) / Math.Log(8000.0 / 40) * spectrum.Height);
        var halfWindow = new MediaTime(SpectrogramAnalyzer.FFT_SIZE / 2, SpectrogramAnalyzer.SAMPLE_RATE);
        var firstCompleteCenter = halfWindow + new MediaTime(1024, 44100);
        var coveredColumns = 0;
        var lastCoveredCenter = MediaTime.Zero;
        output.WriteLine($"First cached center={spectrum.Start + spectrum.ColumnDuration / 2}, 1 kHz level={spectrum.Levels.Span[row * spectrum.Width]}.");
        for (var column = 0; column < spectrum.Width; column++)
        {
            var center = spectrum.Start + spectrum.ColumnDuration * column + spectrum.ColumnDuration / 2;
            if (center < firstCompleteCenter || center > duration - halfWindow)
            {
                continue;
            }
            Assert.True(spectrum.Levels.Span[row * spectrum.Width + column] > 100,
                $"Column {column} ({center}) is missing 1 kHz spectral energy.");
            coveredColumns++;
            lastCoveredCenter = center;
        }
        output.WriteLine($"Complete FFT windows with 1 kHz energy: {coveredColumns}/{spectrum.Width}; last center={lastCoveredCenter}, duration={duration}.");
        Assert.True(coveredColumns > spectrum.Width * 0.99);
        Assert.True(lastCoveredCenter > duration - new MediaTime(1));
    }
}

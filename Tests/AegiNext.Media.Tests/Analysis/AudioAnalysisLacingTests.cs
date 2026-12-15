using AegiNext.Core.Timing;
using AegiNext.Media.Analysis;
using AegiNext.Media.Tests.Audio;

namespace AegiNext.Media.Tests.Analysis;

public sealed class AudioAnalysisLacingTests
{
    /// <summary>The real FLAC lacing source can perform waveform and spectrum window analysis while retaining a non-zero media origin.</summary>
    [AudioFact]
    public async Task LacedFlacProducesWaveformAndSpectrumWithANonzeroMediaOrigin()
    {
        using var fixture = await FlacLacingFixture.CreateAsync(offsetMilliseconds: 500);
        await using var session = AudioAnalysisSession.Open(fixture.MediaPath, 0, new(fixture.Origin), fixture.Duration);
        var request = new WaveformAnalysisRequest(new(1, 4), 512, 128);
        var result = await session.GetWindowAsync(request, true);
        Assert.Equal(request.Start, result.Waveform.Start);
        Assert.Contains(result.Waveform.Peaks.ToArray(), sample => sample > 0.4F);
        Assert.NotNull(result.Spectrogram);
        Assert.Contains(result.Spectrogram.Levels.ToArray(), level => level > 150);
        var previous = await session.GetWindowAsync(new(MediaTime.Zero, 512, 64), true);
        Assert.Contains(previous.Spectrogram!.Levels.ToArray(), level => level > 150);
    }

    /// <summary>The legal positive gaps between Blocks remain silent in both the waveform and the spectrum.</summary>
    [AudioFact]
    public async Task ARealTimestampGapRemainsSilentInBothAnalysisLayers()
    {
        using var fixture = await FlacLacingFixture.CreateAsync(shiftMilliseconds: 250);
        await using var session = AudioAnalysisSession.Open(fixture.MediaPath, 0, new(MediaTime.Zero), fixture.Duration);
        var gap = await session.GetWindowAsync(new(new(3, 4), 32, 64), true);
        Assert.All(gap.Waveform.Peaks.ToArray(), sample => Assert.Equal(0, sample));
        Assert.All(gap.Spectrogram!.Levels.ToArray(), level => Assert.Equal(0, level));
        var after = await session.GetWindowAsync(new(new(5, 4), 512, 32), true);
        Assert.Contains(after.Waveform.Peaks.ToArray(), sample => sample > 0.4F);
        Assert.Contains(after.Spectrogram!.Levels.ToArray(), level => level > 150);
    }

    /// <summary>The true negative overlap of independent blocks is still explicitly rejected by the analysis of the PCM contract.</summary>
    [AudioFact]
    public async Task ARealTimestampOverlapIsStillRejectedByTheAnalysisPcmReader()
    {
        using var fixture = await FlacLacingFixture.CreateAsync(shiftMilliseconds: -100);
        await using var session = AudioAnalysisSession.Open(fixture.MediaPath, 0, new(MediaTime.Zero), fixture.Duration);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.GetWindowAsync(new(MediaTime.Zero, 512, 96), true));
        Assert.Contains("timestamp", error.Message);
    }
}

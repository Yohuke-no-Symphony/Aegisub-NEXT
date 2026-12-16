using AegiNext.Application.Speakers;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Tests.Presets;

public sealed class SpeakerVoiceWaveformTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortClipsUseOnlyThePcmChunkAndKeepQuietSamples(bool rf64)
    {
        var clip = Clip([1, 0, short.MinValue, short.MaxValue, -8192], rf64);

        var peaks = SpeakerVoiceWaveform.GetPeaks(clip);

        Assert.Equal(new MediaTime(5, 16_000), clip.Duration);
        Assert.Equal<float>([1f / 32768, 0f, 1f, 32767f / 32768, 0.25f], peaks);
    }

    [Fact]
    public void UnevenBucketsKeepTheLargestAbsolutePeakAndIncludeTheFinalSample()
    {
        var samples = new short[48_001];
        samples[0] = 256;
        samples[45] = -16_384;
        samples[46] = 8192;
        samples[^1] = short.MinValue;

        var peaks = SpeakerVoiceWaveform.GetPeaks(Clip(samples));

        Assert.Equal(1024, peaks.Length);
        Assert.Equal(0.5f, peaks[0]);
        Assert.Equal(0.25f, peaks[1]);
        Assert.All(peaks[2..^1], peak => Assert.Equal(0f, peak));
        Assert.Equal(1f, peaks[^1]);
    }

    [Fact]
    public void SilenceRemainsFlatAtMaximumDuration()
    {
        var peaks = SpeakerVoiceWaveform.GetPeaks(Clip(new short[30 * 16_000]));

        Assert.Equal(1024, peaks.Length);
        Assert.All(peaks, peak => Assert.Equal(0f, peak));
    }

    private static SpeakerVoiceClip Clip(ReadOnlySpan<short> samples, bool rf64 = false)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        var dataLength = samples.Length * sizeof(short);
        var riffLength = 36 + (rf64 ? 36 : 0) + 10 + dataLength;
        writer.Write(rf64 ? "RF64"u8 : "RIFF"u8);
        writer.Write(rf64 ? uint.MaxValue : (uint)riffLength);
        writer.Write("WAVE"u8);
        if (rf64)
        {
            writer.Write("ds64"u8);
            writer.Write(28);
            writer.Write((long)riffLength);
            writer.Write((long)dataLength);
            writer.Write((long)samples.Length);
            writer.Write(0);
        }
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(16_000);
        writer.Write(32_000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("JUNK"u8);
        writer.Write(1);
        writer.Write((byte)255);
        writer.Write((byte)0);
        writer.Write("data"u8);
        writer.Write(rf64 ? uint.MaxValue : (uint)dataLength);
        foreach (var sample in samples)
        {
            writer.Write(sample);
        }
        return new([.. buffer.ToArray()], DateTimeOffset.UnixEpoch);
    }
}

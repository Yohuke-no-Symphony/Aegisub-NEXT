using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AegiNext.Application.Speakers;

/// <summary>Builds a compact amplitude envelope from a stored voice sample.</summary>
public static class SpeakerVoiceWaveform
{
    private const int MAXIMUM_PEAK_COUNT = 1024;
    private const float FULL_SCALE = 32768f;

    /// <summary>Returns absolute peaks in chronological order, linearly scaled from silence (0) to full scale (1).</summary>
    public static ImmutableArray<float> GetPeaks(SpeakerVoiceClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        var pcm = SpeakerVoicePcm.GetData(clip.WavData.AsSpan());
        var sampleCount = pcm.Length / sizeof(short);
        var peakCount = Math.Min(MAXIMUM_PEAK_COUNT, sampleCount);
        var peaks = ImmutableArray.CreateBuilder<float>(peakCount);
        var sampleIndex = 0;
        for (var bucket = 0; bucket < peakCount; bucket++)
        {
            var end = (bucket + 1) * sampleCount / peakCount;
            var peak = 0;
            for (; sampleIndex < end; sampleIndex++)
            {
                var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm[(sampleIndex * sizeof(short))..]);
                peak = Math.Max(peak, Math.Abs((int)sample));
            }
            peaks.Add(peak / FULL_SCALE);
        }
        return peaks.MoveToImmutable();
    }
}

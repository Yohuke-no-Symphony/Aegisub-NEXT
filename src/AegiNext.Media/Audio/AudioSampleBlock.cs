using AegiNext.Core.Timing;

namespace AegiNext.Media.Audio;

/// <summary>
/// Retain the independent interleaved float32 sample blocks of the original media timeline.
/// </summary>
public sealed class AudioSampleBlock
{
    /// <summary>
    /// Copy and take over a complete PCM block, sharing ownership with the cache that is not multiplexed with the decoder.
    /// </summary>
    public AudioSampleBlock(AudioSampleFormat format, MediaTime start, ReadOnlySpan<float> samples)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (samples.Length == 0 || samples.Length % format.Channels != 0 || samples.Length > 524288)
        {
            throw new ArgumentException("The PCM block must contain whole channel frames and fit within the capacity limit.", nameof(samples));
        }

        Format = format;
        Start = start;
        Samples = samples.ToArray();
    }

    public AudioSampleFormat Format { get; }
    public MediaTime Start { get; }
    public ReadOnlyMemory<float> Samples { get; }
    public int FrameCount => Samples.Length / Format.Channels;
}

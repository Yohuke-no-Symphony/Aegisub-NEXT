namespace AegiNext.Media.Audio;

/// <summary>
/// Interleaved sampling rate in float32 format PCM, along with the number of channels.
/// </summary>
public sealed record AudioSampleFormat
{
    /// <summary>
    /// Create bounded mono or stereo output formats.
    /// </summary>
    public AudioSampleFormat(int sampleRate = 48000, int channels = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sampleRate, 192000);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 2);
        SampleRate = sampleRate;
        Channels = channels;
    }

    public int SampleRate { get; }
    public int Channels { get; }
}

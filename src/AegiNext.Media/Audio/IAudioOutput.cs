namespace AegiNext.Media.Audio;

/// <summary>
/// Bounded 48kHz Stereo PCM Output Devices; Queue statistics use source format samples per frame.
/// </summary>
public interface IAudioOutput : IDisposable
{
    int QueuedFrames { get; }
    int LatencyFrames { get; }

    /// <summary>Reading the playback position and device identity; the old output only provides estimates of queues with clear markings.</summary>
    AudioOutputClockSnapshot ReadClock()
    {
        return new(0, 0, 1, "unknown", "estimated", 0, AudioClockQuality.ESTIMATED, QueuedFrames);
    }

    /// <summary>Write interleaved stereo samples; the total number of frames in the queue shall not exceed 12,000.</summary>
    void Write(ReadOnlySpan<float> samples);
    /// <summary>Pause or resume device consumption.</summary>
    void SetPaused(bool paused);
    /// <summary>Clear the PCM devices that still have unconsummed resources.</summary>
    void Clear();
    /// <summary>Set the output gain to a value between 0 and 1.</summary>
    void SetGain(float gain);
}

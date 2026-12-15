namespace AegiNext.Media.Audio;

/// <summary>The output position of the atomic read. The playback frame starts from the most recent Clear, with the host time using the corresponding frequency.</summary>
public sealed record AudioOutputClockSnapshot(
    long PlayedFrames,
    long HostTimestamp,
    long HostFrequency,
    string DeviceId,
    string Backend,
    long Epoch,
    AudioClockQuality Quality,
    int QueuedFrames,
    int SampleRate = 48000,
    int Channels = 2);

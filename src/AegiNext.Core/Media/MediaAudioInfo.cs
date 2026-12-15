namespace AegiNext.Core.Media;

/// <summary>
/// The sampling rate of the audio stream, the number of channels, and the names of the original channel arrangements. Those arrangements that are missing cannot be determined based on the number of channels alone.
/// </summary>
public sealed record MediaAudioInfo
{
    public int? SampleRate { get; init; }

    public int? Channels { get; init; }

    public string? ChannelLayout { get; init; }
}

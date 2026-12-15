namespace AegiNext.Media.Audio;

/// <summary>The basis for observing the output clock; when the device fails, it is not possible to continue using the last reading as a reliable playback position.</summary>
public enum AudioClockQuality
{
    UNAVAILABLE,
    ESTIMATED,
    SYSTEM
}

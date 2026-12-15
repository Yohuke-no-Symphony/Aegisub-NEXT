namespace AegiNext.Media.Audio;

/// <summary>Explicitly select the output of SDL3; the playback clock is marked as a buffer estimate.</summary>
public sealed class SdlAudioOutput : NativeAudioOutput
{
    /// <summary>Create a default output device of type SDL that is initially paused.</summary>
    public SdlAudioOutput() : base(false)
    {
    }
}

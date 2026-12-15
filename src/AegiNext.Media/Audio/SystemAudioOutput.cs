namespace AegiNext.Media.Audio;

/// <summary>macOS is used in CoreAudio, while Windows uses WASAPI; other platforms explicitly use SDL for clock estimation.</summary>
public sealed class SystemAudioOutput : NativeAudioOutput
{
    /// <summary>Create the default system output and the playback clock for the same output stream, with an initial pause.</summary>
    public SystemAudioOutput() : base(true)
    {
    }
}

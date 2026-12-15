using AegiNext.Media.Decoding;

namespace AegiNext.Desktop.Settings;

/// <summary>Request to switch the decoding method used for the current preview session.</summary>
public sealed class SettingsPreviewDecodeModeChangedEventArgs(VideoDecodeMode mode) : EventArgs
{
    public VideoDecodeMode Mode { get; } = mode;
}

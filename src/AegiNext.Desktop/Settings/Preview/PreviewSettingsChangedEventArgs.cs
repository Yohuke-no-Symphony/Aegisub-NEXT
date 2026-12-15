namespace AegiNext.Desktop.Settings.Preview;

/// <summary>Bring the confirmed trial duration, excluding the original input draft.</summary>
public sealed class PreviewSettingsChangedEventArgs(int subtitleAuditionMilliseconds) : EventArgs
{
    public int SubtitleAuditionMilliseconds { get; } = subtitleAuditionMilliseconds;
}

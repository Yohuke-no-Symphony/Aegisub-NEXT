using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Settings.Updates;

/// <summary>Bring along the confirmed automatic inspection settings and publishing channels.</summary>
public sealed class UpdateSettingsChangedEventArgs(bool autoCheckUpdates, UpdateChannel updateChannel) : EventArgs
{
    public bool AutoCheckUpdates { get; } = autoCheckUpdates;
    public UpdateChannel UpdateChannel { get; } = updateChannel;
}

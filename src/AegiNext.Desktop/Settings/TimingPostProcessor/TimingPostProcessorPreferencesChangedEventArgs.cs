namespace AegiNext.Desktop.Settings.TimingPostProcessor;

/// <summary>Carry the confirmed processing parameters, excluding incomplete numerical drafts.</summary>
public sealed class TimingPostProcessorPreferencesChangedEventArgs(TimingPostProcessorPreferences preferences) : EventArgs
{
    public TimingPostProcessorPreferences Preferences { get; } = preferences;
}

namespace AegiNext.Desktop.Settings.AudioAnalysis;

/// <summary>Bring along the confirmed audio analysis preferences.</summary>
public sealed class AudioAnalysisPreferencesChangedEventArgs(AudioAnalysisPreferences preferences) : EventArgs
{
    public AudioAnalysisPreferences Preferences { get; } = preferences;
}

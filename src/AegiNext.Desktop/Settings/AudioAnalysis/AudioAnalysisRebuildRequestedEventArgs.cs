namespace AegiNext.Desktop.Settings.AudioAnalysis;

/// <summary>By carrying the analysis plan for explicit applications, it is possible to regenerate the same plan.</summary>
public sealed class AudioAnalysisRebuildRequestedEventArgs(AudioAnalysisPreferences preferences) : EventArgs
{
    public AudioAnalysisPreferences Preferences { get; } = preferences;
}

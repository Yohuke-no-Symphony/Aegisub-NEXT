namespace AegiNext.Desktop.Settings.Projects;

/// <summary>Carry the verified project settings, excluding the unconfirmed drafts.</summary>
public sealed class ProjectPreferencesChangedEventArgs(ProjectPreferences preferences) : EventArgs
{
    public ProjectPreferences Preferences { get; } = preferences;
}

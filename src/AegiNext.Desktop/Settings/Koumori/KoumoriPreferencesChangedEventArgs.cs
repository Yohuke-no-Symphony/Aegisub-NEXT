namespace AegiNext.Desktop.Settings.Koumori;

/// <summary>Carry the confirmed automatic timing preferences.</summary>
public sealed class KoumoriPreferencesChangedEventArgs(KoumoriPreferences preferences) : EventArgs
{
    public KoumoriPreferences Preferences { get; } = preferences;
}

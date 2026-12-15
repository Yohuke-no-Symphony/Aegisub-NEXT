using System.Globalization;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Preview;

/// <summary>The draft settings are previewed; the persistence of input confirmation and sharing preferences remains independent.</summary>
public sealed class PreviewSettingsViewModel : ObservableObject
{
    private int subtitleAuditionMilliseconds;
    private string subtitleAuditionMillisecondsText;
    private bool invalidAuditionMilliseconds;

    /// <summary>Use the loaded preferences to set the trial duration and its original input values.</summary>
    public PreviewSettingsViewModel(WorkbenchPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.Validate();
        subtitleAuditionMilliseconds = preferences.SubtitleAuditionMilliseconds;
        subtitleAuditionMillisecondsText = Format(subtitleAuditionMilliseconds);
    }

    public event EventHandler<PreviewSettingsChangedEventArgs>? Changed;
    public int SubtitleAuditionMilliseconds => subtitleAuditionMilliseconds;
    public string? Error => invalidAuditionMilliseconds ? Localization.Get("Settings.SubtitleAuditionMillisecondsInvalid") : null;

    public string SubtitleAuditionMillisecondsText
    {
        get => subtitleAuditionMillisecondsText;
        set => SetProperty(ref subtitleAuditionMillisecondsText, value);
    }

    /// <summary>Commit positive integers in milliseconds; invalid inputs remain unchanged and preferences are not updated.</summary>
    public bool CommitSubtitleAuditionMilliseconds()
    {
        if (!int.TryParse(SubtitleAuditionMillisecondsText, NumberStyles.Integer, CultureInfo.CurrentCulture,
                out var milliseconds) || milliseconds < 1)
        {
            invalidAuditionMilliseconds = true;
            OnPropertyChanged(nameof(Error));
            return false;
        }

        var changed = milliseconds != subtitleAuditionMilliseconds;
        subtitleAuditionMilliseconds = milliseconds;
        OnPropertyChanged(nameof(SubtitleAuditionMilliseconds));
        RestoreSubtitleAuditionMilliseconds();
        if (changed)
        {
            Changed?.Invoke(this, new(milliseconds));
        }

        return true;
    }

    /// <summary>Restored the confirmed trial duration, and removed any verification errors related to this field.</summary>
    public void RestoreSubtitleAuditionMilliseconds()
    {
        SubtitleAuditionMillisecondsText = Format(subtitleAuditionMilliseconds);
        invalidAuditionMilliseconds = false;
        OnPropertyChanged(nameof(Error));
    }

    /// <summary>The saved preferences have been restored, and the original inputs that have not yet been confirmed are retained.</summary>
    public void UpdatePreferences(WorkbenchPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        if (SubtitleAuditionMillisecondsText == Format(subtitleAuditionMilliseconds))
        {
            SubtitleAuditionMillisecondsText = Format(value.SubtitleAuditionMilliseconds);
        }

        subtitleAuditionMilliseconds = value.SubtitleAuditionMilliseconds;
        OnPropertyChanged(nameof(SubtitleAuditionMilliseconds));
    }

    /// <summary>Updated the displayed language to indicate errors, while keeping unverified inputs intact.</summary>
    public void RefreshLanguage() => OnPropertyChanged(nameof(Error));

    private static string Format(int value) => value.ToString(CultureInfo.CurrentCulture);
}

using System.Collections.Immutable;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Appearance;

/// <summary>Instant appearance settings; the application of saving and all windows is coordinated by the workbench.</summary>
public sealed class AppearanceSettingsViewModel : ObservableObject
{
    private bool updating;
    private bool timelineDragOffsetTooltipEnabled;
    private bool timelineDragTimestampTooltipEnabled;
    private bool timelineDragTimestampTooltipOnClick;
    private bool showAudioOnSeparateTracks;
    private int themeIndex;
    private string languageId = "system";
    private int menuLocationIndex;
    private string[] themes = [];
    private ImmutableArray<LanguageInfo> languages = [];
    private string[] menuLocations = [];

    /// <summary>Create a draft of the appearance, without reading or modifying global settings.</summary>
    public AppearanceSettingsViewModel(WorkbenchPreferences preferences, bool? isMacOs = null)
    {
        ShowMenuLocation = isMacOs ?? OperatingSystem.IsMacOS();
        UpdatePreferences(preferences);
    }

    public event EventHandler<SettingsAppearanceChangedEventArgs>? Changed;
    public bool ShowMenuLocation { get; }
    public string[] Themes => themes;
    public IReadOnlyList<LanguageInfo> Languages => languages;
    public string[] MenuLocations => menuLocations;

    public bool TimelineDragOffsetTooltipEnabled
    {
        get => timelineDragOffsetTooltipEnabled;
        set
        {
            if (SetProperty(ref timelineDragOffsetTooltipEnabled, value))
            {
                NotifyChanged();
            }
        }
    }

    public bool TimelineDragTimestampTooltipEnabled
    {
        get => timelineDragTimestampTooltipEnabled;
        set
        {
            if (SetProperty(ref timelineDragTimestampTooltipEnabled, value))
            {
                NotifyChanged();
            }
        }
    }

    public int TimelineTimestampTriggerIndex
    {
        get => timelineDragTimestampTooltipOnClick ? 0 : 1;
        set
        {
            if (value is 0 or 1 && SetProperty(ref timelineDragTimestampTooltipOnClick, value == 0))
            {
                NotifyChanged();
            }
        }
    }

    public bool ShowAudioOnSeparateTracks
    {
        get => showAudioOnSeparateTracks;
        set
        {
            if (SetProperty(ref showAudioOnSeparateTracks, value))
            {
                NotifyChanged();
            }
        }
    }

    public int ThemeIndex
    {
        get => themeIndex;
        set
        {
            if (SetProperty(ref themeIndex, value))
            {
                NotifyChanged();
            }
        }
    }

    public LanguageInfo? SelectedLanguage
    {
        get => languages.FirstOrDefault(language =>
            string.Equals(language.LanguageID, languageId, StringComparison.OrdinalIgnoreCase));
        set
        {
            var language = value is null ? null : languages.FirstOrDefault(language =>
                string.Equals(language.LanguageID, value.LanguageID, StringComparison.OrdinalIgnoreCase));
            if (language is null || string.Equals(languageId, language.LanguageID, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            languageId = language.LanguageID;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LanguageIndex));
            NotifyChanged();
        }
    }

    public int LanguageIndex
    {
        get => SelectedLanguage is { } selected ? languages.IndexOf(selected) : -1;
        set
        {
            if (value >= 0 && value < languages.Length)
            {
                SelectedLanguage = languages[value];
            }
        }
    }

    public int MenuLocationIndex
    {
        get => menuLocationIndex;
        set
        {
            if (SetProperty(ref menuLocationIndex, value))
            {
                NotifyChanged();
            }
        }
    }

    /// <summary>Backfill the applied preferences to prevent any changes from being made by users.</summary>
    public void UpdatePreferences(WorkbenchPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        updating = true;
        try
        {
            themeIndex = (int)value.Theme;
            languageId = value.Language;
            menuLocationIndex = value.WindowMenuOnMac ? 1 : 0;
            TimelineDragOffsetTooltipEnabled = value.TimelineDragOffsetTooltipEnabled;
            TimelineDragTimestampTooltipEnabled = value.TimelineDragTimestampTooltipEnabled;
            TimelineTimestampTriggerIndex = value.TimelineDragTimestampTooltipOnClick ? 0 : 1;
            ShowAudioOnSeparateTracks = value.AudioAnalysis.ShowAudioOnSeparateTracks;
            RefreshLanguage();
        }
        finally
        {
            updating = false;
        }
    }

    /// <summary>Refresh the displayed language, while retaining the input values.</summary>
    public void RefreshLanguage()
    {
        var wasUpdating = updating;
        var previousTheme = themeIndex;
        var previousLanguage = languageId;
        var previousLocation = menuLocationIndex;
        updating = true;
        try
        {
            themes = [Localization.Get("Settings.System"), Localization.Get("Settings.Light"), Localization.Get("Settings.Dark")];
            languages = new[] { new LanguageInfo(Localization.Get("Settings.System"), "system") }
                .Concat(Localization.KnownLanguages).ToImmutableArray();
            menuLocations = [Localization.Get("Settings.SystemMenu"), Localization.Get("Settings.WindowMenu")];
            OnPropertyChanged(nameof(Themes));
            OnPropertyChanged(nameof(Languages));
            OnPropertyChanged(nameof(MenuLocations));
            themeIndex = previousTheme;
            languageId = previousLanguage;
            menuLocationIndex = previousLocation;
            OnPropertyChanged(nameof(ThemeIndex));
            OnPropertyChanged(nameof(LanguageIndex));
            OnPropertyChanged(nameof(SelectedLanguage));
            OnPropertyChanged(nameof(MenuLocationIndex));
        }
        finally
        {
            updating = wasUpdating;
        }
    }

    private void NotifyChanged()
    {
        if (updating || ThemeIndex is < 0 or > 2 || MenuLocationIndex is < 0 or > 1)
        {
            return;
        }

        var preferences = new WorkbenchPreferences
        {
            Theme = (WorkbenchTheme)ThemeIndex, Language = languageId,
            WindowMenuOnMac = MenuLocationIndex == 1,
            TimelineDragOffsetTooltipEnabled = TimelineDragOffsetTooltipEnabled,
            TimelineDragTimestampTooltipEnabled = TimelineDragTimestampTooltipEnabled,
            TimelineDragTimestampTooltipOnClick = timelineDragTimestampTooltipOnClick
        };
        preferences.Validate();
        Changed?.Invoke(this,
            new(preferences.Theme, preferences.Language, preferences.WindowMenuOnMac,
                preferences.TimelineDragOffsetTooltipEnabled, preferences.TimelineDragTimestampTooltipEnabled,
                preferences.TimelineDragTimestampTooltipOnClick, ShowAudioOnSeparateTracks));
    }
}

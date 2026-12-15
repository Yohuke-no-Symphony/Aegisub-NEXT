using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Updates;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Updates;

/// <summary>Display personal update preferences and publish user modifications. No network checks are performed.</summary>
public sealed class UpdateSettingsViewModel : ObservableObject
{
    private readonly UpdateChannelChoice[] channels =
    [
        new(UpdateChannel.STABLE), new(UpdateChannel.INCLUDE_PRERELEASE)
    ];

    private bool autoCheckUpdates;
    private UpdateChannel selectedChannel;
    private bool updating;

    /// <summary>Automated check switches and publishing channel options are configured based on the preferences that have been loaded.</summary>
    public UpdateSettingsViewModel(WorkbenchPreferences preferences)
    {
        UpdatePreferences(preferences);
    }

    public event EventHandler<UpdateSettingsChangedEventArgs>? Changed;
    public IReadOnlyList<UpdateChannelChoice> Channels => channels;
    public string CurrentVersion { get; } = ApplicationVersion.Current;

    public bool AutoCheckUpdates
    {
        get => autoCheckUpdates;
        set
        {
            if (SetProperty(ref autoCheckUpdates, value))
            {
                NotifyChanged();
            }
        }
    }

    public UpdateChannelChoice? SelectedChannel
    {
        get => channels.FirstOrDefault(choice => choice.Channel == selectedChannel);
        set
        {
            if (value is null || !Enum.IsDefined(value.Channel) || value.Channel == selectedChannel)
            {
                return;
            }

            selectedChannel = value.Channel;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    /// <summary>Backfill shared preferences while maintaining the channel-specific options, without triggering any save operations.</summary>
    public void UpdatePreferences(WorkbenchPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        updating = true;
        try
        {
            autoCheckUpdates = value.AutoCheckUpdates;
            selectedChannel = value.UpdateChannel;
            OnPropertyChanged(nameof(AutoCheckUpdates));
            RefreshLanguage();
        }
        finally
        {
            updating = false;
        }
    }

    /// <summary>The text for the update channels has been updated. The selected channels remain unchanged, and any modifications made by users will not be reflected in the display.</summary>
    public void RefreshLanguage()
    {
        var previousUpdating = updating;
        var previousChannel = selectedChannel;
        updating = true;
        try
        {
            channels[0].UpdateLabel(Localization.Get("Settings.UpdateChannelStable"));
            channels[1].UpdateLabel(Localization.Get("Settings.UpdateChannelIncludePrerelease"));
            OnPropertyChanged(nameof(Channels));
            selectedChannel = previousChannel;
            OnPropertyChanged(nameof(SelectedChannel));
        }
        finally
        {
            updating = previousUpdating;
        }
    }

    private void NotifyChanged()
    {
        if (!updating)
        {
            Changed?.Invoke(this, new(autoCheckUpdates, selectedChannel));
        }
    }
}

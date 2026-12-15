using System.Globalization;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Tasks;

/// <summary>The task is set to draft mode. The invalid original text will be retained, and only the valid upper limit will be committed.</summary>
public sealed class TaskSettingsViewModel : ObservableObject
{
    private int maximumConcurrentTasks;
    private string maximumConcurrentTasksText;
    private bool invalidMaximumConcurrentTasks;

    /// <summary>Use the configured settings to initialize tasks.</summary>
    public TaskSettingsViewModel(WorkbenchPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.Validate();
        maximumConcurrentTasks = preferences.MaximumConcurrentTasks;
        maximumConcurrentTasksText = Format(maximumConcurrentTasks);
    }

    public event EventHandler<TaskSettingsChangedEventArgs>? Changed;
    public int MaximumConcurrentTasks => maximumConcurrentTasks;
    public string? Error => invalidMaximumConcurrentTasks ? Localization.Get("Settings.MaximumConcurrentTasksInvalid") : null;

    public string MaximumConcurrentTasksText
    {
        get => maximumConcurrentTasksText;
        set => SetProperty(ref maximumConcurrentTasksText, value);
    }

    /// <summary>Please ensure that the input value is an integer between 1 and 32. Invalid inputs will result in the original text being retained, with no changes made to the operating settings.</summary>
    public bool CommitMaximumConcurrentTasks()
    {
        if (!int.TryParse(MaximumConcurrentTasksText, NumberStyles.Integer, CultureInfo.CurrentCulture,
                out var maximum) || maximum is < 1 or > 32)
        {
            invalidMaximumConcurrentTasks = true;
            OnPropertyChanged(nameof(Error));
            return false;
        }

        var changed = maximum != maximumConcurrentTasks;
        maximumConcurrentTasks = maximum;
        OnPropertyChanged(nameof(MaximumConcurrentTasks));
        RestoreMaximumConcurrentTasks();
        if (changed)
        {
            Changed?.Invoke(this, new(maximum));
        }

        return true;
    }

    /// <summary>Resumes the maximum number of concurrent processes that have been confirmed for this field.</summary>
    public void RestoreMaximumConcurrentTasks()
    {
        MaximumConcurrentTasksText = Format(maximumConcurrentTasks);
        invalidMaximumConcurrentTasks = false;
        OnPropertyChanged(nameof(Error));
    }

    /// <summary>Synchronize persistence preferences to retain the original drafts that are being input or are invalid.</summary>
    public void UpdatePreferences(WorkbenchPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        if (MaximumConcurrentTasksText == Format(maximumConcurrentTasks))
        {
            MaximumConcurrentTasksText = Format(value.MaximumConcurrentTasks);
        }

        maximumConcurrentTasks = value.MaximumConcurrentTasks;
        OnPropertyChanged(nameof(MaximumConcurrentTasks));
    }

    /// <summary>Refresh the verified language settings. Keep the original value unchanged.</summary>
    public void RefreshLanguage() => OnPropertyChanged(nameof(Error));

    private static string Format(int value) => value.ToString(CultureInfo.CurrentCulture);
}

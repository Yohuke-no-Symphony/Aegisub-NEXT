using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Serializes updates to the local Whisper compute preference.</summary>
public sealed class WhisperComputeSettingsViewModel : ObservableObject
{
    private readonly McpSpeechModelStore store;
    private WhisperComputeModeChoice selectedMode;
    private McpSpeechComputeMode savedMode;
    private string? errorDetail;
    internal Func<string, Task>? PresentSaveFailure { get; set; }

    internal WhisperComputeSettingsViewModel(McpSpeechModelStore store)
    {
        this.store = store;
        selectedMode = Modes[0];
        try
        {
            savedMode = store.ReadComputeMode();
            selectedMode = Modes.Single(choice => choice.Mode == savedMode);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetError(exception.Message);
        }
    }

    public IReadOnlyList<WhisperComputeModeChoice> Modes { get; } =
    [
        new(McpSpeechComputeMode.AUTO, "Settings.McpSpeechComputeAuto"),
        new(McpSpeechComputeMode.CPU, "Settings.McpSpeechComputeCpu"),
        new(McpSpeechComputeMode.GPU, "Settings.McpSpeechComputeGpu")
    ];

    public WhisperComputeModeChoice SelectedMode
    {
        get => selectedMode;
        set
        {
            if (value is null || value == selectedMode || !Modes.Contains(value))
            {
                return;
            }
            selectedMode = value;
            if (Completion.IsCompleted)
            {
                Completion = SaveAsync();
            }
            SetError(null);
            OnPropertyChanged();
        }
    }

    public string? Error => errorDetail is null ? null : Localization.Format("Settings.McpSpeechComputeModeFailed", errorDetail);
    public bool HasError => errorDetail is not null;
    internal Task Completion { get; private set; } = Task.CompletedTask;

    private async Task SaveAsync()
    {
        await Task.Yield();
        while (selectedMode.Mode != savedMode)
        {
            var choice = selectedMode;
            try
            {
                await store.SaveComputeModeAsync(choice.Mode, CancellationToken.None);
                savedMode = choice.Mode;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (selectedMode != choice)
                {
                    continue;
                }
                SetProperty(ref selectedMode, Modes.Single(mode => mode.Mode == savedMode), nameof(SelectedMode));
                if (PresentSaveFailure is { } present)
                {
                    await present(Localization.Format("Settings.McpSpeechComputeModeFailed", exception.Message));
                }
                else
                {
                    SetError(exception.Message);
                }
                return;
            }
        }
    }

    private void SetError(string? detail)
    {
        if (SetProperty(ref errorDetail, detail, nameof(Error)))
        {
            OnPropertyChanged(nameof(HasError));
        }
    }

    internal void RefreshLanguage()
    {
        foreach (var mode in Modes)
        {
            mode.RefreshLanguage();
        }
        OnPropertyChanged(nameof(Error));
    }
}

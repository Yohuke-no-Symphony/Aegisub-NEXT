using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Transfer;

/// <summary>It presents personal settings, preview of the exchange, and the status to be restored. It does not have any storage or projects.</summary>
public sealed class UserSettingsTransferViewModel : ObservableObject
{
    private bool isBusy;
    private bool keepWorkspaceRoot = true;
    private bool hasPreview;
    private bool hasPending;
    private bool canRequestExit;
    private string fileName = string.Empty;
    private int exportPresetCount;
    private int layoutCount;
    private int? colorTagCount;
    private int sourceVersion = UserSettingsBundleStore.CURRENT_VERSION;
    private string? statusKey;

    /// <summary>Create semantic commands that are processed by the switch coordinator.</summary>
    public UserSettingsTransferViewModel()
    {
        ExportCommand = new(() => ExportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy);
        ImportCommand = new(() => ImportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy);
        StageRestoreCommand = new(() => StageRestoreRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy && HasPreview);
        CancelPendingCommand = new(() => CancelPendingRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy && HasPending);
        RestartCommand = new(() => RestartRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy && HasPending && CanRequestExit);
    }

    internal event EventHandler? ExportRequested;
    internal event EventHandler? ImportRequested;
    internal event EventHandler? StageRestoreRequested;
    internal event EventHandler? CancelPendingRequested;
    internal event EventHandler? RestartRequested;

    public RelayCommand ExportCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand StageRestoreCommand { get; }
    public RelayCommand CancelPendingCommand { get; }
    public RelayCommand RestartCommand { get; }
    public bool HasPreview => hasPreview;
    public bool HasPending => hasPending;
    public bool CanRequestExit => canRequestExit;
    public string FileName => fileName;
    public string PreviewSummary => Localization.Format("Settings.TransferPreviewSummary", exportPresetCount, layoutCount);
    public bool HasIgnoredLegacyMaterials => HasPreview && sourceVersion < 3;
    /// <summary>Displays the number of tags that need to be imported. For older versions of packages, instructions for retaining local databases are also displayed.</summary>
    public string ColorTagSummary => colorTagCount is { } count
        ? Localization.Format("Settings.TransferColorTagSummary", count)
        : Localization.Get("Settings.TransferColorTagsPreserved");
    public string? Status => statusKey is null ? null : Localization.Get(statusKey);
    public bool HasStatus => statusKey is not null;

    public bool IsBusy
    {
        get => isBusy;
        internal set
        {
            if (SetProperty(ref isBusy, value))
            {
                RefreshCommands();
            }
        }
    }

    public bool KeepWorkspaceRoot
    {
        get => keepWorkspaceRoot;
        set => SetProperty(ref keepWorkspaceRoot, value);
    }

    internal void SetPreview(string name, int exportPresets, int layouts, int? colorTags = null,
        int version = UserSettingsBundleStore.CURRENT_VERSION)
    {
        fileName = name;
        exportPresetCount = exportPresets;
        layoutCount = layouts;
        colorTagCount = colorTags;
        sourceVersion = version;
        hasPreview = true;
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(ColorTagSummary));
        OnPropertyChanged(nameof(HasIgnoredLegacyMaterials));
        OnPropertyChanged(nameof(HasPreview));
        RefreshCommands();
    }

    internal void ClearPreview()
    {
        hasPreview = false;
        fileName = string.Empty;
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(HasIgnoredLegacyMaterials));
        RefreshCommands();
    }

    internal void UpdatePending(bool pending, bool allowExit)
    {
        hasPending = pending;
        canRequestExit = allowExit;
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(CanRequestExit));
        RefreshCommands();
    }

    internal void ShowStatus(string? key)
    {
        statusKey = key;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasStatus));
    }

    /// <summary>Refresh the language setting. Keep the file preview, import option, and pending recovery status intact.</summary>
    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(ColorTagSummary));
        OnPropertyChanged(nameof(Status));
    }

    private void RefreshCommands()
    {
        ExportCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
        StageRestoreCommand.NotifyCanExecuteChanged();
        CancelPendingCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
    }
}

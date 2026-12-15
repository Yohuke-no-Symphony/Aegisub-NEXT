using AegiNext.Application.Presets;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Export port, import preview, and local status of the effect library; storage, file selection, and tasks are managed by the coordinator.</summary>
public sealed class EffectLibraryTransferViewModel : ObservableObject, IDisposable
{
    private IReadOnlyList<EffectLibraryImportRowViewModel> rows = [];
    private bool operationBusy;
    private bool externalBusy;
    private bool updatingDecisions;
    private bool disposed;
    private string? error;
    private string? statusKey;
    private object[] statusArguments = [];

    /// <summary>Create export ports that are unrelated to the selected library pages, as well as import commands.</summary>
    public EffectLibraryTransferViewModel()
    {
        ImportCommand = new(() => ImportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy);
        ExportCommand = new(() => ExportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy);
        CommitImportCommand = new(() => CommitImportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy && HasPreview && SelectedImportCount > 0);
        ClearPreviewCommand = new(ClearPreview, () => !IsBusy && HasPreview);
    }

    internal event EventHandler? ImportRequested;
    internal event EventHandler? ExportRequested;
    internal event EventHandler? CommitImportRequested;
    internal EffectLibraryImportPlan? ImportPlan { get; private set; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand CommitImportCommand { get; }
    public RelayCommand ClearPreviewCommand { get; }
    public IReadOnlyList<EffectLibraryImportRowViewModel> Rows => rows;
    public bool HasPreview => ImportPlan is not null;
    public bool IsBusy => operationBusy || externalBusy || disposed;
    public string PreviewSummary => Localization.Format("EffectLibrary.PreviewSummary",
        Rows.Count(row => row.Row.Status == EffectLibraryImportStatus.NEW),
        Rows.Count(row => row.Row.Status == EffectLibraryImportStatus.IDENTICAL),
        Rows.Count(row => row.Row.Status == EffectLibraryImportStatus.CONFLICT));
    public int SelectedImportCount => Rows.Count(row => row.Decision != EffectLibraryImportDecision.SKIP);
    public string SelectedImportSummary => Localization.Format("EffectLibrary.SelectedImportSummary", SelectedImportCount);
    public string? Error => error is null ? null : Localization.Format("EffectLibrary.TransferFailed", error);
    public bool HasError => !string.IsNullOrWhiteSpace(error);
    public bool HasStatus => statusKey is not null;
    public string? Status => statusKey is null ? null : Localization.Format(statusKey, statusArguments);

    public bool ExternalBusy
    {
        get => externalBusy;
        internal set
        {
            if (SetProperty(ref externalBusy, value))
            {
                RefreshBusy();
            }
        }
    }

    internal void SetPreview(EffectLibraryImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        UnsubscribeRows();
        ImportPlan = plan;
        rows = plan.Rows.Select(row => new EffectLibraryImportRowViewModel(row)).ToArray();
        foreach (var row in rows)
        {
            row.DecisionChanged += OnDecisionChanged;
            row.SetBusy(IsBusy);
        }
        NotifyPreview();
    }

    internal IReadOnlyDictionary<int, EffectLibraryImportDecision> CreateDecisions()
    {
        return Rows.ToDictionary(row => row.Row.Index, row => row.Decision);
    }

    internal void SetOperationBusy(bool value)
    {
        if (operationBusy != value)
        {
            operationBusy = value;
            RefreshBusy();
        }
    }

    internal void ShowError(string? message)
    {
        if (SetProperty(ref error, message, nameof(Error)))
        {
            OnPropertyChanged(nameof(HasError));
        }
    }

    internal void ShowStatus(string? key, params object[] arguments)
    {
        statusKey = key;
        statusArguments = arguments.ToArray();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasStatus));
    }

    internal void ClearPreview()
    {
        UnsubscribeRows();
        ImportPlan = null;
        rows = [];
        NotifyPreview();
    }

    /// <summary>Refresh all displayed tags, while retaining the format, plan, name, and row configuration.</summary>
    public void RefreshLanguage()
    {
        foreach (var row in Rows)
        {
            row.RefreshLanguage();
        }
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(SelectedImportSummary));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
    }

    /// <summary>Discontinued local row and command request subscriptions; this does not affect the application's access to the shared repository.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        UnsubscribeRows();
        ImportRequested = null;
        ExportRequested = null;
        CommitImportRequested = null;
        RefreshBusy();
    }

    private void OnDecisionChanged(object? sender, EventArgs e)
    {
        if (!updatingDecisions && sender is EffectLibraryImportRowViewModel changed &&
            changed.Decision != EffectLibraryImportDecision.SKIP && changed.Row.ConflictGroupId is { } group)
        {
            updatingDecisions = true;
            try
            {
                foreach (var row in Rows.Where(row => !ReferenceEquals(row, changed) && row.Row.ConflictGroupId == group))
                {
                    row.Decision = EffectLibraryImportDecision.SKIP;
                }
            }
            finally
            {
                updatingDecisions = false;
            }
        }
        OnPropertyChanged(nameof(SelectedImportCount));
        OnPropertyChanged(nameof(SelectedImportSummary));
        CommitImportCommand.NotifyCanExecuteChanged();
    }

    private void UnsubscribeRows()
    {
        foreach (var row in Rows)
        {
            row.DecisionChanged -= OnDecisionChanged;
        }
    }

    private void NotifyPreview()
    {
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(PreviewSummary));
        OnPropertyChanged(nameof(SelectedImportCount));
        OnPropertyChanged(nameof(SelectedImportSummary));
        RefreshCommands();
    }

    private void RefreshBusy()
    {
        OnPropertyChanged(nameof(IsBusy));
        foreach (var row in Rows)
        {
            row.SetBusy(IsBusy);
        }
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        ImportCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        CommitImportCommand.NotifyCanExecuteChanged();
        ClearPreviewCommand.NotifyCanExecuteChanged();
    }
}

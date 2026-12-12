using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Workspace;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Koumori;

internal sealed class AutoTimingViewModel : ObservableObject, IDisposable
{
    private readonly WorkbenchSession session;
    private readonly Func<string, CancellationToken, Task> presentError;
    private KoumoriPreview? preview;
    private KoumoriPreviewRow? selectedRow;
    private bool isBusy;
    private bool disposed;
    private int selectedCount;
    private MediaTime? mediaDuration;
    private readonly HashSet<KoumoriPreviewRow> trackedRows = [];
    private AegiTaskHandle<KoumoriPreview>? analysisTask;
    private AegiTaskSnapshot? taskSnapshot;
    private double? analysisFraction;
    private bool cancelRequested;

    internal AutoTimingViewModel(WorkbenchSession session, Func<string, CancellationToken, Task> presentError)
    {
        this.session = session;
        this.presentError = presentError;
        RunCommand = new AsyncRelayCommand(RunAsync, () => CanRun);
        CancelCommand = new RelayCommand(CancelAnalysis, () => IsBusy && !IsCancelling && taskSnapshot?.CanCancel != false);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => !IsBusy && preview is not null && selectedCount > 0);
        AuditionCommand = new AsyncRelayCommand(AuditionAsync, () => !IsBusy && preview is not null && SelectedRow is not null);
        SelectAllCommand = new RelayCommand(() => SelectAll(true), () => CanEdit && selectedCount < Rows.Count);
        SelectNoneCommand = new RelayCommand(() => SelectAll(false), () => CanEdit && selectedCount > 0);
        Localization.LanguageChanged += OnLanguageChanged;
        session.KoumoriContextChanged += OnContextChanged;
        session.ViewModel.PropertyChanged += OnAvailabilityChanged;
        session.ViewModel.Preview.PropertyChanged += OnAvailabilityChanged;
        Rows.CollectionChanged += OnRowsChanged;
        RefreshDuration();
    }

    public ObservableCollection<KoumoriPreviewRow> Rows { get; } = [];
    public IAsyncRelayCommand RunCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IAsyncRelayCommand ApplyCommand { get; }
    public IAsyncRelayCommand AuditionCommand { get; }
    public IRelayCommand SelectAllCommand { get; }
    public IRelayCommand SelectNoneCommand { get; }
    public IRelayCommand AnalysisCommand => IsBusy ? CancelCommand : RunCommand;
    public bool IsCancelling => IsBusy && (cancelRequested || taskSnapshot?.State == AegiTaskState.Cancelling);
    public string? AnalysisStage => taskSnapshot?.Progress.Stage;
    public double? AnalysisFraction => analysisFraction;
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                OnPropertyChanged(nameof(CanEdit));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(AnalysisCommand));
                OnPropertyChanged(nameof(IsCancelling));
                RefreshCommands();
            }
        }
    }
    private bool CanRun => !IsBusy && session.CanAnalyzeKoumori && !session.IsProjectBusy;
    public bool CanEdit => !IsBusy;
    public string DurationText => mediaDuration is { } duration ? WorkbenchSession.FormatTime(duration) : string.Empty;
    public bool HasNoResults => Rows.Count == 0;
    public bool ShowEmptyState => HasNoResults && !IsBusy;
    public string EmptyText => Localization.Get(session.CanAnalyzeKoumori ? "SpeechAnalysis.EmptyTiming" : "Koumori.Unavailable");
    public string SelectionSummary => Localization.Format("SpeechAnalysis.SelectedIntervals", selectedCount);
    public KoumoriPreviewRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (SetProperty(ref selectedRow, value))
            {
                AuditionCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CreateOperationLifetime(cancellationToken);
        Exception? failure = null;
        cancelRequested = false;
        analysisFraction = null;
        IsBusy = true;
        preview = null;
        ResetRows();
        try
        {
            var value = await session.AnalyzeKoumoriAsync(lifetime.Token, progress: null, observeTask: ObserveAnalysisTask);
            if (disposed || !session.IsKoumoriPreviewContextCurrent(value))
            {
                return;
            }
            preview = value;
            foreach (var segment in value.Result.Segments)
            {
                var start = segment.StartTime < MediaTime.Zero ? MediaTime.Zero : segment.StartTime;
                var end = segment.EndTime > value.Duration ? value.Duration : segment.EndTime;
                if (end > start)
                {
                    Rows.Add(new(start, end, segment.Score));
                }
            }
            RefreshSelection();
            SelectedRow = Rows.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            StopObservingTask();
            if (!disposed)
            {
                IsBusy = false;
                taskSnapshot = null;
                analysisFraction = null;
                OnPropertyChanged(nameof(AnalysisStage));
                OnPropertyChanged(nameof(AnalysisFraction));
            }
        }

        if (failure is not null)
        {
            await ReportFailureAsync(failure, lifetime.Token);
        }
    }

    private void ObserveAnalysisTask(AegiTaskHandle<KoumoriPreview> handle)
    {
        analysisTask = handle;
        session.ApplicationContext.Tasks.Changed += OnAnalysisTaskChanged;
        RefreshAnalysisProgress();
    }

    private void StopObservingTask()
    {
        session.ApplicationContext.Tasks.Changed -= OnAnalysisTaskChanged;
        analysisTask = null;
    }

    private void OnAnalysisTaskChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshAnalysisProgress();
        }
        else
        {
            Dispatcher.UIThread.Post(RefreshAnalysisProgress);
        }
    }

    private void RefreshAnalysisProgress()
    {
        var current = analysisTask?.Snapshot;
        if (disposed || current is null || ReferenceEquals(taskSnapshot, current))
        {
            return;
        }

        taskSnapshot = current;
        if (current.Progress.Fraction is { } measured && double.IsFinite(measured))
        {
            analysisFraction = Math.Max(analysisFraction ?? 0, measured);
        }
        OnPropertyChanged(nameof(AnalysisStage));
        OnPropertyChanged(nameof(AnalysisFraction));
        OnPropertyChanged(nameof(IsCancelling));
        CancelCommand.NotifyCanExecuteChanged();
    }

    private void CancelAnalysis()
    {
        if (CancelCommand.CanExecute(null))
        {
            cancelRequested = true;
            OnPropertyChanged(nameof(IsCancelling));
            CancelCommand.NotifyCanExecuteChanged();
            RunCommand.Cancel();
        }
    }

    private async Task ApplyAsync(CancellationToken cancellationToken)
    {
        if (preview is not { } value)
        {
            return;
        }
        using var lifetime = CreateOperationLifetime(cancellationToken);
        var intervals = new List<MediaTimeRange>();
        foreach (var row in Rows.Where(row => row.IsSelected))
        {
            if (!row.TryRead(value.Duration, out var start, out var end))
            {
                await presentError(Localization.Get("Koumori.InvalidInterval"), lifetime.Token);
                return;
            }
            intervals.Add(new(start, end));
        }
        if (intervals.Count == 0)
        {
            await presentError(Localization.Get("Koumori.SelectRows"), lifetime.Token);
            return;
        }

        try
        {
            session.ApplyKoumoriPreview(value, intervals);
            preview = null;
            RefreshCommands();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            await ReportFailureAsync(error, lifetime.Token);
        }
    }

    private async Task AuditionAsync(CancellationToken cancellationToken)
    {
        if (preview is not { } value || SelectedRow is not { } row)
        {
            return;
        }
        using var lifetime = CreateOperationLifetime(cancellationToken);
        if (!row.TryRead(value.Duration, out var start, out var end))
        {
            await presentError(Localization.Get("Koumori.InvalidInterval"), lifetime.Token);
            return;
        }
        try
        {
            await session.AuditionKoumoriAsync(value, new(start, end), lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            await ReportFailureAsync(error, lifetime.Token);
        }
    }

    private CancellationTokenSource CreateOperationLifetime(CancellationToken cancellationToken) =>
        CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.ProjectOperationsToken, session.KoumoriContextToken);

    private async Task ReportFailureAsync(Exception error, CancellationToken cancellationToken)
    {
        if (!disposed && !cancellationToken.IsCancellationRequested)
        {
            session.LogError("Koumori", error);
            await presentError(error.Message, cancellationToken);
        }
    }

    private void SelectAll(bool selected)
    {
        foreach (var row in Rows)
        {
            row.IsSelected = selected;
        }
        RefreshSelection();
    }

    private void ResetRows()
    {
        SelectedRow = null;
        Rows.Clear();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var row in trackedRows)
            {
                row.PropertyChanged -= OnRowChanged;
            }
            trackedRows.Clear();
            selectedCount = 0;
        }
        else
        {
            if (e.OldItems is not null)
            {
                foreach (KoumoriPreviewRow row in e.OldItems)
                {
                    row.PropertyChanged -= OnRowChanged;
                    trackedRows.Remove(row);
                    selectedCount -= row.IsSelected ? 1 : 0;
                }
            }
            if (e.NewItems is not null)
            {
                foreach (KoumoriPreviewRow row in e.NewItems)
                {
                    row.PropertyChanged += OnRowChanged;
                    trackedRows.Add(row);
                    selectedCount += row.IsSelected ? 1 : 0;
                }
            }
        }
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ShowEmptyState));
        RefreshSelection();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KoumoriPreviewRow.IsSelected) && sender is KoumoriPreviewRow row)
        {
            selectedCount += row.IsSelected ? 1 : -1;
            RefreshSelection();
        }
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectionSummary));
        ApplyCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();
        SelectNoneCommand.NotifyCanExecuteChanged();
    }

    private void OnContextChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnContextChanged(sender, e));
            return;
        }
        if (disposed)
        {
            return;
        }

        preview = null;
        ApplyCommand.Cancel();
        AuditionCommand.Cancel();
        ResetRows();
        RefreshCommands();
        OnPropertyChanged(nameof(EmptyText));
    }

    private void OnAvailabilityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(session.ViewModel.IsBusy) or nameof(session.ViewModel.Preview.CanSeek))
        {
            RefreshCommands();
            OnPropertyChanged(nameof(EmptyText));
        }
        if (e.PropertyName == nameof(session.ViewModel.Preview.Time))
        {
            RefreshDuration();
        }
    }

    private void RefreshDuration()
    {
        var duration = session.ViewModel.Preview.Time.Duration;
        if (duration != mediaDuration)
        {
            mediaDuration = duration;
            OnPropertyChanged(nameof(DurationText));
        }
    }

    private void RefreshCommands()
    {
        RunCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        AuditionCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();
        SelectNoneCommand.NotifyCanExecuteChanged();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(SelectionSummary));
    }

    public void Dispose()
    {
        disposed = true;
        StopObservingTask();
        Localization.LanguageChanged -= OnLanguageChanged;
        session.KoumoriContextChanged -= OnContextChanged;
        session.ViewModel.PropertyChanged -= OnAvailabilityChanged;
        session.ViewModel.Preview.PropertyChanged -= OnAvailabilityChanged;
        ResetRows();
        Rows.CollectionChanged -= OnRowsChanged;
        RunCommand.Cancel();
        ApplyCommand.Cancel();
        AuditionCommand.Cancel();
    }
}

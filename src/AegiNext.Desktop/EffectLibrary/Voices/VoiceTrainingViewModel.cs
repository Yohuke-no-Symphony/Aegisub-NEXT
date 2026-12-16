using AegiNext.Application.Speakers;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Maintains sample selection by character and audio digest while the application owns the training job.</summary>
public sealed class VoiceTrainingViewModel : ObservableObject
{
    private readonly VoiceLibraryViewModel library;
    private readonly VoiceExtractorViewModel extractor;
    private readonly Dictionary<Guid, HashSet<string>> exclusions = [];
    private SpeakerVoiceProfile? role;
    private AegiTaskSnapshot? status;
    private Guid? previousSuccess;
    private string? startError;
    private MediaTime duration;
    private bool selectingAll;
    private bool locked;

    internal VoiceTrainingViewModel(VoiceLibraryViewModel library, VoiceExtractorViewModel extractor)
    {
        this.library = library;
        this.extractor = extractor;
        SelectAllCommand = new RelayCommand(() => Select(true), () => !IsRunning && SelectedCount < EligibleCount);
        ClearCommand = new RelayCommand(() => Select(false), () => !IsRunning && SelectedCount != 0);
        StartCommand = new RelayCommand(Start, () => Service is not null && role is not null && !IsRunning && library.CanEdit &&
            extractor.VerifiedPackage is not null && SelectedCount != 0);
        CancelCommand = new RelayCommand(() => Service!.Cancel(role!.Speaker.Id),
            () => Service is not null && role is not null && status is { IsFinished: false, CanCancel: true });
    }

    internal SpeakerVoiceTrainingService? Service { get; set; }
    public IRelayCommand SelectAllCommand { get; }
    public IRelayCommand ClearCommand { get; }
    public IRelayCommand StartCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IReadOnlyList<VoiceTrainingSample> Samples { get; private set; } = [];
    public int SelectedCount { get; private set; }
    private int EligibleCount { get; set; }
    public bool HasEligibleSamples => EligibleCount > 0;
    public string Name => role?.Speaker.Name ?? string.Empty;
    public string BaseModel => Localization.Format("EffectLibrary.VoiceTrainingBase", extractor.Name, (role?.LastModelVersion ?? 0) + 1);
    public string Summary => Localization.Format("EffectLibrary.VoiceSelectedSummary", SelectedCount, TimelineTimeText.Format(duration));
    public string FooterSummary => Localization.Format("EffectLibrary.VoiceSelectedSummary", SelectedCount,
        Localization.Format("EffectLibrary.VoiceSampleDuration", (double)duration.Numerator / duration.Denominator));
    public bool IsSingleSample => SelectedCount == 1;
    public bool HasStatus => status is not null && status.Id != previousSuccess;
    public bool IsRunning => status is { IsFinished: false };
    public bool IsIndeterminate => status?.Progress.Fraction is null;
    public double Progress => status?.Progress.Fraction ?? 0;
    public string? Error => startError ?? status?.ErrorSummary;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public string Status
    {
        get
        {
            if (status is null)
            {
                return string.Empty;
            }
            var progress = status.Progress;
            var stage = Localization.Get(status.State == AegiTaskState.Running && !string.IsNullOrEmpty(progress.Stage)
                ? progress.Stage : $"Tasks.{status.State}");
            return IsRunning && progress is { Completed: { } completed, Total: > 0 }
                ? $"{stage}  {completed:N0} / {progress.Total:N0}" : stage;
        }
    }

    internal void PrepareDialog()
    {
        previousSuccess = status is { State: AegiTaskState.Succeeded } ? status.Id : null;
        OnPropertyChanged(nameof(HasStatus));
    }

    internal void UpdateRole(SpeakerVoiceProfile? selected)
    {
        if (role?.Speaker.Id != selected?.Speaker.Id)
        {
            startError = null;
        }
        role = selected;
        status = role is null ? null : Service?.Status(role.Speaker.Id);
        if (role is null)
        {
            Samples = [];
        }
        else
        {
            var id = role.Speaker.Id;
            if (!exclusions.TryGetValue(id, out var excluded))
            {
                excluded = new(StringComparer.Ordinal);
                exclusions.Add(id, excluded);
            }
            if (IsRunning && Service?.SelectedSampleHashes(id) is { } hashes)
            {
                excluded.Clear();
                excluded.UnionWith(role.Samples.Select(item => item.Sha256).Where(hash => !hashes.Contains(hash)));
            }
            Samples = library.Samples.Select(row => new VoiceTrainingSample(row,
                !excluded.Contains(row.Clip.Sha256), OnSelectionChanged)).ToArray();
        }
        locked = false;
        EligibleCount = Samples.Count(row => row.IsEligible);
        SelectedCount = Samples.Count(row => row.IsSelected);
        duration = Samples.Where(row => row.IsSelected).Aggregate(MediaTime.Zero, (sum, row) => sum + row.Sample.Clip.Duration);
        OnPropertyChanged(nameof(Samples));
        OnPropertyChanged(nameof(HasEligibleSamples));
        RefreshLanguage();
    }

    private void OnSelectionChanged(VoiceTrainingSample row)
    {
        var excluded = exclusions[role!.Speaker.Id];
        var clip = row.Sample.Clip;
        if (row.IsSelected)
        {
            excluded.Remove(clip.Sha256);
            SelectedCount++;
            duration += clip.Duration;
        }
        else
        {
            excluded.Add(clip.Sha256);
            SelectedCount--;
            duration -= clip.Duration;
        }
        if (!selectingAll)
        {
            NotifySelection();
        }
    }

    private void Select(bool value)
    {
        selectingAll = true;
        try
        {
            foreach (var row in Samples)
            {
                row.IsSelected = value;
            }
        }
        finally
        {
            selectingAll = false;
            NotifySelection();
        }
    }

    private void Start()
    {
        startError = null;
        try
        {
            var clips = Samples.Where(item => item.IsSelected).Select(item => item.Sample.Clip).ToArray();
            Service!.Start(role!, clips, extractor.VerifiedPackage!);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            startError = error.Message;
        }
        RefreshStatus(force: true);
    }

    internal void RefreshStatus(bool force = false)
    {
        var current = role is null ? null : Service?.Status(role.Speaker.Id);
        if (force || current != status)
        {
            status = current;
            NotifyStatus();
        }
    }

    private void NotifyStatus()
    {
        if (locked != IsRunning)
        {
            locked = IsRunning;
            foreach (var sample in Samples)
            {
                sample.SetLocked(locked);
            }
        }
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsIndeterminate));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        CancelCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(FooterSummary));
        OnPropertyChanged(nameof(IsSingleSample));
        SelectAllCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(BaseModel));
        NotifySelection();
        NotifyStatus();
    }
}

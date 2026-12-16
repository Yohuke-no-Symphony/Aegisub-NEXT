using AegiNext.Application.Speakers;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Coordinates model versions, extractor availability and the training dialog for the selected character.</summary>
public sealed class VoiceModelsViewModel : ObservableObject
{
    private readonly VoiceLibraryViewModel library;
    private SpeakerVoiceProfile? role;
    private string fingerprint = string.Empty;

    internal VoiceModelsViewModel(VoiceLibraryViewModel library)
    {
        this.library = library;
        Training = new(library, Extractor);
        OpenTrainingCommand = new AsyncRelayCommand(() => OpenTraining!(), () => OpenTraining is not null &&
            role is not null && (Training.IsRunning || Training.HasError ||
                library.CanEdit && Extractor.VerifiedPackage is not null && Training.HasEligibleSamples));
        ApplyCommand = new AsyncRelayCommand<VoiceModelRow>(row => Apply!(row!), row => row is not null &&
            Apply is not null && library.CanEdit && Rows.Contains(row) && (row.IsActive || row.IsCompatible));
        RemoveCommand = new AsyncRelayCommand<VoiceModelRow>(row => Remove!(row!), row => row is not null &&
            Remove is not null && library.CanEdit && Rows.Contains(row));
        ExportCommand = new AsyncRelayCommand<VoiceModelRow>(row => library.Export!(row!.Model.SpeakerId, null, row.Model.Id),
            row => row is not null && library.CanExport && Rows.Contains(row));
        Extractor.Changed += OnExtractorChanged;
        Training.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Training.IsRunning))
            {
                OnPropertyChanged(nameof(TrainLabel));
                OpenTrainingCommand.NotifyCanExecuteChanged();
            }
        };
    }

    internal Func<Task>? OpenTraining { get; set; }
    internal Func<VoiceModelRow, Task>? Apply { get; set; }
    internal Func<VoiceModelRow, Task>? Remove { get; set; }
    internal IAsyncRelayCommand ApplyCommand { get; }
    internal IAsyncRelayCommand ExportCommand { get; }
    internal IAsyncRelayCommand RemoveCommand { get; }
    public IAsyncRelayCommand OpenTrainingCommand { get; }
    public VoiceExtractorViewModel Extractor { get; } = new();
    public VoiceTrainingViewModel Training { get; }
    public IReadOnlyList<VoiceModelRow> Rows { get; private set; } = [];
    public bool HasModels => Rows.Count != 0;
    public bool HasIncompatible => !Extractor.IsBusy && Rows.Any(row => !row.IsCompatible);
    public bool HasPausedModel => !Extractor.IsBusy && Rows.Any(row => row is { IsActive: true, IsCompatible: false });
    public string TrainLabel => Localization.Get(Training.IsRunning
        ? "EffectLibrary.VoiceViewTraining" : "EffectLibrary.VoiceTrain");

    internal void UpdateRole(SpeakerVoiceProfile? selected)
    {
        role = selected;
        fingerprint = selected is { Models.IsEmpty: false } ? SpeakerVoiceModel.Fingerprint(selected.Samples) : string.Empty;
        Training.UpdateRole(selected);
        RebuildRows();
    }

    internal IReadOnlyList<VoiceModelEvidence> BuildEvidence(SpeakerVoiceModel model)
    {
        var recordings = library.Samples.ToDictionary(row => row.Clip.Sha256, StringComparer.Ordinal);
        return model.Content.SampleHashes.Select((hash, index) => new VoiceModelEvidence(index + 1, hash,
                model.Content.PeerScores[index], recordings.GetValueOrDefault(hash)))
            .OrderBy(item => item.Score ?? double.PositiveInfinity).ThenBy(item => item.Position).ToArray();
    }

    internal void RefreshExtractor() => _ = Extractor.RefreshAsync();

    private void OnExtractorChanged()
    {
        Training.RefreshLanguage();
        RebuildRows();
    }

    internal void RefreshStatus() => Training.RefreshStatus();

    internal void RefreshLanguage()
    {
        Extractor.RefreshLanguage();
        Training.RefreshLanguage();
        RebuildRows();
    }

    private void RebuildRows()
    {
        Rows = role is null ? [] : role.Models.OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.Version)
            .Select(model => new VoiceModelRow(this, model, role.ActiveModelId == model.Id, fingerprint)).ToArray();
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasModels));
        OnPropertyChanged(nameof(HasIncompatible));
        OnPropertyChanged(nameof(HasPausedModel));
        OnPropertyChanged(nameof(TrainLabel));
        RefreshCommands();
    }

    internal void RefreshCommands()
    {
        OpenTrainingCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        Training.StartCommand.NotifyCanExecuteChanged();
    }
}

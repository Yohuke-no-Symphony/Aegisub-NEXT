using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Maintains the state of role selection and voice sample presentation. The operation is delegated through the effect library window.</summary>
public sealed class VoiceLibraryViewModel : ObservableObject
{
    private ImmutableArray<SpeakerVoiceProfile> profiles = [];
    private Guid? selectedId;
    private Guid? renamingId;
    private readonly ConditionalWeakTable<SpeakerVoiceClip, Task<ImmutableArray<float>>> waveforms = new();
    private VoiceSampleRow? playingSample;
    private bool updatingRoles;
    private string searchText = string.Empty;
    private string roleNameDraft = string.Empty;
    private string? error;
    private Exception? migrationError;
    private bool isBusy;
    private bool externalBusy;
    private int selectedTab;
    private bool canUseRange;
    private bool canUseUtterance;

    public VoiceLibraryViewModel()
    {
        Models = new(this);
        CreateCommand = new AsyncRelayCommand(async () =>
        {
            if (await PrepareToLeaveAsync() && Create is { } create)
            {
                await create();
            }
        }, () => CanEdit && Create is not null);
        StartRenameCommand = new RelayCommand(BeginRename, () => CanEdit && Rename is not null && HasSelection && !IsRenaming);
        SaveRoleNameCommand = new AsyncRelayCommand(SaveRoleNameAsync, () => CanEdit && Rename is not null &&
            IsRenaming && ValidRoleName);
        CancelRenameCommand = new RelayCommand(CancelRename, () => IsRenaming && !IsBusy);
        EditRoleColorCommand = new AsyncRelayCommand(() => EditColor!(CurrentRole!.Speaker),
            () => CanEdit && EditColor is not null && HasSelection);
        AddSampleCommand = new AsyncRelayCommand<SpeakerVoiceOriginKind>(source => Enroll!(source, CurrentRole!),
            source => CanEdit && HasSelection && CanUse(source));
        RemoveRoleCommand = new AsyncRelayCommand(() => Remove!(CurrentRole!, null), () => CanEdit && HasSelection);
        RemoveSampleCommand = new AsyncRelayCommand<VoiceSampleRow>(sample => Remove!(CurrentRole!, sample),
            sample => CanEdit && sample is not null && Samples.Contains(sample));
        AuditionCommand = new AsyncRelayCommand<VoiceSampleRow>(sample => Audition!(sample!, null),
            sample => Audition is not null && !IsBusy && sample is not null && Samples.Contains(sample),
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ExportCommand = new AsyncRelayCommand(() => Export!(CurrentRole!.Speaker.Id, null, null), () => CanExport);
        ExportSampleCommand = new AsyncRelayCommand<VoiceSampleRow>(sample => Export!(CurrentRole!.Speaker.Id, sample!.Clip.Sha256, null),
            sample => CanExport && sample is not null && Samples.Contains(sample));
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
    }

    internal Func<Task<int>>? ConfirmLeaveAsync { get; set; }
    internal Task SelectionCompletion { get; private set; } = Task.CompletedTask;
    private Task<bool>? pendingDecision;

    internal Func<Task>? Create { get; set; }
    internal Func<Guid, string, Task>? Rename { get; set; }
    internal Func<ProjectSpeaker, Task>? EditColor { get; set; }
    internal Func<SpeakerVoiceOriginKind, SpeakerVoiceProfile, Task>? Enroll { get; set; }
    internal Func<SpeakerVoiceProfile, VoiceSampleRow?, Task>? Remove { get; set; }
    internal Func<VoiceSampleRow, MediaTime?, Task>? Audition { get; set; }
    internal Func<Guid, string?, Guid?, Task>? Export { get; set; }
    internal bool CanExport => HasSelection && Export is not null && !IsBusy && !externalBusy;
    internal SpeakerVoiceProfile? CurrentRole => profiles.FirstOrDefault(role => role.Speaker.Id == selectedId);
    internal string? PlayingSample => playingSample?.Clip.Sha256;
    private bool ValidRoleName
    {
        get
        {
            if (RoleNameDraft.Trim().Length is 0 or > 128 || RoleNameDraft.Any(char.IsControl))
            {
                return false;
            }
            try
            {
                ProjectValidator.ValidateText(RoleNameDraft);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }
    }

    public IAsyncRelayCommand CreateCommand { get; }
    public IRelayCommand StartRenameCommand { get; }
    public IAsyncRelayCommand SaveRoleNameCommand { get; }
    public IRelayCommand CancelRenameCommand { get; }
    public IAsyncRelayCommand EditRoleColorCommand { get; }
    public IAsyncRelayCommand AddSampleCommand { get; }
    public IAsyncRelayCommand RemoveRoleCommand { get; }
    public IAsyncRelayCommand RemoveSampleCommand { get; }
    public IAsyncRelayCommand AuditionCommand { get; }
    public IAsyncRelayCommand ExportCommand { get; }
    public IAsyncRelayCommand ExportSampleCommand { get; }
    public VoiceModelsViewModel Models { get; }
    public bool IsSamplesTab => selectedTab == 0;
    public int SelectedTab
    {
        get => selectedTab;
        set
        {
            if (value is 0 or 1 && SetProperty(ref selectedTab, value))
            {
                OnPropertyChanged(nameof(IsSamplesTab));
                if (!IsSamplesTab)
                {
                    Models.RefreshExtractor();
                }
            }
        }
    }
    public IRelayCommand ClearSearchCommand { get; }
    public IReadOnlyList<SpeakerVoiceProfile> Roles { get; private set; } = [];
    public IReadOnlyList<VoiceSampleRow> Samples { get; private set; } = [];
    public bool CanEdit => Enroll is not null && !IsBusy && !externalBusy && migrationError is null;
    public bool IsBusy => isBusy;
    public bool HasSelection => CurrentRole is not null;
    public bool HasRoles => Roles.Count > 0;
    public bool HasSamples => Samples.Count > 0;
    public bool IsRenaming => renamingId.HasValue;
    public bool IsDirty => IsRenaming && RoleNameDraft.Trim() != CurrentRole?.Speaker.Name;
    public bool HasInvalidRoleName => IsRenaming && !ValidRoleName;
    public bool HasSearch => SearchText.Length > 0;
    public string SelectedName => CurrentRole?.Speaker.Name ?? string.Empty;
    public string SelectedColor => CurrentRole?.Speaker.Color ?? "#00000000";
    public string EmptyLabel => Localization.Get(HasSearch ? "EffectLibrary.VoiceNoMatches" : "EffectLibrary.VoiceEmpty");
    public string? Error => error ?? MigrationError;
    internal string? MigrationError => migrationError is { } failure
        ? Localization.Format("EffectLibrary.VoiceMigrationFailed", failure.Message) : null;

    public string SearchText
    {
        get => searchText;
        set
        {
            if (SetProperty(ref searchText, value ?? string.Empty))
            {
                RefreshRoles();
                OnPropertyChanged(nameof(HasSearch));
                OnPropertyChanged(nameof(EmptyLabel));
            }
        }
    }

    public string RoleNameDraft
    {
        get => roleNameDraft;
        set
        {
            if (SetProperty(ref roleNameDraft, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasInvalidRoleName));
                OnPropertyChanged(nameof(IsDirty));
                SaveRoleNameCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public SpeakerVoiceProfile? SelectedRole
    {
        get => Roles.FirstOrDefault(role => role.Speaker.Id == selectedId);
        set
        {
            if (!updatingRoles && value is not null && selectedId != value.Speaker.Id)
            {
                if (SelectionCompletion.IsCompleted)
                {
                    SelectionCompletion = SelectRoleAsync(value.Speaker.Id);
                }
                else
                {
                    OnPropertyChanged(nameof(SelectedRole));
                }
            }
        }
    }

    private async Task SelectRoleAsync(Guid next)
    {
        if (await PrepareToLeaveAsync() && profiles.Any(role => role.Speaker.Id == next))
        {
            selectedId = next;
            RefreshSelection();
        }
        else
        {
            OnPropertyChanged(nameof(SelectedRole));
        }
    }

    internal Task<bool> PrepareToLeaveAsync()
    {
        if (pendingDecision is not { IsCompleted: false })
        {
            pendingDecision = ResolveRenameAsync();
        }
        return pendingDecision;
    }

    private async Task<bool> ResolveRenameAsync()
    {
        if (!IsDirty)
        {
            if (IsRenaming)
            {
                CancelRename();
            }
            return true;
        }

        if (ConfirmLeaveAsync is null)
        {
            return false;
        }
        switch (await ConfirmLeaveAsync())
        {
            case 0 when SaveRoleNameCommand.CanExecute(null):
                await SaveRoleNameCommand.ExecuteAsync(null);
                return !IsRenaming;
            case 1:
                CancelRename();
                return true;
            default:
                return false;
        }
    }

    internal void UpdateSnapshot(ImmutableArray<SpeakerVoiceProfile> snapshot, Guid? select = null)
    {
        if (profiles == snapshot && select is null)
        {
            return;
        }
        profiles = snapshot;
        selectedId = select ?? selectedId;
        if (CurrentRole is null)
        {
            selectedId = profiles.FirstOrDefault()?.Speaker.Id;
        }
        RefreshRoles();
        if (select.HasValue && SelectedRole is null)
        {
            SearchText = string.Empty;
        }
        RefreshSelection();
    }

    internal void SetAvailability(bool busy, bool range, bool utterance, Exception? loadError)
    {
        externalBusy = busy;
        canUseRange = range;
        canUseUtterance = utterance;
        if (!ReferenceEquals(migrationError, loadError))
        {
            migrationError = loadError;
            OnPropertyChanged(nameof(Error));
        }
        RefreshCommands();
    }

    internal void SetBusy(bool value)
    {
        if (SetProperty(ref isBusy, value, nameof(IsBusy)))
        {
            RefreshCommands();
        }
    }

    internal void ShowError(string? message)
    {
        if (error != message)
        {
            error = message;
            OnPropertyChanged(nameof(Error));
        }
    }

    internal Task<ImmutableArray<float>> GetWaveformAsync(SpeakerVoiceClip clip) =>
        waveforms.GetValue(clip, static sample => Task.Run(() => SpeakerVoiceWaveform.GetPeaks(sample)));

    internal Task AuditionAtAsync(VoiceSampleRow sample, double fraction)
    {
        if (!AuditionCommand.CanExecute(sample))
        {
            return Task.CompletedTask;
        }
        var duration = sample.Clip.Duration;
        var count = duration.Numerator * SpeakerWaveFile.SAMPLE_RATE / duration.Denominator;
        var offset = Math.Clamp((long)(fraction * count), 0, count - 1);
        return Audition!(sample, new MediaTime(offset, SpeakerWaveFile.SAMPLE_RATE));
    }

    internal void SetPlaying(string? sha256)
    {
        var next = sha256 is null ? null : Samples.FirstOrDefault(sample => sample.Clip.Sha256 == sha256);
        if (ReferenceEquals(next, playingSample))
        {
            return;
        }
        var progress = sha256 == PlayingSample ? playingSample?.Progress : null;
        playingSample?.SetProgress(null);
        playingSample = next;
        playingSample?.SetProgress(progress ?? 0);
    }

    internal void SetPlaybackPosition(MediaTime position)
    {
        if (playingSample is { } sample)
        {
            var duration = sample.Clip.Duration;
            var fraction = (double)position.Numerator / position.Denominator * duration.Denominator / duration.Numerator;
            sample.SetProgress(Math.Clamp(fraction, 0, 1));
        }
    }

    internal void RefreshLanguage()
    {
        Models.RefreshLanguage();
        OnPropertyChanged(nameof(EmptyLabel));
        OnPropertyChanged(nameof(Error));
        foreach (var sample in Samples)
        {
            sample.RefreshLanguage();
        }
    }

    internal void EndRename(Guid roleId)
    {
        if (renamingId == roleId)
        {
            CancelRename();
        }
    }

    private void BeginRename()
    {
        if (CurrentRole is { } role)
        {
            renamingId = role.Speaker.Id;
            RoleNameDraft = role.Speaker.Name;
            OnPropertyChanged(nameof(IsRenaming));
            RefreshCommands();
        }
    }

    private Task SaveRoleNameAsync() => renamingId is { } roleId && ValidRoleName
        ? Rename!(roleId, RoleNameDraft.Trim())
        : Task.CompletedTask;

    private void CancelRename()
    {
        renamingId = null;
        RoleNameDraft = string.Empty;
        OnPropertyChanged(nameof(IsRenaming));
        RefreshCommands();
    }

    private bool CanUse(SpeakerVoiceOriginKind source) => source switch
    {
        SpeakerVoiceOriginKind.FILE => true,
        SpeakerVoiceOriginKind.RANGE => canUseRange,
        SpeakerVoiceOriginKind.UTTERANCE => canUseUtterance,
        _ => false
    };

    private void RefreshRoles()
    {
        updatingRoles = true;
        try
        {
            Roles = profiles.Where(role => role.Speaker.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            OnPropertyChanged(nameof(Roles));
            OnPropertyChanged(nameof(HasRoles));
            OnPropertyChanged(nameof(SelectedRole));
        }
        finally
        {
            updatingRoles = false;
        }
    }

    private void RefreshSelection()
    {
        if (renamingId is { } roleId && roleId != selectedId)
        {
            CancelRename();
        }
        var role = CurrentRole;
        Samples = role?.Samples.OrderBy(clip => clip.AddedAtUtc).ThenBy(clip => clip.Sha256, StringComparer.Ordinal)
            .Select(clip => new VoiceSampleRow(clip, this)).ToArray() ?? [];
        SetPlaying(PlayingSample);
        Models.UpdateRole(role);
        OnPropertyChanged(nameof(SelectedRole));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSamples));
        OnPropertyChanged(nameof(SelectedName));
        OnPropertyChanged(nameof(SelectedColor));
        OnPropertyChanged(nameof(Samples));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(CanEdit));
        CreateCommand.NotifyCanExecuteChanged();
        StartRenameCommand.NotifyCanExecuteChanged();
        SaveRoleNameCommand.NotifyCanExecuteChanged();
        CancelRenameCommand.NotifyCanExecuteChanged();
        EditRoleColorCommand.NotifyCanExecuteChanged();
        AddSampleCommand.NotifyCanExecuteChanged();
        RemoveRoleCommand.NotifyCanExecuteChanged();
        RemoveSampleCommand.NotifyCanExecuteChanged();
        AuditionCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        ExportSampleCommand.NotifyCanExecuteChanged();
        Models.RefreshCommands();
    }
}

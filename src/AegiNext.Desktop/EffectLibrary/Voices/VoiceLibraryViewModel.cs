using System.Collections.Immutable;
using System.ComponentModel;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>维护角色选择和声样的呈现状态，操作委托由效果库窗口连接。</summary>
public sealed class VoiceLibraryViewModel : ObservableObject
{
    private ImmutableArray<SpeakerVoiceProfile> profiles = [];
    private Guid? selectedId;
    private Guid? renamingId;
    private string? playingSample;
    private bool updatingRoles;
    private string searchText = string.Empty;
    private string roleNameDraft = string.Empty;
    private ProjectSpeaker? roleColorSource;
    private string? error;
    private Exception? migrationError;
    private bool isBusy;
    private bool externalBusy;
    private bool canUseRange;
    private bool canUseUtterance;

    public VoiceLibraryViewModel()
    {
        CreateCommand = new AsyncRelayCommand(() => Create!(), () => CanEdit && Create is not null);
        StartRenameCommand = new RelayCommand(BeginRename, () => CanEdit && Rename is not null && HasSelection && !IsRenaming);
        SaveRoleNameCommand = new AsyncRelayCommand(SaveRoleNameAsync, () => CanEdit && Rename is not null &&
            IsRenaming && ValidRoleName);
        CancelRenameCommand = new RelayCommand(CancelRename, () => IsRenaming && !IsBusy);
        SelectRoleColorCommand = new RelayCommand<string>(color => RoleColorDraft!.SetValue(ReadRoleColor(color!)),
            color => CanEdit && SetColor is not null && RoleColorDraft is not null && color is not null);
        SaveRoleColorCommand = new AsyncRelayCommand(SaveRoleColorAsync,
            () => CanEdit && SetColor is not null && RoleColorDraft?.IsDirty == true);
        CancelRoleColorCommand = new RelayCommand(ResetRoleColor, () => CanEdit && RoleColorDraft?.IsDirty == true);
        AddSampleCommand = new AsyncRelayCommand<VoiceSampleSource>(source => Enroll!(source, CurrentRole!),
            source => CanEdit && HasSelection && CanUse(source));
        RemoveRoleCommand = new AsyncRelayCommand(() => Remove!(CurrentRole!, null), () => CanEdit && HasSelection);
        RemoveSampleCommand = new AsyncRelayCommand<VoiceSampleRow>(sample => Remove!(CurrentRole!, sample),
            sample => CanEdit && sample is not null && Samples.Contains(sample));
        AuditionCommand = new AsyncRelayCommand<VoiceSampleRow>(sample => Audition!(sample!),
            sample => Audition is not null && !IsBusy && sample is not null && Samples.Contains(sample),
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ExportCommand = new AsyncRelayCommand(() => Export!(), () => Export is not null && !IsBusy && !externalBusy);
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
    }

    internal Func<Task>? Create { get; set; }
    internal Func<Guid, string, Task>? Rename { get; set; }
    internal Func<Guid, string, Task>? SetColor { get; set; }
    internal Func<VoiceSampleSource, SpeakerVoiceProfile, Task>? Enroll { get; set; }
    internal Func<SpeakerVoiceProfile, VoiceSampleRow?, Task>? Remove { get; set; }
    internal Func<VoiceSampleRow, Task>? Audition { get; set; }
    internal Func<Task>? Export { get; set; }
    internal SpeakerVoiceProfile? CurrentRole => profiles.FirstOrDefault(role => role.Speaker.Id == selectedId);
    internal string? PlayingSample => playingSample;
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
    public IRelayCommand SelectRoleColorCommand { get; }
    public IAsyncRelayCommand SaveRoleColorCommand { get; }
    public IRelayCommand CancelRoleColorCommand { get; }
    public IAsyncRelayCommand AddSampleCommand { get; }
    public IAsyncRelayCommand RemoveRoleCommand { get; }
    public IAsyncRelayCommand RemoveSampleCommand { get; }
    public IAsyncRelayCommand AuditionCommand { get; }
    public IAsyncRelayCommand ExportCommand { get; }
    public IRelayCommand ClearSearchCommand { get; }
    public IReadOnlyList<SpeakerVoiceProfile> Roles { get; private set; } = [];
    public IReadOnlyList<VoiceSampleRow> Samples { get; private set; } = [];
    public IReadOnlyList<string> RoleColors => SpeakerVoiceLibraryService.SpeakerColors;
    public ColorDraft? RoleColorDraft { get; private set; }
    public bool CanEdit => Enroll is not null && !IsBusy && !externalBusy && migrationError is null;
    public bool IsBusy => isBusy;
    public bool HasSelection => CurrentRole is not null;
    public bool HasRoles => Roles.Count > 0;
    public bool HasSamples => Samples.Count > 0;
    public bool IsRenaming => renamingId.HasValue;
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
                selectedId = value.Speaker.Id;
                RefreshSelection();
            }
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
            selectedId = OrderedRoles().FirstOrDefault()?.Speaker.Id;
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

    internal void SetPlaying(string? sha256)
    {
        playingSample = sha256;
        foreach (var sample in Samples)
        {
            sample.SetPlaying(sample.Clip.Sha256 == sha256);
        }
    }

    internal void RefreshLanguage()
    {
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

    internal void EndRoleColorEdit(Guid roleId)
    {
        if (roleColorSource?.Id == roleId && RoleColorDraft?.IsDirty == true)
        {
            ResetRoleColor();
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

    private Task SaveRoleColorAsync()
    {
        if (roleColorSource is not { } speaker || RoleColorDraft is not { IsDirty: true } draft ||
            !draft.TryCommit(out var color))
        {
            return Task.CompletedTask;
        }

        return SetColor!(speaker.Id, ColorHexCodec.Format(color, includeAlpha: false));
    }

    private void ResetRoleColor()
    {
        if (roleColorSource is { } speaker && RoleColorDraft is { } draft)
        {
            draft.Load(ReadRoleColor(speaker.Color));
        }
    }

    private void RefreshRoleColor(ProjectSpeaker? speaker)
    {
        var previous = roleColorSource;
        roleColorSource = speaker;
        if (previous?.Id != speaker?.Id)
        {
            if (RoleColorDraft is { } oldDraft)
            {
                oldDraft.PropertyChanged -= OnRoleColorDraftChanged;
            }
            RoleColorDraft = speaker is null ? null : new(ReadRoleColor(speaker.Color)) { IsAlphaEnabled = false };
            if (RoleColorDraft is { } draft)
            {
                draft.PropertyChanged += OnRoleColorDraftChanged;
            }
            OnPropertyChanged(nameof(RoleColorDraft));
        }
        else if (previous?.Color != speaker?.Color)
        {
            ResetRoleColor();
        }
    }

    private void OnRoleColorDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ColorDraft.IsDirty))
        {
            SaveRoleColorCommand.NotifyCanExecuteChanged();
            CancelRoleColorCommand.NotifyCanExecuteChanged();
        }
    }

    private static SceneColor ReadRoleColor(string color) => SceneColorConversion.FromColor(Color.Parse(color));

    private bool CanUse(VoiceSampleSource source) => source switch
    {
        VoiceSampleSource.FILE => true,
        VoiceSampleSource.RANGE => canUseRange,
        VoiceSampleSource.UTTERANCE => canUseUtterance,
        _ => false
    };

    private IOrderedEnumerable<SpeakerVoiceProfile> OrderedRoles() => profiles
        .OrderBy(role => role.Speaker.Name, StringComparer.OrdinalIgnoreCase).ThenBy(role => role.Speaker.Id);

    private void RefreshRoles()
    {
        updatingRoles = true;
        try
        {
            Roles = OrderedRoles().Where(role => role.Speaker.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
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
        RefreshRoleColor(role?.Speaker);
        Samples = role?.Samples.OrderBy(clip => clip.AddedAtUtc).ThenBy(clip => clip.Sha256, StringComparer.Ordinal)
            .Select(clip => new VoiceSampleRow(clip)).ToArray() ?? [];
        SetPlaying(playingSample);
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
        SelectRoleColorCommand.NotifyCanExecuteChanged();
        SaveRoleColorCommand.NotifyCanExecuteChanged();
        CancelRoleColorCommand.NotifyCanExecuteChanged();
        AddSampleCommand.NotifyCanExecuteChanged();
        RemoveRoleCommand.NotifyCanExecuteChanged();
        RemoveSampleCommand.NotifyCanExecuteChanged();
        AuditionCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }
}

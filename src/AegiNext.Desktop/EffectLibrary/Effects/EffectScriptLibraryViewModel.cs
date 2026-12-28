using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Effects;

/// <summary>The selection of the personal script library and the independent editing of drafts are handled by the compose module. Persistence is provided by the compose module.</summary>
public sealed partial class EffectScriptLibraryViewModel : ObservableObject
{
    private string searchText = string.Empty;
    public string SearchText
    {
        get => searchText;
        set => SetProperty(ref searchText, value ?? string.Empty);
    }

    private ImmutableArray<EffectScriptPreset> presets = [];
    private ImmutableArray<EffectScriptLibraryItem> items = [];
    private ImmutableArray<Guid> selectedIds = [];
    private readonly Dictionary<Guid, (EffectScriptPreset Original, EffectScriptPreset Pending)> drafts = new();
    private EffectScriptPreset? newDraft;
    private EffectScriptLibraryItem? selectedEffect;
    private Guid? loadedDraftId;
    private string name = string.Empty;
    private string source = string.Empty;
    private string? error;
    private string? validationStatus;
    private int diagnosticLine;
    private int diagnosticColumn = 1;
    private bool loading;
    private bool busy;
    private bool changingSelection;
    private Task<bool>? pendingSave;
    private bool unfinishedVisualDraft;

    /// <summary>The command for creating the page is handled by the compose. The actual reading and writing of the personal library is managed by the compose root.</summary>
    public EffectScriptLibraryViewModel()
    {
        InitializePreview();
        AddCommand = new(() =>
        {
            var operation = AddAsync();
            SelectionCompletion = operation;
            return operation;
        }, () => !IsBusy && !changingSelection);
        DeleteCommand = new(Delete, () => CanDelete);
        CopyToPersonalCommand = new(() =>
        {
            var operation = AddAsync(SelectedEffect!.Preset);
            SelectionCompletion = operation;
            return operation;
        }, () => SelectedEffect is { IsBuiltin: true } && HasDraft && !IsBusy && !changingSelection);
        SaveCommand = new(() =>
        {
            var operation = SaveAsync();
            SelectionCompletion = operation;
            return operation;
        }, () => CanEdit && IsDirty);
        ExportCommand = new(() => ExportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy && !changingSelection);
        ImportCommand = new(() => ImportRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy && !changingSelection);
        ValidateCommand = new(() => ValidateDraft(false), () => HasDraft && SelectedIds.Length <= 1 && !IsBusy && !changingSelection);
        UpdateEffects([]);
    }

    public event EventHandler<LibraryEffectEventArgs>? SaveRequested;
    public event EventHandler<LibraryEffectDeleteEventArgs>? DeleteRequested;
    public event EventHandler? ExportRequested;
    public event EventHandler<EffectScriptValidationFailedEventArgs>? ValidationFailed;
    public event EventHandler? ImportRequested;
    public AsyncRelayCommand AddCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public AsyncRelayCommand CopyToPersonalCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand ValidateCommand { get; }
    public ImmutableArray<EffectScriptLibraryItem> Effects => items;
    public bool IsBuiltInPage { get; private set; }
    public bool IsPersonalPage => !IsBuiltInPage;
    private bool pageChosen;

    /// <summary>Changes script source only after the current draft has been resolved.</summary>
    public async Task<bool> SelectBuiltInPageAsync(bool builtIn)
    {
        if (IsBuiltInPage == builtIn)
        {
            pageChosen = true;
            return true;
        }

        var first = items.FirstOrDefault(item => item.IsBuiltin == builtIn);
        if (!await SelectEffectsAsync(first?.Id, first is null ? [] : [first.Id]))
        {
            OnPropertyChanged(nameof(IsBuiltInPage));
            OnPropertyChanged(nameof(IsPersonalPage));
            return false;
        }
        pageChosen = true;
        ChangeSource(builtIn);
        return true;
    }

    private void ChangeSource(bool builtIn)
    {
        if (IsBuiltInPage != builtIn)
        {
            IsBuiltInPage = builtIn;
            OnPropertyChanged(nameof(IsBuiltInPage));
            OnPropertyChanged(nameof(IsPersonalPage));
        }
    }

    public ImmutableArray<Guid> SelectedIds => selectedIds;
    public EffectScriptPreset? Draft => newDraft ?? (SelectedIds.Length == 1 && selectedEffect is { } selected
        ? drafts.GetValueOrDefault(selected.Id).Pending ?? selected.Preset : null);
    public bool HasDraft => Draft is not null;
    public bool HasSelection => !SelectedIds.IsEmpty;
    public bool IsReadOnly => !HasDraft || SelectedIds.Length > 1 || newDraft is null && selectedEffect?.IsBuiltin != false;
    public bool CanEdit => HasDraft && !IsReadOnly && !IsBusy && !changingSelection;
    public bool CanDelete => !IsBusy && !changingSelection && (newDraft is not null ||
        !SelectedIds.IsEmpty && SelectedIds.All(id => items.Any(item => item.Id == id && !item.IsBuiltin)));
    public bool IsVisualMode
    {
        get;
        internal set => SetProperty(ref field, value);
    }
    public bool IsDirty => unfinishedVisualDraft || newDraft is not null || SelectedIds.Length == 1 && selectedEffect is { } selected && drafts.ContainsKey(selected.Id);
    internal Func<string, Func<string, bool>, Task<string?>>? PromptNameAsync { get; set; }
    internal Func<EffectScriptPreset, Task<bool>>? SaveDraftAsync { get; set; }
    internal Func<Task<int>>? ConfirmLeaveAsync { get; set; }
    internal Action? FinishVisualInput { get; set; }
    internal Action? ReloadVisualDraft { get; set; }
    internal Func<Task<bool>>? FlushVisualAsync { get; set; }
    internal Task SelectionCompletion { get; private set; } = Task.CompletedTask;

    public EffectScriptLibraryItem? SelectedEffect
    {
        get => selectedEffect;
        set
        {
            if (!loading)
            {
                SelectEffects(value?.Id, value is null ? [] : [value.Id]);
            }
        }
    }

    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value))
            {
                RecordDraft(false);
            }
        }
    }

    public string Source
    {
        get => source;
        set
        {
            if (SetProperty(ref source, value))
            {
                RecordDraft(true);
                if (!loading)
                {
                    RefreshPreviewInput();
                }
            }
        }
    }

    public string? Error
    {
        get => error;
        private set => SetProperty(ref error, value);
    }

    public string? ValidationStatus
    {
        get => validationStatus;
        private set => SetProperty(ref validationStatus, value);
    }

    public int DiagnosticLine
    {
        get => diagnosticLine;
        private set => SetProperty(ref diagnosticLine, value);
    }

    public int DiagnosticColumn
    {
        get => diagnosticColumn;
        private set => SetProperty(ref diagnosticColumn, value);
    }

    public bool IsBusy
    {
        get => busy;
        set
        {
            if (SetProperty(ref busy, value))
            {
                RefreshActions();
            }
        }
    }

    /// <summary>Select the list based on the stability indicator. Ignore any temporary clean-ups that occur during model refresh operations.</summary>
    public void SelectEffects(Guid? primaryId, IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (loading)
        {
            return;
        }

        var selection = ids.ToHashSet();
        var nextIds = items.Where(item => selection.Contains(item.Id)).Select(item => item.Id).ToImmutableArray();
        var nextPrimary = items.FirstOrDefault(item => item.Id == primaryId && selection.Contains(item.Id)) ??
            items.FirstOrDefault(item => nextIds.Contains(item.Id));
        if (nextIds.SequenceEqual(SelectedIds) && nextPrimary?.Id == selectedEffect?.Id)
        {
            return;
        }

        newDraft = null;
        selectedIds = nextIds;
        selectedEffect = nextPrimary;
        pageChosen = true;
        NotifySelection();
        LoadDraft();
    }

    /// <summary>First, process the unsaved drafts. Then, switch to the list and make a selection. If the cancellation or saving fails, the original selection will be retained.</summary>
    public Task<bool> SelectEffectsAsync(Guid? primaryId, IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (loading || changingSelection || IsBusy)
        {
            return Task.FromResult(false);
        }

        var selection = ids.ToImmutableArray();
        if (newDraft is null && primaryId == selectedEffect?.Id && SelectedIds.ToHashSet().SetEquals(selection))
        {
            return Task.FromResult(true);
        }

        var operation = ChangeSelectionAsync(primaryId, selection);
        SelectionCompletion = operation;
        return operation;
    }

    /// <summary>Saves valid, editable dirty drafts. Drafts are not discarded when there is no persistent callback or a commit failure occurs.</summary>
    public Task<bool> SavePendingAsync()
    {
        if (pendingSave is { IsCompleted: false })
        {
            return pendingSave;
        }

        var operation = SavePendingCoreAsync();
        pendingSave = operation;
        return operation;
    }

    /// <summary>Ask whether to save, not save at all, or cancel the operation. Only after the saving process is successful or the file is explicitly discarded can you proceed.</summary>
    public async Task<bool> PrepareToLeaveAsync()
    {
        if (IsVisualMode && FlushVisualAsync is { } flush && !await flush())
        {
            return false;
        }
        if (!IsDirty)
        {
            return true;
        }

        if (ConfirmLeaveAsync is { } confirm)
        {
            var decision = await confirm();
            if (decision == 1)
            {
                DiscardDraft();
                return true;
            }
            if (decision != 0)
            {
                return false;
            }
        }

        return await SavePendingAsync();
    }

    /// <summary>Restore the currently saved scripts, or discard any new drafts that have not yet been stored.</summary>
    public void DiscardDraft()
    {
        IsVisualMode = false;
        unfinishedVisualDraft = false;
        if (Draft is { } draft)
        {
            drafts.Remove(draft.Id);
        }
        newDraft = null;

        LoadDraft();
    }

    internal EffectScriptPreset? SaveBaseline(Guid id) =>
        drafts.TryGetValue(id, out var draft) ? draft.Original : presets.FirstOrDefault(value => value.Id == id);

    internal void RefreshFromLibrary(ImmutableArray<EffectScriptPreset> updated)
    {
        FinishVisualInput?.Invoke();
        if (IsDirty && newDraft is null && Draft is { } pending && updated.All(item => item.Id != pending.Id))
        {
            newDraft = pending;
        }
        UpdateEffects(updated);
    }

    /// <summary>The personal database that was successfully synchronized and committed. Other drafts, multiple selections, and current diagnostics are retained.</summary>
    public void UpdateEffects(IEnumerable<EffectScriptPreset> values, Guid? selectedId = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var updated = values.ToImmutableArray();
        foreach (var id in presets.Select(item => item.Id).Except(updated.Select(item => item.Id)))
        {
            if (newDraft?.Id != id)
            {
                drafts.Remove(id);
            }
        }

        presets = updated;
        foreach (var preset in presets)
        {
            if (drafts.TryGetValue(preset.Id, out var draft) && Matches(draft.Pending, preset) &&
                (!unfinishedVisualDraft || loadedDraftId != preset.Id))
            {
                drafts.Remove(preset.Id);
            }
        }

        var savedNew = newDraft is { } created ? presets.FirstOrDefault(preset => Matches(created, preset)) : null;
        if (savedNew is not null)
        {
            newDraft = null;
            selectedId = savedNew.Id;
        }

        RebuildItems(selectedId);
    }

    /// <summary>Only refresh the built-in names and prompts. Keep personal drafts, multiple selections, and diagnostics intact.</summary>
    public void RefreshLanguage()
    {
        RebuildItems(null);
        RefreshPreviewLanguage();
        if (validationStatus is not null && Error is null)
        {
            ValidationStatus = Localization.Get("Settings.ScriptValid");
        }
    }

    private async Task<bool> ChangeSelectionAsync(Guid? primaryId, ImmutableArray<Guid> ids)
    {
        changingSelection = true;
        RefreshActions();
        try
        {
            if (!await PrepareToLeaveAsync())
            {
                return false;
            }

            SelectEffects(primaryId, ids);
            return true;
        }
        finally
        {
            changingSelection = false;
            RefreshActions();
        }
    }

    private async Task<bool> SavePendingCoreAsync()
    {
        if (IsVisualMode && FlushVisualAsync is { } flush && !await flush())
        {
            return false;
        }
        if (!IsDirty || IsReadOnly)
        {
            return true;
        }

        if (!ValidateDraft(true) || SaveDraftAsync is not { } save || Draft is not { } pending)
        {
            return false;
        }

        if (drafts.TryGetValue(pending.Id, out var draft) && draft.Original != presets.FirstOrDefault(item => item.Id == pending.Id))
        {
            Error = Localization.Get("EffectDesigner.ChangedPreset");
            return false;
        }

        return await save(pending with { Name = Name.Trim(), Source = Source });
    }

    internal void SetVisualDraftIncomplete(bool incomplete)
    {
        if (unfinishedVisualDraft != incomplete)
        {
            unfinishedVisualDraft = incomplete;
            RecordDraft(false);
        }
    }

    internal bool CanShowScript()
    {
        if (!unfinishedVisualDraft)
        {
            return true;
        }

        Error = Localization.Get("EffectDesigner.FinishDraft");
        return false;
    }

    private async Task SaveAsync()
    {
        if (!CanEdit)
        {
            return;
        }

        if (SaveDraftAsync is not null)
        {
            await SavePendingAsync();
        }
        else if (ValidateDraft(true) && Draft is { } pending)
        {
            SaveRequested?.Invoke(this, new(pending with { Name = Name.Trim(), Source = Source }));
        }
    }

    private void RebuildItems(Guid? selectedId)
    {
        var wasLoading = loading;
        var hadSelection = !SelectedIds.IsEmpty;
        var initialize = items.IsEmpty;
        loading = true;
        try
        {
            var builtins = BuiltinEffectScripts.Templates.Select(EffectScriptLibraryItem.FromBuiltin);
            items = builtins.Concat(presets.Select(preset => new EffectScriptLibraryItem(preset, false))).ToImmutableArray();
            if (selectedId.HasValue)
            {
                pageChosen = true;
            }
            if (!pageChosen && !presets.IsEmpty)
            {
                selectedId = presets[0].Id;
                pageChosen = true;
            }
            selectedIds = newDraft is not null ? [] :
                selectedId is { } id && items.Any(item => item.Id == id) ? [id] :
                items.Where(item => SelectedIds.Contains(item.Id)).Select(item => item.Id).ToImmutableArray();
            if (newDraft is null && selectedIds.IsEmpty && (hadSelection || initialize))
            {
                var first = initialize ? items.FirstOrDefault() : items.FirstOrDefault(item => item.IsBuiltin == IsBuiltInPage);
                selectedIds = first is null ? [] : [first.Id];
            }

            selectedEffect = items.FirstOrDefault(item => item.Id == selectedId && selectedIds.Contains(item.Id)) ??
                items.FirstOrDefault(item => item.Id == selectedEffect?.Id && selectedIds.Contains(item.Id)) ??
                items.FirstOrDefault(item => selectedIds.Contains(item.Id));
            OnPropertyChanged(nameof(Effects));
            NotifySelection();
            LoadDraft();
        }
        finally
        {
            loading = wasLoading;
        }
    }

    private void NotifySelection()
    {
        if (selectedEffect is not null || newDraft is not null)
        {
            ChangeSource(selectedEffect?.IsBuiltin == true);
        }
        OnPropertyChanged(nameof(SelectedIds));
        OnPropertyChanged(nameof(SelectedEffect));
    }

    private void LoadDraft()
    {
        var wasLoading = loading;
        loading = true;
        var value = Draft;
        var preserveDiagnostics = loadedDraftId == value?.Id && Source == (value?.Source ?? string.Empty) &&
            Name == (value?.Name ?? string.Empty);
        if (!preserveDiagnostics)
        {
            IsVisualMode = IsVisualMode && !IsReadOnly;
            unfinishedVisualDraft = false;
        }
        Name = value?.Name ?? string.Empty;
        Source = value?.Source ?? string.Empty;
        loadedDraftId = value?.Id;
        loading = wasLoading;
        if (!preserveDiagnostics)
        {
            ClearDiagnostics();
            if (IsVisualMode)
            {
                ReloadVisualDraft?.Invoke();
            }
        }
        RefreshActions();
        RefreshPreviewInput();
    }

    private void RecordDraft(bool sourceChanged)
    {
        if (loading || IsReadOnly || Draft is not { } current)
        {
            return;
        }

        var value = current with { Name = Name, Source = Source };
        if (newDraft is not null)
        {
            newDraft = value;
        }
        else if (!unfinishedVisualDraft && presets.FirstOrDefault(item => item.Id == value.Id) == value)
        {
            drafts.Remove(value.Id);
        }
        else
        {
            drafts[value.Id] = (SaveBaseline(value.Id)!, value);
        }

        if (sourceChanged || DiagnosticLine == 0)
        {
            ClearDiagnostics();
        }
        RefreshActions();
    }

    private async Task AddAsync(EffectScriptPreset? template = null)
    {
        changingSelection = true;
        RefreshActions();
        try
        {
            var suggestedName = UniqueName(template?.Name ?? Localization.Get("Settings.NewEffect"));
            var save = SaveDraftAsync;
            var prompt = PromptNameAsync;
            var effectName = suggestedName;
            if (prompt is not null && save is not null)
            {
                var input = await prompt(suggestedName, candidate =>
                    LibraryEntryName.IsAvailable(candidate, Effects.Select(item => item.Name)));
                if (input is null || LibraryEntryName.Normalize(input) is not { } normalized)
                {
                    return;
                }
                effectName = normalized;
            }

            if (!await PrepareToLeaveAsync())
            {
                return;
            }

            var id = Guid.NewGuid();
            var scriptId = "effect-" + id.ToString("N");
            var preset = new EffectScriptPreset(id, effectName, template is not null
                ? EffectDesignScript.WithPersonalId(template.Source, id)
                : $"effect \"{scriptId}\" version 3\nshort-clip compress\nscope clip current\nsegment enter fixed 300ms\n    at 0 opacity 0 ease-out\n    at 1 opacity base\nend\nsegment stay flex 1\n    at 0 opacity base hold\n    at 1 opacity base\nend\nend\n");
            if (prompt is not null && save is not null)
            {
                await save(preset);
                return;
            }
            newDraft = preset;
            selectedEffect = null;
            selectedIds = [];
            NotifySelection();
            LoadDraft();
        }
        finally
        {
            changingSelection = false;
            RefreshActions();
        }
    }

    private void Delete()
    {
        if (!CanDelete)
        {
            return;
        }

        if (newDraft is not null)
        {
            DeleteRequested?.Invoke(this, new([], true, newDraft.Id));
        }
        else
        {
            DeleteRequested?.Invoke(this, new(SelectedIds));
        }
    }

    private string UniqueName(string proposed)
    {
        var names = items.Select(item => drafts.GetValueOrDefault(item.Id).Pending?.Name ?? item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = proposed;
        var index = 2;
        while (names.Contains(result))
        {
            result = $"{proposed} {index++}";
        }
        return result;
    }

    internal bool ValidateDraft(bool saving)
    {
        FinishVisualInput?.Invoke();
        if (!CanShowScript() || Draft is not { } current)
        {
            return false;
        }

        try
        {
            var preset = current with { Name = Name.Trim(), Source = Source };
            if (saving)
            {
                var values = presets.Where(item => item.Id != preset.Id).Append(preset).ToImmutableArray();
                EffectScriptPresetService.Validate(new EffectScriptPresetDocument { Presets = values });
            }
            else
            {
                _ = EffectScriptParser.Parse(Source);
            }

            ClearDiagnostics();
            ValidationStatus = Localization.Get("Settings.ScriptValid");
            return true;
        }
        catch (EffectScriptException failure)
        {
            Error = failure.Message;
            DiagnosticLine = failure.Line;
            DiagnosticColumn = failure.Column;
            ValidationStatus = null;
            ValidationFailed?.Invoke(this, new(failure));
            return false;
        }
        catch (InvalidDataException failure)
        {
            Error = failure.Message;
            ValidationStatus = null;
            ValidationFailed?.Invoke(this, new(failure));
            return false;
        }
    }

    private static bool Matches(EffectScriptPreset pending, EffectScriptPreset saved)
    {
        return pending.Id == saved.Id && pending.Source == saved.Source &&
            string.Equals(pending.Name.Trim(), saved.Name, StringComparison.Ordinal);
    }

    private void ClearDiagnostics()
    {
        Error = null;
        ValidationStatus = null;
        DiagnosticLine = 0;
        DiagnosticColumn = 1;
    }

    private void RefreshActions()
    {
        foreach (var property in new[] { nameof(Draft), nameof(HasDraft), nameof(HasSelection), nameof(IsReadOnly), nameof(CanEdit), nameof(CanDelete), nameof(IsDirty) })
        {
            OnPropertyChanged(property);
        }

        foreach (var command in new IRelayCommand[] { AddCommand, DeleteCommand, CopyToPersonalCommand, SaveCommand, ExportCommand, ImportCommand, ValidateCommand })
        {
            command.NotifyCanExecuteChanged();
        }
    }
}

using System.Collections.Immutable;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Manage the export options for saved personal snapshots; file selection and writing are controlled by the operation that performed the injection.</summary>
internal sealed class EffectLibraryExportDialogViewModel : ObservableObject, IDisposable, IAsyncDisposable
{
    private readonly Func<EffectLibraryExportRequest, CancellationToken, Task<bool>> exportAsync;
    private readonly CancellationTokenSource cancellation;
    private readonly IReadOnlyList<EffectLibraryExportNode> personalRoots;
    private readonly IReadOnlyList<EffectLibraryExportNode> sourceRoots;
    private readonly EffectLibraryExportNode builtinRoot;
    private readonly ImmutableArray<EffectLibraryExportNode> allNodes;
    private readonly ImmutableArray<EffectLibraryExportNode> groups;
    private EffectLibraryExportNode currentRoot;
    private string? searchBeforeReview;
    private ImmutableArray<EffectLibraryExportNode> leaves;
    private readonly EffectLibraryExportFormatChoice independent = new(EffectLibraryExportFormat.INDEPENDENT);
    private readonly EffectLibraryExportFormatChoice package = new(EffectLibraryExportFormat.PACKAGE);
    private readonly EffectLibraryExportFormatChoice source = new(EffectLibraryExportFormat.SOURCE);
    private IReadOnlyList<EffectLibraryExportFormatChoice> exportFormats;
    private EffectLibraryExportFormat selectedFormat = EffectLibraryExportFormat.PACKAGE;
    private TaskCompletionSource? operationCompletion;
    private Task? disposalCompletion;
    private string searchText = string.Empty;
    private Exception? error;
    private bool isBusy;
    private bool excludeFonts;
    private bool disposed;

    internal EffectLibraryExportDialogViewModel(EffectLibrarySnapshot snapshot,
        Func<EffectLibraryExportRequest, CancellationToken, Task<bool>> exportAsync,
        CancellationToken cancellationToken = default, VoiceExportSelection? selection = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(exportAsync);
        this.exportAsync = exportAsync;
        cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        StyleRoot = new("EffectLibrary.StyleKind", [.. snapshot.Styles.Presets.Select(preset => new EffectLibraryExportNode(preset))]);
        EffectRoot = new("EffectLibrary.EffectKind", [.. snapshot.Effects.Presets.Select(preset => new EffectLibraryExportNode(preset))]);
        var voiceRoot = new EffectLibraryExportNode("EffectLibrary.Voices",
            [.. snapshot.Voices.Select(voice => new EffectLibraryExportNode(voice))]);
        var exportPresetRoot = new EffectLibraryExportNode("EffectLibrary.ExportPresets",
            [.. snapshot.ExportPresets.Presets.Select(preset => new EffectLibraryExportNode(preset))]);
        builtinRoot = new("EffectLibrary.BuiltIn", [.. BuiltinEffectScripts.Templates.Select(template => new EffectLibraryExportNode(template))]);
        personalRoots = snapshot.Blocks.IsDefaultOrEmpty
            ? [StyleRoot, EffectRoot, voiceRoot, exportPresetRoot]
            : [StyleRoot, EffectRoot, voiceRoot, exportPresetRoot, new("EffectLibrary.BlockKind",
                [.. snapshot.Blocks.Select(block => new EffectLibraryExportNode(block))])];
        sourceRoots = [EffectRoot, builtinRoot];
        leaves = [.. personalRoots.SelectMany(root => root.Leaves)];
        allNodes = [.. personalRoots.Append(builtinRoot).SelectMany(root => root.Subtree)];
        groups = [.. allNodes.Where(node => node.IsGroup).Reverse()];
        currentRoot = FirstAvailableRoot();
        exportFormats = [package, independent, source];
        ExportSelectedCommand = new(ExportAsync, () => CanExportSelected);
        SelectAllCommand = new(SelectAll, () => CanInteract && SelectedCount < TotalCount);
        ClearSelectionCommand = new(ClearSelection, () => CanInteract && SelectedCount > 0);
        ClearSearchCommand = new(() => SearchText = string.Empty, () => CanInteract && HasSearchText);
        ReviewCommand = new(ToggleReview, () => CanInteract);
        if (selection is not null &&
            voiceRoot.Children.FirstOrDefault(node => node.Voice!.Speaker.Id == selection.VoiceId) is { } character &&
            character.Leaves.FirstOrDefault(selection.Matches) is { } target)
        {
            currentRoot = voiceRoot;
            character.IsExpanded = true;
            InitialTarget = selection.SampleSha256 is null && selection.ModelId is null ? character : target;
            foreach (var section in character.Children)
            {
                section.IsExpanded = section.Children.Any(selection.Matches);
            }
            foreach (var node in character.Leaves.Where(selection.Matches))
            {
                node.SetSelected(true);
            }
        }
        foreach (var node in allNodes)
        {
            node.SelectionRequested += OnSelectionRequested;
            node.SetEnabled(CanInteract);
        }
        foreach (var group in groups)
        {
            group.ExpansionChanged += RefreshRows;
        }
        NotifySelection(refreshRows: true);
        Localization.LanguageChanged += OnLanguageChanged;
    }

    internal event EventHandler? Exported;
    internal bool WasExported { get; private set; }
    internal Task Completion => operationCompletion?.Task ?? Task.CompletedTask;
    internal Task DisposalCompletion => disposalCompletion ?? Task.CompletedTask;
    internal Func<string, CancellationToken, Task>? PresentErrorAsync { get; set; }
    public IReadOnlyList<EffectLibraryExportNode> Roots => IsSourceFormat ? sourceRoots : personalRoots;
    internal EffectLibraryExportNode? InitialTarget { get; }
    public AvaloniaList<EffectLibraryExportNode> Rows { get; } = new();
    public bool IsReviewing => searchBeforeReview is not null;
    public bool HasRows => Rows.Count != 0;
    public string EmptyMessage => Localization.Get(IsReviewing && SelectedCount == 0 ? "EffectLibrary.ExportEmptyReview"
        : IsEmpty ? "EffectLibrary.ExportEmptyLibrary" : HasSearchText ? "EffectLibrary.ExportNoMatches"
        : "EffectLibrary.ExportEmptyCategory");
    public bool HasHiddenSelection => HiddenSelectedCount > 0;
    public string HiddenSelection => Localization.Format("EffectLibrary.ExportHiddenSelection", HiddenSelectedCount);

    public EffectLibraryExportNode? CurrentRoot
    {
        get => IsReviewing ? null : currentRoot;
        set
        {
            if (!CanInteract || value is null || value == CurrentRoot || !Roots.Contains(value))
            {
                return;
            }
            currentRoot = value;
            if (IsReviewing)
            {
                ToggleReview();
                return;
            }
            RefreshRows();
            OnPropertyChanged();
        }
    }

    public EffectLibraryExportNode StyleRoot { get; }
    public EffectLibraryExportNode EffectRoot { get; }
    public AsyncRelayCommand ExportSelectedCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand ReviewCommand { get; }
    public IReadOnlyList<EffectLibraryExportFormatChoice> ExportFormats => exportFormats;
    public int TotalCount => leaves.Length;
    public int VisibleCount { get; private set; }
    public int SelectedCount { get; private set; }
    public int HiddenSelectedCount { get; private set; }
    public bool IsEmpty => TotalCount == 0;
    public bool HasNoMatches => !IsEmpty && VisibleCount == 0;
    public bool IsBusy => isBusy;
    public bool CanInteract => !isBusy && !disposed && !cancellation.IsCancellationRequested;
    public bool CanExportSelected => CanInteract && SelectedCount > 0;
    public bool HasSearchText => searchText.Length > 0;
    public bool IsSourceFormat => selectedFormat == EffectLibraryExportFormat.SOURCE;
    public bool CanChangeFontExport => CanInteract && !IsSourceFormat &&
        leaves.Any(node => node.Style is not null && node.IsChecked == true);
    public bool HasError => error is not null;
    public string? Error => error is null ? null : Localization.Format("EffectLibrary.ExportDialogFailed", error.Message);

    public bool ExcludeFonts
    {
        get => excludeFonts;
        set
        {
            if (CanInteract)
            {
                SetProperty(ref excludeFonts, value);
            }
        }
    }

    public string SearchText
    {
        get => searchText;
        set
        {
            if (CanInteract && SetProperty(ref searchText, value ?? string.Empty))
            {
                FilterRows();
            }
        }
    }

    private EffectLibraryExportNode FirstAvailableRoot() => Roots.FirstOrDefault(root => root.Children.Count > 0) ?? Roots[0];

    private void ToggleReview()
    {
        if (!CanInteract)
        {
            return;
        }
        if (searchBeforeReview is { } previousSearch)
        {
            searchText = previousSearch;
            searchBeforeReview = null;
        }
        else
        {
            searchBeforeReview = searchText;
            searchText = string.Empty;
        }
        OnPropertyChanged(nameof(IsReviewing));
        OnPropertyChanged(nameof(SearchText));
        FilterRows(followMatches: false);
    }

    private void FilterRows(bool followMatches = true)
    {
        var query = searchText.Trim();
        foreach (var root in Roots)
        {
            root.ApplySearch(query);
        }
        if (!Roots.Contains(currentRoot))
        {
            currentRoot = FirstAvailableRoot();
        }
        else if (followMatches && !IsReviewing && query.Length > 0 && currentRoot.Children.Count == 0)
        {
            currentRoot = Roots.FirstOrDefault(root => root.Children.Count > 0) ?? currentRoot;
        }
        OnPropertyChanged(nameof(HasSearchText));
        NotifySelection(refreshRows: true);
        OnPropertyChanged(nameof(CurrentRoot));
    }

    private IEnumerable<EffectLibraryExportNode> EnumerateRows(IReadOnlyList<EffectLibraryExportNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (IsReviewing && node.VisibleSelected == 0)
            {
                continue;
            }
            if (!IsReviewing || !node.IsCharacter || !node.IsGroup)
            {
                yield return node;
            }
            if (node.IsGroup && (IsReviewing || node.IsExpanded))
            {
                foreach (var child in EnumerateRows(node.Children))
                {
                    yield return child;
                }
            }
        }
    }

    private void RefreshRows()
    {
        var next = EnumerateRows(IsReviewing ? Roots : currentRoot.Children).ToArray();
        var start = 0;
        while (start < Rows.Count && start < next.Length && Rows[start] == next[start])
        {
            start++;
        }
        var tail = 0;
        while (tail < Rows.Count - start && tail < next.Length - start && Rows[^(tail + 1)] == next[^(tail + 1)])
        {
            tail++;
        }
        if (Rows.Count > start + tail)
        {
            Rows.RemoveRange(start, Rows.Count - start - tail);
        }
        if (next.Length > start + tail)
        {
            Rows.InsertRange(start, next[start..^tail]);
        }
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    public EffectLibraryExportFormat SelectedFormat
    {
        get => selectedFormat;
        set
        {
            if (!CanInteract || selectedFormat == value)
            {
                return;
            }
            if (!ExportFormats.Any(choice => choice.Format == value))
            {
                throw new ArgumentException("This export format is incompatible with the selected assets.", nameof(value));
            }
            ChangeFormat(value);
            FilterRows();
        }
    }

    public EffectLibraryExportFormatChoice SelectedFormatChoice
    {
        get => ExportFormats.Single(choice => choice.Format == selectedFormat);
        set
        {
            if (value is not null)
            {
                SelectedFormat = value.Format;
            }
        }
    }

    private void ChangeFormat(EffectLibraryExportFormat format)
    {
        var switchingTree = IsSourceFormat != (format == EffectLibraryExportFormat.SOURCE);
        selectedFormat = format;
        if (!switchingTree)
        {
            return;
        }
        if (!IsSourceFormat)
        {
            foreach (var node in builtinRoot.AllChildren)
            {
                node.SetSelected(false);
            }
        }
        leaves = [.. Roots.SelectMany(root => root.Leaves)];
        OnPropertyChanged(nameof(Roots));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void OnSelectionRequested(EffectLibraryExportNode node, bool selected)
    {
        if (!CanInteract)
        {
            return;
        }
        if (node.IsGroup)
        {
            foreach (var child in node.Leaves.Where(child => child.MatchesSearch))
            {
                child.SetSelected(selected);
            }
        }
        else
        {
            node.SetSelected(selected);
        }
        NotifySelection();
    }

    private void SelectAll()
    {
        if (CanInteract)
        {
            foreach (var node in leaves)
            {
                node.SetSelected(true);
            }
            NotifySelection();
        }
    }

    private void ClearSelection()
    {
        if (CanInteract)
        {
            foreach (var node in leaves)
            {
                node.SetSelected(false);
            }
            NotifySelection();
        }
    }

    private void NotifySelection(bool refreshRows = false)
    {
        if (IsSourceFormat && allNodes.Any(node => !node.IsGroup && node.Effect is null && node.IsChecked == true))
        {
            SelectedFormat = EffectLibraryExportFormat.PACKAGE;
            return;
        }
        foreach (var group in groups)
        {
            group.NotifySelection();
        }
        SelectedCount = 0;
        HiddenSelectedCount = 0;
        VisibleCount = 0;
        var allowSource = true;
        foreach (var node in leaves)
        {
            if (node.MatchesSearch)
            {
                VisibleCount++;
            }
            if (node.IsChecked == true)
            {
                SelectedCount++;
                allowSource &= node.Effect is not null;
                if (!node.MatchesSearch)
                {
                    HiddenSelectedCount++;
                }
            }
        }
        if (ExportFormats.Contains(source) != allowSource)
        {
            exportFormats = allowSource ? [package, independent, source] : [package, independent];
            OnPropertyChanged(nameof(ExportFormats));
        }
        NotifyFormat();
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HiddenSelectedCount));
        OnPropertyChanged(nameof(HasHiddenSelection));
        OnPropertyChanged(nameof(HiddenSelection));
        OnPropertyChanged(nameof(VisibleCount));
        OnPropertyChanged(nameof(HasNoMatches));
        if (refreshRows || IsReviewing)
        {
            RefreshRows();
        }
        RefreshCommands();
    }

    private void NotifyFormat()
    {
        OnPropertyChanged(nameof(SelectedFormat));
        OnPropertyChanged(nameof(SelectedFormatChoice));
        OnPropertyChanged(nameof(IsSourceFormat));
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(CanExportSelected));
        OnPropertyChanged(nameof(CanChangeFontExport));
        ExportSelectedCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();
        ClearSelectionCommand.NotifyCanExecuteChanged();
        ClearSearchCommand.NotifyCanExecuteChanged();
        ReviewCommand.NotifyCanExecuteChanged();
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanInteract));
        foreach (var node in allNodes)
        {
            node.SetEnabled(CanInteract);
        }
        RefreshCommands();
    }

    private async Task ExportAsync()
    {
        if (!CanExportSelected)
        {
            return;
        }
        var request = new EffectLibraryExportRequest(
            [.. leaves.Where(node => node.Style is not null && node.IsChecked == true).Select(node => node.Style!)],
            [.. leaves.Where(node => node.Effect is not null && node.IsChecked == true).Select(node => node.Effect!)], selectedFormat,
            IncludeFonts: !ExcludeFonts)
        {
            Voices = [.. leaves.Where(node => node.Voice is not null && node.IsChecked == true).GroupBy(node => node.Voice!.Speaker.Id)
                .Select(EffectLibraryExportNode.SelectedVoice)],
            Blocks = [.. leaves.Where(node => node.Block is not null && node.IsChecked == true).Select(node => node.Block!)],
            ExportPresets = [.. leaves.Where(node => node.ExportPreset is not null && node.IsChecked == true).Select(node => node.ExportPreset!)]
        };
        var token = cancellation.Token;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operationCompletion = completed;
        SetBusy(true);
        SetError(null);
        try
        {
            var succeeded = await exportAsync(request, token);
            if (!disposed && !token.IsCancellationRequested && succeeded)
            {
                WasExported = true;
                Exported?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception failure)
        {
            if (!disposed && !token.IsCancellationRequested)
            {
                SetError(failure);
                if (PresentErrorAsync is { } presentError)
                {
                    try
                    {
                        await presentError(failure.Message, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                    }
                }
            }
        }
        finally
        {
            if (disposed)
            {
                isBusy = false;
            }
            else
            {
                SetBusy(false);
            }
            completed.TrySetResult();
        }
    }

    private void SetError(Exception? value)
    {
        error = value;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshLanguage();

    /// <summary>Update the real-time display content to keep it up-to-date with search, selection, expansion, and formatting options.</summary>
    public void RefreshLanguage()
    {
        foreach (var node in allNodes)
        {
            node.RefreshLanguage();
        }
        foreach (var format in new[] { package, independent, source })
        {
            format.RefreshLanguage();
        }
        FilterRows();
        OnPropertyChanged(nameof(Error));
    }

    /// <summary>Cancel any unfinished operations and release subscriptions to the tree structure as well as languages. Asynchronous cleanup tasks can be delayed until later.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        Localization.LanguageChanged -= OnLanguageChanged;
        foreach (var group in groups)
        {
            group.ExpansionChanged -= RefreshRows;
        }
        foreach (var node in allNodes)
        {
            node.SelectionRequested -= OnSelectionRequested;
            node.SetEnabled(false);
        }
        Exported = null;
        PresentErrorAsync = null;
        cancellation.Cancel();
        OnPropertyChanged(nameof(CanInteract));
        RefreshCommands();
        disposalCompletion = CompleteDisposalAsync();
    }

    private async Task CompleteDisposalAsync()
    {
        await Completion.ConfigureAwait(false);
        cancellation.Dispose();
    }

    /// <summary>Wait for the current export callback to complete the cleanup before canceling the source.</summary>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await DisposalCompletion.ConfigureAwait(false);
    }
}

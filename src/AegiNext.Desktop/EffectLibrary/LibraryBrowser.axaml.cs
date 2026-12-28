using System.Windows.Input;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Presets;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Export.Presets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Selection;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>Fixed search and actions around a virtualized, selectable resource list.</summary>
public sealed partial class LibraryBrowser : Grid
{
    public static readonly StyledProperty<Control?> HeaderProperty =
        AvaloniaProperty.Register<LibraryBrowser, Control?>(nameof(Header));
    public static readonly StyledProperty<string> SearchHintProperty =
        AvaloniaProperty.Register<LibraryBrowser, string>(nameof(SearchHint), string.Empty);
    public static readonly StyledProperty<string> SearchTextProperty =
        AvaloniaProperty.Register<LibraryBrowser, string>(nameof(SearchText), string.Empty, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<ICommand?> DuplicateCommandProperty =
        AvaloniaProperty.Register<LibraryBrowser, ICommand?>(nameof(DuplicateCommand));
    public static readonly StyledProperty<ICommand?> DeleteCommandProperty =
        AvaloniaProperty.Register<LibraryBrowser, ICommand?>(nameof(DeleteCommand));
    public static readonly StyledProperty<bool> CanManageProperty =
        AvaloniaProperty.Register<LibraryBrowser, bool>(nameof(CanManage), true);

    private ListBox? list;
    private readonly ContextMenu actions;
    private object? displayedSource;
    private string? displayedSearch;
    private bool displayedBuiltIns;
    private bool hiddenSelection;

    public Control? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string SearchHint { get => GetValue(SearchHintProperty); set => SetValue(SearchHintProperty, value); }
    public string SearchText { get => GetValue(SearchTextProperty); set => SetValue(SearchTextProperty, value); }
    public ICommand? DuplicateCommand { get => GetValue(DuplicateCommandProperty); set => SetValue(DuplicateCommandProperty, value); }
    public ICommand? DeleteCommand { get => GetValue(DeleteCommandProperty); set => SetValue(DeleteCommandProperty, value); }
    public bool CanManage { get => GetValue(CanManageProperty); set => SetValue(CanManageProperty, value); }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    internal event Action? SearchChanged;

    private EffectLibraryWindowViewModel? Library => (TopLevel.GetTopLevel(this) as EffectLibraryWindow)?.ViewModel;
    private bool Filtered => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Creates a resource list with a shared context menu and keyboard movement.</summary>
    public LibraryBrowser()
    {
        MoveUpCommand = new(() => Move(-1), () => CanMove(-1));
        MoveDownCommand = new(() => Move(1), () => CanMove(1));
        AvaloniaXamlLoader.Load(this);
        actions = ContextMenu!;
        ContextMenu = null;
        actions.DataContext = this;
        actions.Opening += (_, args) =>
        {
            args.Cancel = !CanManage || list is null || !list.IsEffectivelyEnabled ||
                Filtered && (list.Selection.Count == 0 || hiddenSelection);
            RefreshActions();
        };
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        InitializeDrag();
    }

    private void OnLoaded(object? sender, RoutedEventArgs args)
    {
        list = Children.OfType<ListBox>().Single();
        list.ContextMenu = actions;
        list.SelectionChanged += SelectionChanged;
        list.PropertyChanged += ListPropertyChanged;
        RefreshActions();
        RefreshEmptyState();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs args)
    {
        CancelDrag();
        if (list is not null)
        {
            actions.Close();
            list.ContextMenu = null;
            list.SelectionChanged -= SelectionChanged;
            list.PropertyChanged -= ListPropertyChanged;
            list = null;
        }
    }

    private void SelectionChanged(object? sender, SelectionChangedEventArgs args) => RefreshActions();

    private void ListPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == ItemsControl.ItemCountProperty || args.Property == ItemsControl.ItemsSourceProperty)
        {
            CancelDrag();
            RefreshEmptyState();
        }
    }

    private void RefreshEmptyState()
    {
        var empty = list?.ItemCount == 0;
        this.FindControl<TextBlock>("EmptyLabel")!.IsVisible = empty && !Filtered;
        this.FindControl<TextBlock>("NoMatchesLabel")!.IsVisible = empty && Filtered;
    }

    private void RefreshActions()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        Classes.Set("filtered", Filtered);
        Classes.Set("read-only", !CanManage);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SearchTextProperty || change.Property == CanManageProperty)
        {
            CancelDrag();
            RefreshActions();
            if (change.Property == SearchTextProperty)
            {
                SearchChanged?.Invoke();
            }
            RefreshEmptyState();
        }
        else if (change.Property == IsVisibleProperty && !IsVisible)
        {
            CancelDrag();
        }
    }

    private void ClearSearch(object? sender, RoutedEventArgs args)
    {
        SetCurrentValue(SearchTextProperty, string.Empty);
        this.FindControl<TextBox>("ResourceSearch")!.Focus();
    }

    private void ShowMenu(object? sender, RoutedEventArgs args)
    {
        if (sender is Button button && list is not null)
        {
            actions.Placement = PlacementMode.BottomEdgeAlignedRight;
            actions.PlacementTarget = button;
            actions.Open(list);
        }
    }

    internal void Synchronize<T>(ListBox target, IReadOnlyList<T> values, IReadOnlyCollection<Guid> selectedIds,
        Guid? primaryId, Func<T, string> label, bool builtIns = false) where T : class
    {
        var query = SearchText?.Trim() ?? string.Empty;
        var refresh = !Equals(displayedSource, values) || displayedSearch != query || displayedBuiltIns != builtIns;
        var selected = selectedIds.ToHashSet();
        if (!refresh && selected.SetEquals(target.Selection.SelectedItems.Select(Id)))
        {
            hiddenSelection = false;
            return;
        }

        var anchorIndex = target.Selection.AnchorIndex;
        var anchorId = anchorIndex >= 0 && anchorIndex < target.ItemCount ? Id(target.Items[anchorIndex]) : (Guid?)null;
        if (refresh)
        {
            displayedSource = values;
            displayedSearch = query;
            displayedBuiltIns = builtIns;
            target.ItemsSource = values.Where(value => (value is not EffectScriptLibraryItem effect || effect.IsBuiltin == builtIns)
                && label(value).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        using var update = target.Selection.BatchUpdate();
        target.Selection.Clear();
        var visibleSelectionCount = 0;
        var primary = -1;
        var anchor = -1;
        for (var index = 0; index < target.ItemCount; index++)
        {
            var id = Id(target.Items[index]);
            if (selected.Contains(id))
            {
                if (id == primaryId)
                {
                    primary = index;
                }
                if (id == anchorId)
                {
                    anchor = index;
                }
                visibleSelectionCount++;
                target.Selection.Select(index);
            }
        }
        hiddenSelection = selected.Count != visibleSelectionCount;
        target.Selection.AnchorIndex = anchor >= 0 ? anchor : primary;
        if (primary >= 0 && refresh)
        {
            target.ScrollIntoView(primary);
        }
    }

    private static Guid Id(object? item) => item switch
    {
        SubtitleStylePreset style => style.Id,
        EffectScriptLibraryItem effect => effect.Id,
        VideoExportPreset preset => preset.Id,
        SpeakerVoiceProfile role => role.Speaker.Id,
        _ => throw new ArgumentException("Unknown resource type.", nameof(item))
    };

    private LibraryListOrder? CaptureOrder(object? dragged = null)
    {
        if (!CanManage || Filtered || list is not { IsEffectivelyEnabled: true, ItemCount: > 1 } ||
            Library is not { GetRevision: { } revision, OrderCompletion.IsCompleted: true })
        {
            return null;
        }
        var kind = list.Items[0] switch
        {
            SubtitleStylePreset => EffectLibraryItemKind.STYLE,
            EffectScriptLibraryItem { IsBuiltin: false } => EffectLibraryItemKind.EFFECT,
            VideoExportPreset => EffectLibraryItemKind.EXPORT_PRESET,
            SpeakerVoiceProfile => EffectLibraryItemKind.VOICE,
            _ => (EffectLibraryItemKind?)null
        };
        var selection = list.Selection.SelectedItems.Select(Id).ToArray();
        if (dragged is not null && !selection.Contains(Id(dragged)))
        {
            selection = [Id(dragged)];
        }
        return kind is { } type && selection.Length > 0
            ? new(revision(), type, list.Items.Select(Id).ToArray(), selection)
            : null;
    }

    private bool CanMove(int direction)
    {
        if (list is not { ItemCount: > 1 } || !CanManage || Filtered || list.Selection.Count == 0)
        {
            return false;
        }
        return !list.Selection.IsSelected(direction < 0 ? 0 : list.ItemCount - 1);
    }

    private void Move(int direction)
    {
        if (CanMove(direction) && CaptureOrder() is { } order)
        {
            Library?.Move(order, order.AdjacentBoundary(direction));
        }
    }
}

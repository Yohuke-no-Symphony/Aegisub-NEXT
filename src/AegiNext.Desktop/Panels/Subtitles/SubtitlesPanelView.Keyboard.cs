using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Panels.Subtitles;

internal sealed partial class SubtitlesPanelView
{
    private TopLevel? keyboardRoot;
    private Action? endHeldSubtitlePreview;
    private bool advancingRow;
    private int rowNavigationRevision;
    private ProjectDocument? rowNavigationDocument;
    private SubtitleRowFocusBookmark? rowNavigationFocus;
    private bool rowNavigationFocusChanged;

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!disposed)
        {
            keyboardRoot = TopLevel.GetTopLevel(this);
            keyboardRoot?.AddHandler(GotFocusEvent, OnRowNavigationFocusChanged, RoutingStrategies.Bubble);
            if (keyboardRoot is Window window)
            {
                window.Deactivated += OnKeyboardRootDeactivated;
            }
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseKeyboardRoot();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Perform preview and continuation in the subtitle list. Newline and continuation are supported during subtitle content input.</summary>
    public bool OwnsFocusCommand(WorkbenchCommand command, IInputElement focusedElement)
    {
        return command == WorkbenchCommand.MERGE_SUBTITLE && !disposed && focusedElement is Visual visual &&
               (ReferenceEquals(visual, this) || visual.GetVisualAncestors().Contains(this)) ||
               CanExecuteFocusCommand(command, focusedElement);
    }

    /// <summary>Determine whether the subtitle operation corresponding to the current focus in the list can be executed.</summary>
    public bool CanExecuteFocusCommand(WorkbenchCommand command, IInputElement focusedElement)
    {
        if (disposed || session.IsClosing || session.IsProjectBusy || advancingRow || keyboardRoot is null ||
            list.ContextMenu?.IsOpen == true)
        {
            return false;
        }

        if (command == WorkbenchCommand.MERGE_SUBTITLE)
        {
            return focusedElement is Visual visual &&
                   (ReferenceEquals(visual, this) || visual.GetVisualAncestors().Contains(this)) &&
                   session.CanMergeVisibleSubtitleSelection;
        }

        if (IsSubtitleAuditionCommand(command))
        {
            return focusedElement is Visual focused && focused is not TextBox &&
                   !focused.GetVisualAncestors().OfType<TextBox>().Any() &&
                   (ReferenceEquals(focused, list) || focused.GetVisualAncestors().Contains(list)) &&
                   session.CanAuditionSubtitle && viewModel.SelectedRow is { } selected &&
                   selected.Id == session.SelectedCueId && viewModel.SelectedIds.Contains(selected.Id) &&
                   viewModel.VisibleRows.Any(value => value.Id == selected.Id);
        }

        if (command == WorkbenchCommand.ADVANCE_SUBTITLE_ROW && IsListSelectionFocused(focusedElement))
        {
            return session.CanAdvanceSelectedSubtitleRow && viewModel.SelectedRow is not null;
        }

        return (command is WorkbenchCommand.ADVANCE_SUBTITLE_ROW or WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK) &&
               focusedElement is TextBox { AcceptsReturn: true, IsReadOnly: false, DataContext: SubtitleRow row } box &&
               box.GetVisualAncestors().Contains(list) && viewModel.VisibleRows.Any(value => value.Id == row.Id) &&
               !box.GetVisualDescendants().OfType<TextPresenter>().Any(presenter => !string.IsNullOrEmpty(presenter.PreeditText));
    }

    /// <summary>Try listening to the main subtitle, commit it, and move on to the next subtitle. Or insert a new line at the current input position.</summary>
    public bool TryExecuteFocusCommand(WorkbenchCommand command, IInputElement focusedElement)
    {
        if (command == WorkbenchCommand.MERGE_SUBTITLE && OwnsFocusCommand(command, focusedElement))
        {
            if (CanExecuteFocusCommand(command, focusedElement))
            {
                _ = session.MergeVisibleSubtitleSelectionAsync();
            }
            return true;
        }

        if (!CanExecuteFocusCommand(command, focusedElement))
        {
            return false;
        }

        if (IsSubtitleAuditionCommand(command))
        {
            _ = session.ExecuteCommandAsync(command);
            return true;
        }

        if (IsListSelectionFocused(focusedElement) && viewModel.SelectedRow is { } selected)
        {
            _ = AdvanceRowAndFocusAsync(selected, focusedElement);
            return true;
        }

        var box = (TextBox)focusedElement;
        if (command == WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK)
        {
            box.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = "\n" });
        }
        else
        {
            _ = AdvanceRowAndFocusAsync((SubtitleRow)box.DataContext!, box);
        }
        return true;
    }

    Action? IWorkbenchHeldShortcutTarget.TryBeginHeldShortcut(WorkbenchCommand command, IInputElement focusedElement)
    {
        if (command != WorkbenchCommand.HOLD_SUBTITLE_PREVIEW || disposed || advancingRow || keyboardRoot is null ||
            list.ContextMenu?.IsOpen == true || focusedElement is not Visual focused ||
            !(ReferenceEquals(focused, list) || focused.GetVisualAncestors().Contains(list)) ||
            viewModel.SelectedRow is not { } selected || selected.Id != session.SelectedCueId ||
            !viewModel.SelectedIds.Contains(selected.Id) || !viewModel.VisibleRows.Any(row => row.Id == selected.Id) ||
            session.BeginHeldSubtitlePreview() is not { } finish)
        {
            return null;
        }

        endHeldSubtitlePreview = finish;
        return () =>
        {
            if (ReferenceEquals(endHeldSubtitlePreview, finish))
            {
                endHeldSubtitlePreview = null;
            }

            finish();
        };
    }

    private bool IsListSelectionFocused(IInputElement focusedElement) => ReferenceEquals(focusedElement, list) ||
        focusedElement is ListBoxItem item && item.GetVisualAncestors().Contains(list);

    private static bool IsSubtitleAuditionCommand(WorkbenchCommand command) =>
        command is WorkbenchCommand.AUDITION_BEFORE_SUBTITLE or WorkbenchCommand.AUDITION_AFTER_SUBTITLE or
            WorkbenchCommand.AUDITION_SUBTITLE_BEGIN or WorkbenchCommand.AUDITION_SUBTITLE_END or
            WorkbenchCommand.AUDITION_SUBTITLE;

    private void OnSubtitleKeyDown(object? sender, KeyEventArgs e)
    {
        if (disposed || e.Handled || e.Key is not (Key.Enter or Key.Escape) ||
            e.Source is not TextBox { DataContext: SubtitleRow row } box ||
            box.GetVisualDescendants().OfType<TextPresenter>().Any(presenter => !string.IsNullOrEmpty(presenter.PreeditText)))
        {
            return;
        }
        var column = Grid.GetColumn(box);
        if (column is 1 or 2 && e.KeyModifiers == KeyModifiers.None)
        {
            focusCommitRevision++;
            if (e.Key == Key.Escape)
            {
                row.RestoreTime(column == 1);
            }
            else
            {
                viewModel.RestoreInvalidTime(row, column == 1);
                viewModel.CommitRow(row);
            }
            timeTextOnFocus = box.Text;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && box.AcceptsReturn)
        {
            e.Handled = true;
        }
    }

    private async Task AdvanceRowAndFocusAsync(SubtitleRow row, IInputElement source)
    {
        if (advancingRow || keyboardRoot is not { } root)
        {
            return;
        }

        var sourceId = row.Id;
        var trackId = session.ClipIndex.GetSubtitleTrackId(row.Id);
        var revision = ++rowNavigationRevision;
        advancingRow = true;
        rowNavigationDocument = session.DocumentSnapshot;
        rowNavigationFocus = null;
        rowNavigationFocusChanged = false;
        try
        {
            var targetId = await viewModel.AdvanceRowAsync(sourceId);
            if (targetId is not { } id || id == sourceId && source is not TextBox || disposed || !this.IsAttachedToVisualTree() ||
                session.CurrentTrackId != trackId || RestoreRowNavigationFocus(id))
            {
                return;
            }

            if (revision != rowNavigationRevision || !ReferenceEquals(root, keyboardRoot) ||
                viewModel.SelectedRow?.Id != id)
            {
                return;
            }

            var focused = root.FocusManager?.GetFocusedElement();
            if (focused is not null && !ReferenceEquals(focused, source) &&
                (focused is not TextBox { AcceptsReturn: true, DataContext: SubtitleRow focusedRow } ||
                 focusedRow.Id != sourceId && focusedRow.Id != id))
            {
                return;
            }

            FocusContentInput(id);
        }
        finally
        {
            rowNavigationDocument = null;
            rowNavigationFocus = null;
            rowNavigationFocusChanged = false;
            advancingRow = false;
        }
    }

    internal bool FocusContentInput(Guid id)
    {
        if (disposed || keyboardRoot is not { } root || viewModel.SelectedRow?.Id != id ||
            viewModel.VisibleRows.FirstOrDefault(row => row.Id == id) is not { } target)
        {
            return false;
        }

        list.ScrollIntoView(target);
        root.UpdateLayout();
        return list.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(input =>
            ReferenceEquals(input.DataContext, target) && input.AcceptsReturn)?.Focus() == true;
    }

    private void OnRowNavigationFocusChanged(object? sender, FocusChangedEventArgs e)
    {
        if (!advancingRow || disposed || session.IsProjectBusy ||
            !ReferenceEquals(rowNavigationDocument, session.DocumentSnapshot) || keyboardRoot is not { } root)
        {
            return;
        }

        rowNavigationFocusChanged = true;
        rowNavigationFocus = e.Source is TextBox { DataContext: SubtitleRow row } box &&
            box.GetVisualAncestors().Contains(list)
            ? new(row.Id, Grid.GetColumn(box), root, rowNavigationRevision, box.CaretIndex, box.SelectionStart, box.SelectionEnd)
            : null;
    }

    private bool RestoreRowNavigationFocus(Guid targetId)
    {
        if (!rowNavigationFocusChanged)
        {
            return false;
        }

        if (rowNavigationFocus is not { } bookmark || keyboardRoot is not { } root ||
            !ReferenceEquals(bookmark.Root, root) || bookmark.Revision != rowNavigationRevision)
        {
            return true;
        }

        var focused = root.FocusManager.GetFocusedElement();
        if (focused is not null && (focused is not TextBox { AcceptsReturn: true, DataContext: SubtitleRow focusedRow } focusedBox ||
            focusedRow.Id != targetId || !focusedBox.GetVisualAncestors().Contains(list)))
        {
            return true;
        }

        var target = viewModel.VisibleRows.FirstOrDefault(value => value.Id == bookmark.RowId);
        if (target is not null)
        {
            list.ScrollIntoView(target);
            root.UpdateLayout();
            var input = list.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(value =>
                value.DataContext is SubtitleRow row && row.Id == bookmark.RowId && Grid.GetColumn(value) == bookmark.Column);
            if (input?.Focus() == true)
            {
                input.CaretIndex = bookmark.CaretIndex;
                input.SelectionStart = bookmark.SelectionStart;
                input.SelectionEnd = bookmark.SelectionEnd;
            }
        }

        return true;
    }

    private void OnKeyboardRootDeactivated(object? sender, EventArgs e)
    {
        rowNavigationRevision++;
    }

    private void ReleaseKeyboardRoot()
    {
        endHeldSubtitlePreview?.Invoke();
        endHeldSubtitlePreview = null;
        rowNavigationRevision++;
        if (keyboardRoot is { } root)
        {
            root.RemoveHandler(GotFocusEvent, OnRowNavigationFocusChanged);
            if (root is Window window)
            {
                window.Deactivated -= OnKeyboardRootDeactivated;
            }
            keyboardRoot = null;
        }
    }
}

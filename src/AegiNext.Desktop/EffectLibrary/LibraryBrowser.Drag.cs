using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.EffectLibrary;

public sealed partial class LibraryBrowser
{
    private const int EDGE = 30;
    private readonly DispatcherTimer scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(35) };
    private TopLevel? captureRoot;
    private IPointer? pointer;
    private Point position;
    private LibraryListOrder? drag;
    private int? boundary;
    private ScrollViewer? scroll;
    private Border? line;

    private void InitializeDrag()
    {
        line = this.FindControl<Border>("InsertionLine")!;
        scrollTimer.Tick += ScrollOnTick;
        AddHandler(PointerPressedEvent, StartDrag, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, UpdateDrag, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, FinishDrag, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => CancelDrag();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && pointer is not null)
        {
            CancelDrag();
            args.Handled = true;
        }
        else if (pointer is null && args.KeyModifiers == KeyModifiers.Alt && args.Key is Key.Up or Key.Down && list?.IsKeyboardFocusWithin == true)
        {
            Move(args.Key == Key.Up ? -1 : 1);
            args.Handled = true;
        }
    }

    private void StartDrag(object? sender, PointerPressedEventArgs args)
    {
        if (list is null || args.Source is not Visual source || pointer is not null)
        {
            return;
        }
        var ancestors = source.GetSelfAndVisualAncestors().OfType<Control>();
        if (ancestors.OfType<ListBoxItem>().FirstOrDefault() is not { } row)
        {
            return;
        }
        var properties = args.GetCurrentPoint(list).Properties;
        if (properties.IsRightButtonPressed)
        {
            actions.PlacementTarget = null;
            actions.Placement = PlacementMode.Pointer;
            if (!row.IsSelected)
            {
                list.SelectedItem = row.DataContext;
            }
            return;
        }
        if (!properties.IsLeftButtonPressed || !ancestors.Any(control => control.Classes.Contains("drag-handle")) ||
            CaptureOrder(row.DataContext) is not { } order)
        {
            return;
        }
        args.Handled = true;
        row.Focus();
        captureRoot = TopLevel.GetTopLevel(this);
        captureRoot?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        drag = order;
        pointer = args.Pointer;
        pointer.Capture(this);
        scroll = list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        position = args.GetPosition(list);
        UpdateLine();
    }

    private void UpdateDrag(object? sender, PointerEventArgs args)
    {
        if (list is null || pointer != args.Pointer)
        {
            return;
        }
        args.Handled = true;
        position = args.GetPosition(list);
        UpdateLine();
        if (pointer is not null && (position.Y < EDGE || position.Y > list.Bounds.Height - EDGE))
        {
            scrollTimer.Start();
        }
        else
        {
            scrollTimer.Stop();
        }
    }

    private void ScrollOnTick(object? sender, EventArgs args)
    {
        if (list is null || scroll is null || drag is null || drag.Revision != Library?.GetRevision?.Invoke())
        {
            CancelDrag();
            return;
        }
        var delta = position.Y < EDGE ? position.Y - EDGE : position.Y - list.Bounds.Height + EDGE;
        scroll.Offset = new(scroll.Offset.X, scroll.Offset.Y + Math.Clamp(delta, -24, 24));
        list.UpdateLayout();
        UpdateLine();
    }

    private void UpdateLine()
    {
        if (list is null || line is null || drag is null || drag.Revision != Library?.GetRevision?.Invoke() ||
            !list.IsEffectivelyEnabled)
        {
            CancelDrag();
            return;
        }
        boundary = null;
        line.IsVisible = false;
        if (position.X < 0 || position.X > list.Bounds.Width)
        {
            return;
        }
        var y = Math.Clamp(position.Y, 0, list.Bounds.Height);
        var edge = 0d;
        foreach (var row in list.GetRealizedContainers().OfType<ListBoxItem>().OrderBy(list.IndexFromContainer))
        {
            var top = row.TranslatePoint(default, list)?.Y;
            if (top is null || top + row.Bounds.Height <= 0 || top >= list.Bounds.Height)
            {
                continue;
            }
            var index = list.IndexFromContainer(row);
            if (y < top + row.Bounds.Height / 2)
            {
                boundary = index;
                edge = top.Value;
                break;
            }
            boundary = index + 1;
            edge = top.Value + row.Bounds.Height;
        }
        line.Margin = new(6, Math.Clamp(edge, 0, Math.Max(0, list.Bounds.Height - 2)), 6, 0);
        line.IsVisible = boundary.HasValue;
    }

    private void FinishDrag(object? sender, PointerReleasedEventArgs args)
    {
        if (pointer != args.Pointer || list is null)
        {
            return;
        }
        args.Handled = true;
        position = args.GetPosition(list);
        UpdateLine();
        var order = drag;
        var target = boundary;
        CancelDrag();
        if (order is not null && target.HasValue)
        {
            Library?.Move(order, target.Value);
        }
    }

    private void CancelDrag()
    {
        captureRoot?.RemoveHandler(KeyDownEvent, OnKeyDown);
        captureRoot = null;
        var captured = pointer;
        pointer = null;
        scrollTimer.Stop();
        scroll = null;
        drag = null;
        boundary = null;
        if (line is not null)
        {
            line.IsVisible = false;
        }
        if (captured?.Captured == this)
        {
            captured.Capture(null);
        }
    }
}

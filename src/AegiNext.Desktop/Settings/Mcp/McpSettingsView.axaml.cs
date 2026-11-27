using AegiNext.Desktop.Controls;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed partial class McpSettingsView : UserControl
{
    private const double KEYBOARD_RESIZE_STEP = 16;
    private readonly TextBox timingEditor;
    private ScriptLineNumberMargin? timingLineNumbers;
    private IPointer? resizePointer;
    private double resizeStartY;
    private double resizeStartHeight;

    public McpSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        timingEditor = this.FindControl<TextBox>("McpTimingRequirementsInput")!;
        this.FindControl<NumericDraftInput>("McpPortInput")!.AddHandler(KeyDownEvent, OnPortKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnTimingTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        timingLineNumbers?.Connect(null, null);
        timingLineNumbers = e.NameScope.Find<ScriptLineNumberMargin>("TimingLineNumbers");
        timingLineNumbers?.Connect(e.NameScope.Find<TextPresenter>("PART_TextPresenter"),
            e.NameScope.Find<ScrollViewer>("PART_ScrollViewer"));
    }

    private async void OnPortKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is McpSettingsViewModel model)
        {
            e.Handled = true;
            await model.CommitPortAsync();
        }
    }

    private async void OnPortLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is NumericDraftInput { IsKeyboardFocusWithin: false } && DataContext is McpSettingsViewModel model)
        {
            await model.CommitPortAsync();
        }
    }

    private void OnResizePressed(object? sender, PointerPressedEventArgs e)
    {
        if (resizePointer is not null || sender is not Border handle ||
            e.GetCurrentPoint(handle).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        resizePointer = e.Pointer;
        resizeStartY = e.GetPosition(this).Y;
        resizeStartHeight = timingEditor.Bounds.Height;
        e.Pointer.Capture(handle);
        e.Handled = true;
    }

    private void OnResizeMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer == resizePointer)
        {
            ResizeEditor(resizeStartHeight + e.GetPosition(this).Y - resizeStartY);
            e.Handled = true;
        }
    }

    private void OnResizeReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer == resizePointer && e.InitialPressMouseButton == MouseButton.Left)
        {
            ResizeEditor(resizeStartHeight + e.GetPosition(this).Y - resizeStartY);
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void OnResizeCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == resizePointer)
        {
            resizePointer = null;
        }
    }

    private void OnResizeKeyDown(object? sender, KeyEventArgs e)
    {
        if (resizePointer is null && e.Key is Key.Up or Key.Down)
        {
            var step = e.Key == Key.Up ? -KEYBOARD_RESIZE_STEP : KEYBOARD_RESIZE_STEP;
            ResizeEditor(timingEditor.Height + step);
            e.Handled = true;
        }
    }

    private void ResizeEditor(double height)
    {
        timingEditor.Height = Math.Clamp(height, timingEditor.MinHeight, timingEditor.MaxHeight);
    }
}

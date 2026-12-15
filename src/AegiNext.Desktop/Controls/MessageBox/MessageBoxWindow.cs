using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Manages the modal interface, keyboard interactions, and lifecycle of the message window.</summary>
public class MessageBoxWindow : Window, IWindowTitleBarHost
{
    private readonly HashSet<Key> pressedKeys = [];
    private MessageBoxContent? layout;
    private MessageBoxViewModel? model;
    private IWindowChrome? chrome;
    private bool closed;

    WindowTitleBar IWindowTitleBarHost.TitleBar => layout!.TitleBar;

    void IWindowTitleBarHost.ReleaseStandaloneChrome() => ReleaseChrome();

    protected override Type StyleKeyOverride => typeof(Window);

    internal void Configure(MessageBoxArgs args, MessageBoxViewModel viewModel)
    {
        layout = this.FindControl<MessageBoxContent>("MessageBoxLayout")!;
        ConfigureSize(args);
        RequestedThemeVariant = args.Owner.ActualThemeVariant;
        model = viewModel;
        model.Completed += OnCompleted;
        model.ObserveLanguage();
        DataContext = model;
        chrome = WindowChrome.Attach(this, layout.TitleBar);
        layout.TitleBar.IsVisible = chrome is not ManagedWindowChrome;
        AddHandler(KeyDownEvent, OnDialogKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnDialogKeyUp, RoutingStrategies.Tunnel, true);
        Deactivated += OnDeactivated;
    }

    internal void CloseIfOpen(MessageBoxResult? result = null)
    {
        if (!closed)
        {
            Close(result);
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (model is not null && !FocusInput())
        {
            layout!.ButtonFor(model.DefaultAction).Focus();
        }
    }

    protected virtual bool FocusInput() => false;

    protected virtual bool IsInputPopupOpen => false;

    protected virtual bool HandleInputKey(Key key) => false;

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        RemoveHandler(KeyDownEvent, OnDialogKeyDown);
        RemoveHandler(KeyUpEvent, OnDialogKeyUp);
        Deactivated -= OnDeactivated;
        pressedKeys.Clear();
        if (model is not null)
        {
            model.Completed -= OnCompleted;
            model.Dispose();
        }
        ReleaseChrome();
        base.OnClosed(e);
    }

    private void ConfigureSize(MessageBoxArgs args)
    {
        CanResize = true;
        CanMinimize = false;
        CanMaximize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var screen = args.Owner.Screens.ScreenFromWindow(args.Owner) ?? args.Owner.Screens.Primary;
        var area = screen?.WorkingArea.Size.ToSize(screen.Scaling) ?? new Size(900, 660);
        MaxWidth = Math.Max(1, area.Width - 40);
        MaxHeight = Math.Max(1, area.Height - 40);
        MinWidth = Math.Min(320, MaxWidth);
        MinHeight = Math.Min(160, MaxHeight);
        SizeToContent = SizeToContent.Manual;
        if (args.Width is { } width)
        {
            Width = ClampDimension(width, MinWidth, MaxWidth);
        }
        else
        {
            SizeToContent |= SizeToContent.Width;
        }

        if (args.Height is { } height)
        {
            Height = ClampDimension(height, MinHeight, MaxHeight);
        }
        else
        {
            SizeToContent |= SizeToContent.Height;
        }
    }

    private static double ClampDimension(double value, double minimum, double maximum)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The initial size must be finite and positive.");
        }

        return Math.Clamp(value, minimum, maximum);
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (model is null || e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Escape) ||
            IsInputPopupOpen)
        {
            return;
        }

        if (pressedKeys.Contains(e.Key) || HandleInputKey(e.Key))
        {
            pressedKeys.Add(e.Key);
            e.Handled = true;
            return;
        }

        var focused = FocusManager.GetFocusedElement() as Visual;
        var text = focused?.GetSelfAndVisualAncestors().OfType<TextBox>().FirstOrDefault();
        if (text is not null && (text.GetVisualDescendants().OfType<TextPresenter>()
            .Any(presenter => !string.IsNullOrEmpty(presenter.PreeditText)) ||
            e.Key == Key.Enter && text.AcceptsReturn && !text.IsReadOnly))
        {
            return;
        }

        var action = e.Key == Key.Enter ? model.DefaultAction : MessageBoxAction.CANCEL;
        if (e.Key == Key.Enter && focused is Button button)
        {
            if (button.CommandParameter is not MessageBoxAction buttonAction)
            {
                return;
            }

            action = buttonAction;
        }

        pressedKeys.Add(e.Key);
        e.Handled = true;
        if (model.ChooseActionCommand.CanExecute(action))
        {
            model.ChooseActionCommand.Execute(action);
        }
    }

    private void OnDialogKeyUp(object? sender, KeyEventArgs e)
    {
        if (pressedKeys.Remove(e.Key))
        {
            e.Handled = true;
        }
    }

    private void OnDeactivated(object? sender, EventArgs e) => pressedKeys.Clear();

    private void OnCompleted(MessageBoxResult result)
    {
        if (!closed)
        {
            Close(result);
        }
    }

    private void ReleaseChrome()
    {
        chrome?.Dispose();
        chrome = null;
    }
}

using System.ComponentModel;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Shortcuts;

/// <summary>Local adaptation through key input, without holding any project or global input routes.</summary>
public sealed partial class ShortcutSettingsView : UserControl, IWorkbenchLocalKeyboardTarget
{
    private readonly HashSet<Key> capturedKeys = [];
    private readonly ModifierPairTracker modifierKeys = new();
    private readonly ShortcutGestureDisplay gestureInput;
    private ShortcutSettingsViewModel? model;
    private Window? window;
    private IDisposable? platformModifierInput;

    /// <summary>First, isolate the parent context, then load and compile the binding, and finally process the local keyboard input.</summary>
    public ShortcutSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        gestureInput = this.FindControl<ShortcutGestureDisplay>("GestureInput")!;
        DataContextChanged += (_, _) => ChangeModel();
        AddHandler(KeyDownEvent, RecordShortcut, RoutingStrategies.Tunnel);
        gestureInput.AddHandler(TextInputEvent, RejectTextInput, RoutingStrategies.Tunnel);
        AttachedToVisualTree += (_, _) => AttachWindow();
        DetachedFromVisualTree += (_, _) => DetachWindow();
    }

    bool IWorkbenchLocalKeyboardTarget.OwnsLocalKey(Key key, KeyModifiers modifiers, IInputElement focusedElement)
    {
        return ReferenceEquals(focusedElement, gestureInput);
    }

    private void ChangeModel()
    {
        if (model is not null)
        {
            model.PropertyChanged -= ModelChanged;
            model.IsWaitingForKeyRelease = false;
        }

        capturedKeys.Clear();
        modifierKeys.Clear();
        model = DataContext as ShortcutSettingsViewModel;
        if (model is not null)
        {
            model.PropertyChanged += ModelChanged;
        }
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShortcutSettingsViewModel.IsRecording) && model?.IsRecording == true)
        {
            gestureInput.Focus();
        }
    }

    private void FocusGesture(object? sender, RoutedEventArgs e)
    {
        if (model?.IsRecording == true)
        {
            gestureInput.Focus();
        }
    }

    private void RecordShortcut(object? sender, KeyEventArgs e)
    {
        var physicalKey = ShortcutModifierPair.GetPhysicalKey(e);
        if (ShortcutModifierPair.GetModifier(physicalKey) != KeyModifiers.None)
        {
            if (platformModifierInput is not null)
            {
                e.Handled = model?.IsCaptureActive == true;
                return;
            }

            e.Handled = RecordModifier(physicalKey, true);
            return;
        }

        if (capturedKeys.Contains(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (model?.IsRecording != true)
        {
            return;
        }

        e.Handled = true;
        capturedKeys.Add(e.Key);
        model.IsWaitingForKeyRelease = true;
        if (e.Key == Key.Escape)
        {
            model.IsRecording = false;
            return;
        }

        try
        {
            model.CaptureGesture(ShortcutConfiguration.FormatGesture(e.Key, e.KeyModifiers));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or FormatException)
        {
            model.RejectGesture();
        }
    }

    private bool RecordModifier(PhysicalKey key, bool isDown)
    {
        if (key == PhysicalKey.None)
        {
            ResetCapture();
            return false;
        }

        if (!isDown)
        {
            if (!modifierKeys.Release(key))
            {
                return false;
            }

            UpdateWaitingForKeyRelease();
            return true;
        }

        if (modifierKeys.IsPressed(key))
        {
            return true;
        }

        if (model?.IsRecording != true)
        {
            return false;
        }

        var pair = modifierKeys.Press(key);
        UpdateWaitingForKeyRelease();
        if (pair != KeyModifiers.None)
        {
            model.CaptureGesture(ShortcutModifierPair.Format(pair));
        }

        return true;
    }

    private void ReleaseShortcut(object? sender, KeyEventArgs e)
    {
        var physicalKey = ShortcutModifierPair.GetPhysicalKey(e);
        var keyReleased = capturedKeys.Remove(e.Key);
        var modifierReleased = platformModifierInput is null &&
            ShortcutModifierPair.GetModifier(physicalKey) != KeyModifiers.None && modifierKeys.Release(physicalKey);
        if (keyReleased || modifierReleased)
        {
            e.Handled = true;
            UpdateWaitingForKeyRelease();
        }
    }

    private void UpdateWaitingForKeyRelease()
    {
        if (model is not null)
        {
            model.IsWaitingForKeyRelease = capturedKeys.Count != 0 || modifierKeys.HasPressedKeys;
        }
    }

    private static void RejectTextInput(object? sender, TextInputEventArgs e)
    {
        e.Handled = true;
    }

    private void AttachWindow()
    {
        window = TopLevel.GetTopLevel(this) as Window;
        if (window is not null)
        {
            platformModifierInput = PlatformModifierInput.Attach(window, (key, isDown) => RecordModifier(key, isDown));
            window.Deactivated += OnWindowDeactivated;
            window.AddHandler(KeyUpEvent, ReleaseShortcut, RoutingStrategies.Tunnel, true);
        }
    }

    private void DetachWindow()
    {
        platformModifierInput?.Dispose();
        platformModifierInput = null;
        if (window is not null)
        {
            window.Deactivated -= OnWindowDeactivated;
            window.RemoveHandler(KeyUpEvent, ReleaseShortcut);
            window = null;
        }

        ResetCapture();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        ResetCapture();
    }

    private void ResetCapture()
    {
        capturedKeys.Clear();
        modifierKeys.Clear();
        if (model is not null)
        {
            model.IsRecording = false;
            model.IsWaitingForKeyRelease = false;
        }
    }
}

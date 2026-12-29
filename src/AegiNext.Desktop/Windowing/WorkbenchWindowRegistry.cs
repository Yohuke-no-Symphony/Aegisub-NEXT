using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Menus;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Windowing;

internal sealed class WorkbenchWindowRegistry : IDisposable
{
    private readonly WorkbenchMenuCatalog catalog;
    private readonly Action invalidateTiming;
    private readonly Action? cancelGestures;
    private readonly WorkbenchApplicationMenu? applicationMenu;
    private readonly Dictionary<Window, WorkbenchWindowEntry> windows = [];
    private readonly Dictionary<string, Bitmap> icons = new(StringComparer.Ordinal);
    private WorkbenchPreferences preferences = new();
    private ShortcutRouter router = new(ShortcutDefaults.CreateBindings());
    private bool disposed;
    private bool focusRefreshPending;

    internal WorkbenchWindowRegistry(WorkbenchMenuCatalog catalog, Action invalidateTiming, Action? cancelGestures = null,
        bool includeApplicationMenu = true)
    {
        this.catalog = catalog;
        this.invalidateTiming = invalidateTiming;
        this.cancelGestures = cancelGestures;
        if (includeApplicationMenu && OperatingSystem.IsMacOS() && Avalonia.Application.Current is { } application)
        {
            applicationMenu = new(application, catalog, GetIcon);
        }
        catalog.Changed += OnCatalogChanged;
        Localization.LanguageChanged += OnLanguageChanged;
    }

    internal IReadOnlyCollection<Window> Windows => windows.Keys;
    internal event EventHandler? FocusCommandContextChanged;

    internal void Register(Window window, Func<string> titleProvider, WindowTitleBar? titleBar = null,
        WorkbenchWindowRole role = WorkbenchWindowRole.MAIN)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (windows.ContainsKey(window))
        {
            return;
        }

        if (!window.Classes.Contains("business-surface"))
        {
            window.Classes.Add("business-surface");
        }

        if (titleBar is null)
        {
            titleBar = new();
            var root = new DockPanel();
            DockPanel.SetDock(titleBar, Avalonia.Controls.Dock.Top);
            root.Children.Add(titleBar);
            if (window.Content is Control content)
            {
                window.Content = null;
                root.Children.Add(content);
            }

            window.Content = root;
        }

        var native = new WorkbenchNativeMenu(WorkbenchMenuCatalog.Groups, catalog.GetCommand, GetIcon);
        NativeMenu.SetMenu(window, native.Menu);
        var chrome = WindowChrome.Attach(window, titleBar);
        var entry = new WorkbenchWindowEntry(window, titleBar, chrome,
            new(catalog), native, titleProvider, [], role);
        windows.Add(window, entry);
        if (window is not SettingsWindow && role != WorkbenchWindowRole.EFFECT_DESIGNER)
        {
            entry.PlatformModifierInput = PlatformModifierInput.Attach(window, (key, isDown) => UpdateModifierKey(entry, key, isDown));
        }
        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.PointerPressedEvent, OnPointer, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.TextInputEvent, OnText, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.GotFocusEvent, OnFocusChanged, RoutingStrategies.Bubble, true);
        window.Activated += OnActivated;
        window.Deactivated += OnDeactivated;
        window.Closed += OnClosed;
        window.PropertyChanged += OnWindowChanged;
        titleBar.SizeChanged += OnTitleBarSizeChanged;
        titleBar.PropertyChanged += OnTitleBarPropertyChanged;
        Apply(entry);
    }

    internal void UpdatePreferences(WorkbenchPreferences value)
    {
        if (!preferences.ShortcutBindings.SequenceEqual(value.ShortcutBindings))
        {
            router = new(value.ShortcutBindings);
            foreach (var entry in windows.Values)
            {
                entry.ResetModifierKeys();
            }
        }

        preferences = value;
        catalog.Update(value);
        foreach (var entry in windows.Values)
        {
            Apply(entry);
        }
    }

    internal void RegisterAuxiliary(Window window)
    {
        var host = window as IWindowTitleBarHost;
        host?.ReleaseStandaloneChrome();
        Register(window, () => window.Title ?? string.Empty, host?.TitleBar, WorkbenchWindowRole.AUXILIARY);
    }

    internal void RefreshTitles()
    {
        foreach (var entry in windows.Values)
        {
            entry.Window.SetCurrentValue(Window.TitleProperty, entry.TitleProvider());
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Localization.LanguageChanged -= OnLanguageChanged;
        catalog.Changed -= OnCatalogChanged;
        applicationMenu?.Dispose();
        foreach (var window in windows.Keys.ToArray())
        {
            Unregister(window);
        }

        foreach (var icon in icons.Values)
        {
            icon.Dispose();
        }

        icons.Clear();
    }

    private void Apply(WorkbenchWindowEntry entry)
    {
        entry.Window.SetCurrentValue(Window.TitleProperty, entry.TitleProvider());
        entry.Window.RequestedThemeVariant = preferences.Theme switch
        {
            WorkbenchTheme.LIGHT => ThemeVariant.Light, WorkbenchTheme.DARK => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        var prefersWindowMenu = !OperatingSystem.IsMacOS() || preferences.WindowMenuOnMac;
        if (entry.Role == WorkbenchWindowRole.MAIN)
        {
            entry.TitleBar.MenuContent = prefersWindowMenu ? entry.MenuBar : null;
        }
        entry.NativeMenu.SetEnabled(!OperatingSystem.IsMacOS() || !prefersWindowMenu);
        entry.NativeMenu.Update(Localization.Get, catalog.GetDisplayLabel, catalog.GetGestureLabel);
        entry.NativeMenu.UpdateLayouts(catalog.LayoutChoices);
        UpdateMenuWidth(entry);
    }

    private static void UpdateMenuWidth(WorkbenchWindowEntry entry)
    {
        entry.MenuBar.SetAvailableWidth(entry.TitleBar.AvailableMenuWidth);
    }

    private Bitmap GetIcon(string key)
    {
        if (!icons.TryGetValue(key, out var value))
        {
            value = WorkbenchIcon.CreateNative(key);
            icons.Add(key, value);
        }

        return value;
    }

    private void OnCatalogChanged(object? sender, EventArgs e)
    {
        foreach (var entry in windows.Values)
        {
            Apply(entry);
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        catalog.RefreshLanguage();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Window window || !windows.TryGetValue(window, out var entry))
        {
            return;
        }

        if (entry.Role == WorkbenchWindowRole.EFFECT_DESIGNER)
        {
            return;
        }

        if (entry.PressedKeys.Contains(e.Key))
        {
            e.Handled = true;
            return;
        }

        var physicalKey = ShortcutModifierPair.GetPhysicalKey(e);
        if (ShortcutModifierPair.GetModifier(physicalKey) != KeyModifiers.None)
        {
            if (!e.Handled && window is not SettingsWindow && entry.PlatformModifierInput is null &&
                UpdateModifierKey(entry, physicalKey, true))
            {
                e.Handled = true;
            }
            return;
        }

        var visual = e.Source as Visual;
        if (e.Handled || window.IsDialog || window is SettingsWindow { IsShortcutCaptureActive: true } ||
            HasOpenKeyboardSurface(window, visual))
        {
            return;
        }

        var focusedElement = window.FocusManager.GetFocusedElement();
        if (focusedElement is Visual focused && focused.GetSelfAndVisualAncestors().OfType<IWorkbenchLocalKeyboardTarget>()
            .Any(target => target.OwnsLocalKey(e.Key, e.KeyModifiers, focusedElement)))
        {
            return;
        }

        var textInput = visual is TextBox or AegiNext.Desktop.Controls.RichSubtitleEditor || visual?.GetVisualAncestors().Any(value => value is TextBox or AegiNext.Desktop.Controls.RichSubtitleEditor) == true;
        if (!router.TryResolve(e.Key, e.KeyModifiers, textInput, out var id))
        {
            invalidateTiming();
            return;
        }

        ExecuteShortcut(entry, id, e);
    }

    private bool UpdateModifierKey(WorkbenchWindowEntry entry, PhysicalKey key, bool isDown)
    {
        if (key == PhysicalKey.None)
        {
            entry.ResetModifierKeys();
            return false;
        }

        if (!isDown)
        {
            entry.ModifierKeys.Release(key);
            if (entry.HeldModifier != KeyModifiers.None && entry.HeldModifier == ShortcutModifierPair.GetModifier(key))
            {
                entry.EndHeldShortcut();
            }
            return entry.ConsumedModifierKeys.Remove(key);
        }

        var modifier = entry.ModifierKeys.Press(key);
        var window = entry.Window;
        if (modifier == KeyModifiers.None || !router.TryResolveModifierPair(modifier, out var command) ||
            window.IsDialog || window.FocusManager.GetFocusedElement() is not Visual focused ||
            HasOpenKeyboardSurface(window, focused) || HasActiveComposition(focused))
        {
            return entry.ConsumedModifierKeys.Contains(key);
        }

        if (command == WorkbenchCommand.HOLD_SUBTITLE_PREVIEW)
        {
            var target = focused.GetSelfAndVisualAncestors().OfType<IWorkbenchHeldShortcutTarget>().FirstOrDefault();
            if (target?.TryBeginHeldShortcut(command, (IInputElement)focused) is not { } release)
            {
                return false;
            }

            invalidateTiming();
            entry.HeldModifier = modifier;
            entry.ReleaseHeldShortcut = release;
        }
        else if (entry.PlatformModifierInput is not null)
        {
            var currentRouter = router;
            Dispatcher.UIThread.Post(() =>
            {
                if (!disposed && ReferenceEquals(router, currentRouter) && window.IsActive &&
                    windows.TryGetValue(window, out var registered) && ReferenceEquals(registered, entry) &&
                    ReferenceEquals(window.FocusManager.GetFocusedElement(), focused) &&
                    !HasOpenKeyboardSurface(window, focused) && !HasActiveComposition(focused))
                {
                    ExecuteShortcut(entry, command, null);
                }
            }, DispatcherPriority.Input);
        }
        else if (!ExecuteShortcut(entry, command, null))
        {
            return false;
        }

        entry.ConsumedModifierKeys.UnionWith(entry.ModifierKeys.PressedKeys);
        return true;
    }

    private bool ExecuteShortcut(WorkbenchWindowEntry entry, WorkbenchCommand id, KeyEventArgs? e)
    {
        var window = entry.Window;
        if (id is WorkbenchCommand.AUDITION_BEFORE_SUBTITLE or WorkbenchCommand.AUDITION_AFTER_SUBTITLE or
            WorkbenchCommand.AUDITION_SUBTITLE_BEGIN or WorkbenchCommand.AUDITION_SUBTITLE_END or
            WorkbenchCommand.AUDITION_SUBTITLE or
            WorkbenchCommand.ADVANCE_SUBTITLE_ROW or WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK)
        {
            invalidateTiming();
            return TryExecuteFocusCommand(id, window) && ConsumeShortcutKey(entry, e);
        }

        if (id is WorkbenchCommand.COPY_CLIPS or WorkbenchCommand.PASTE_CLIPS or WorkbenchCommand.DELETE_SUBTITLE or
            WorkbenchCommand.MERGE_SUBTITLE or WorkbenchCommand.SPLIT_SUBTITLE or WorkbenchCommand.UNDO or
            WorkbenchCommand.REDO or WorkbenchCommand.APPLY_TIMING_POST_PROCESSOR)
        {
            if (TryExecuteFocusCommand(id, window))
            {
                invalidateTiming();
                return ConsumeShortcutKey(entry, e);
            }
            if (id is WorkbenchCommand.COPY_CLIPS or WorkbenchCommand.PASTE_CLIPS)
            {
                return false;
            }
        }

        if (id == WorkbenchCommand.END_TEXT_INPUT)
        {
            if (TryExecuteFocusCommand(id, window))
            {
                invalidateTiming();
                return ConsumeShortcutKey(entry, e);
            }
            return false;
        }

        if (id is not (WorkbenchCommand.TIMING_ENTER or WorkbenchCommand.TIMING_EXIT))
        {
            invalidateTiming();
        }

        if (e is { Key: Key.Left or Key.Right, Source: Slider })
        {
            return false;
        }

        ConsumeShortcutKey(entry, e);
        var command = catalog.GetCommand(id);
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
        return true;
    }

    private static bool ConsumeShortcutKey(WorkbenchWindowEntry entry, KeyEventArgs? e)
    {
        if (e is not null)
        {
            e.Handled = true;
            entry.PressedKeys.Add(e.Key);
        }
        return true;
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (sender is Window window && windows.TryGetValue(window, out var windowEntry))
        {
            var physicalKey = ShortcutModifierPair.GetPhysicalKey(e);
            if (window is not SettingsWindow && windowEntry.PlatformModifierInput is null &&
                ShortcutModifierPair.GetModifier(physicalKey) != KeyModifiers.None &&
                UpdateModifierKey(windowEntry, physicalKey, false))
            {
                e.Handled = true;
            }

            foreach (var entry in windows.Values)
            {
                if (entry.PressedKeys.Remove(e.Key))
                {
                    e.Handled = true;
                }
            }
        }
    }

    internal void TransferKeyboardFocus(Window source, Func<Window?> moveFocus)
    {
        var pressedKeys = windows.TryGetValue(source, out var entry) ? entry.PressedKeys.ToArray() : [];
        if (moveFocus() is { } destination && !ReferenceEquals(source, destination) &&
            windows.TryGetValue(destination, out var target))
        {
            target.PressedKeys.UnionWith(pressedKeys);
        }
    }

    internal bool TryExecuteFocusCommand(WorkbenchCommand command, Window? window = null)
    {
        window ??= windows.Keys.FirstOrDefault(candidate => candidate.IsActive);
        if (window is null || !windows.ContainsKey(window) || window.IsDialog ||
            window is SettingsWindow { IsShortcutCaptureActive: true } ||
            window.FocusManager.GetFocusedElement() is not Visual focused || HasOpenKeyboardSurface(window, focused))
        {
            return false;
        }
        return TryExecuteOwnedFocusCommand(command, focused);
    }

    internal bool TryExecuteContextCommand(WorkbenchCommand command)
    {
        var focused = GetCommandFocus();
        return focused is not null && TryExecuteOwnedFocusCommand(command, focused);
    }

    private static bool TryExecuteOwnedFocusCommand(WorkbenchCommand command, Visual focused)
    {
        var target = focused.GetSelfAndVisualAncestors().OfType<IWorkbenchFocusCommandTarget>().FirstOrDefault();
        if (target is null || !target.OwnsFocusCommand(command, (IInputElement)focused))
        {
            return false;
        }
        if (!HasActiveComposition(focused) && target.CanExecuteFocusCommand(command, (IInputElement)focused))
        {
            target.TryExecuteFocusCommand(command, (IInputElement)focused);
        }
        return true;
    }

    internal bool? GetFocusCommandAvailability(WorkbenchCommand command)
    {
        var focused = GetCommandFocus();
        if (focused is null)
        {
            return null;
        }
        var target = focused.GetSelfAndVisualAncestors().OfType<IWorkbenchFocusCommandTarget>().FirstOrDefault();
        return target is not null && target.OwnsFocusCommand(command, (IInputElement)focused)
            ? !HasActiveComposition(focused) && target.CanExecuteFocusCommand(command, (IInputElement)focused) : null;
    }

    private Visual? GetCommandFocus()
    {
        var window = windows.Keys.FirstOrDefault(candidate => candidate.IsActive);
        if (window is null || window.IsDialog || !windows.TryGetValue(window, out var entry) ||
            window.FocusManager.GetFocusedElement() is not Visual focused)
        {
            return null;
        }
        return IsCommandMenuSurface(focused)
            ? entry.CommandFocus is { } previous && TopLevel.GetTopLevel(previous) == window ? previous : null
            : focused;
    }

    private static bool IsCommandMenuSurface(Visual focused) => focused.GetSelfAndVisualAncestors()
        .Any(visual => visual is MenuBase or MenuItem or WindowTitleBar or PopupRoot);

    private void OnFocusChanged(object? sender, FocusChangedEventArgs e)
    {
        if (sender is Window window && windows.TryGetValue(window, out var entry) && e.Source is Visual focused)
        {
            if (!IsCommandMenuSurface(focused))
            {
                entry.CommandFocus = focused;
            }
            ScheduleFocusCommandRefresh();
        }
    }

    private void OnActivated(object? sender, EventArgs e) => ScheduleFocusCommandRefresh();

    private void ScheduleFocusCommandRefresh()
    {
        if (focusRefreshPending || disposed)
        {
            return;
        }
        focusRefreshPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            focusRefreshPending = false;
            if (!disposed)
            {
                FocusCommandContextChanged?.Invoke(this, EventArgs.Empty);
            }
        }, DispatcherPriority.Input);
    }

    private static bool HasActiveComposition(Visual focused)
    {
        if (focused is AegiNext.Desktop.Controls.RichSubtitleEditor rich)
        {
            return rich.Preedit.Length > 0;
        }
        return focused is TextBox text && text.GetVisualDescendants().OfType<TextPresenter>()
            .Any(presenter => !string.IsNullOrEmpty(presenter.PreeditText));
    }

    private static bool HasOpenKeyboardSurface(Window window, Visual? source)
    {
        if (source is PopupRoot ||
            source?.GetVisualAncestors().Any(value => value is PopupRoot) == true)
        {
            return true;
        }

        return window.GetVisualDescendants().OfType<Control>().Any(control => control switch
        {
            ComboBox { IsDropDownOpen: true } => true,
            AutoCompleteBox { IsDropDownOpen: true } => true,
            MenuBase { IsOpen: true } => true,
            Popup { IsOpen: true } => true,
            Button { Flyout.IsOpen: true } => true,
            _ => control.ContextMenu?.IsOpen == true || control.ContextFlyout?.IsOpen == true
        });
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (sender is Window window && windows.TryGetValue(window, out var entry))
        {
            entry.PressedKeys.Clear();
            entry.ResetModifierKeys();
        }

        invalidateTiming();
    }

    private void OnPointer(object? sender, PointerPressedEventArgs e)
    {
        invalidateTiming();
        if (e.Source is Visual visual && (visual is WindowTitleBar || visual.GetVisualAncestors().Any(ancestor => ancestor is WindowTitleBar)))
        {
            cancelGestures?.Invoke();
        }
    }
    private void OnWheel(object? sender, PointerWheelEventArgs e) => invalidateTiming();
    private void OnText(object? sender, TextInputEventArgs e) => invalidateTiming();
    private void OnClosed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            Unregister(window);
        }
    }

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is not Window window || !windows.TryGetValue(window, out var entry))
        {
            return;
        }

        if (e.Property == Window.ClientSizeProperty)
        {
            UpdateMenuWidth(entry);
        }

    }

    private void OnTitleBarPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == WindowTitleBar.CaptionInsetsProperty || e.Property == WindowTitleBar.AvailableMenuWidthProperty) &&
            windows.Values.FirstOrDefault(value => ReferenceEquals(value.TitleBar, sender)) is { } entry)
        {
            UpdateMenuWidth(entry);
        }
    }

    private void OnTitleBarSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (windows.Values.FirstOrDefault(value => ReferenceEquals(value.TitleBar, sender)) is { } entry)
        {
            UpdateMenuWidth(entry);
        }
    }

    private void Unregister(Window window)
    {
        if (!windows.Remove(window, out var entry))
        {
            return;
        }

        entry.PlatformModifierInput?.Dispose();
        entry.ResetModifierKeys();
        window.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        window.RemoveHandler(InputElement.KeyUpEvent, OnKeyUp);
        window.RemoveHandler(InputElement.PointerPressedEvent, OnPointer);
        window.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWheel);
        window.RemoveHandler(InputElement.TextInputEvent, OnText);
        window.RemoveHandler(InputElement.GotFocusEvent, OnFocusChanged);
        window.Activated -= OnActivated;
        window.Deactivated -= OnDeactivated;
        window.Closed -= OnClosed;
        window.PropertyChanged -= OnWindowChanged;
        entry.TitleBar.SizeChanged -= OnTitleBarSizeChanged;
        entry.TitleBar.PropertyChanged -= OnTitleBarPropertyChanged;
        entry.NativeMenu.Dispose();
        entry.MenuBar.Dispose();
        entry.Chrome.Dispose();
    }
}

using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Menus;
using AegiNext.Desktop.Shortcuts;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia;

namespace AegiNext.Desktop.Windowing;

internal sealed record WorkbenchWindowEntry(Window Window, WindowTitleBar TitleBar, IWindowChrome Chrome,
    WindowMenuBar MenuBar, WorkbenchNativeMenu NativeMenu, Func<string> TitleProvider, HashSet<Key> PressedKeys,
    WorkbenchWindowRole Role)
{
    internal Visual? CommandFocus { get; set; }
    internal ModifierPairTracker ModifierKeys { get; } = new();
    internal HashSet<PhysicalKey> ConsumedModifierKeys { get; } = [];
    internal IDisposable? PlatformModifierInput { get; set; }
    internal KeyModifiers HeldModifier { get; set; }
    internal Action? ReleaseHeldShortcut { get; set; }

    internal void EndHeldShortcut()
    {
        var release = ReleaseHeldShortcut;
        ReleaseHeldShortcut = null;
        HeldModifier = KeyModifiers.None;
        release?.Invoke();
    }

    internal void ResetModifierKeys()
    {
        ModifierKeys.Clear();
        ConsumedModifierKeys.Clear();
        EndHeldShortcut();
    }
}

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Windowing;

internal static class PlatformModifierInput
{
    internal static IDisposable? Attach(Window window, Action<PhysicalKey, bool> onTransition)
    {
        Dispatcher.UIThread.VerifyAccess();
        var handle = window.TryGetPlatformHandle();
        if (OperatingSystem.IsMacOS() && handle is { HandleDescriptor: "NSWindow", Handle: not 0 })
        {
            return MacOsModifierInput.Attach(handle.Handle, onTransition);
        }

        if (OperatingSystem.IsWindows() && handle is { HandleDescriptor: "HWND", Handle: not 0 })
        {
            return WindowsModifierInput.Attach(handle.Handle, onTransition);
        }

        return null;
    }
}

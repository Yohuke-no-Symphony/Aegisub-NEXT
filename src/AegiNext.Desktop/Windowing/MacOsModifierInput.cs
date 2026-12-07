using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Windowing;

[SupportedOSPlatform("macos")]
internal sealed unsafe partial class MacOsModifierInput : IDisposable
{
    private const string LIBRARY = "aeginext_media";
    private static readonly Dictionary<nint, MacOsModifierInput> windows = [];
    private static nint monitor;
    private readonly nint window;
    private readonly Action<PhysicalKey, bool> onTransition;

    private MacOsModifierInput(nint window, Action<PhysicalKey, bool> onTransition)
    {
        this.window = window;
        this.onTransition = onTransition;
    }

    internal static MacOsModifierInput Attach(nint window, Action<PhysicalKey, bool> onTransition)
    {
        if (monitor == 0)
        {
            try
            {
                monitor = StartMonitor(&OnTransition);
                if (monitor == 0)
                {
                    Trace.TraceWarning("Could not install the macOS modifier event monitor.");
                }
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                Trace.TraceWarning("Could not load the macOS modifier event monitor. {0}", error.Message);
            }
        }

        // Avalonia's native macOS events combine both sides. A failed monitor must not
        // cause the caller to interpret those events as independent key transitions.
        var registration = new MacOsModifierInput(window, onTransition);
        windows.Add(window, registration);
        return registration;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!windows.TryGetValue(window, out var registration) || !ReferenceEquals(this, registration))
        {
            return;
        }

        windows.Remove(window);
        if (windows.Count == 0 && monitor != 0)
        {
            StopMonitor(monitor);
            monitor = 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnTransition(nint window, byte key, byte pressed)
    {
        if (!windows.TryGetValue(window, out var registration))
        {
            return;
        }

        var physicalKey = key switch
        {
            0xe0 => PhysicalKey.ControlLeft,
            0xe1 => PhysicalKey.ShiftLeft,
            0xe2 => PhysicalKey.AltLeft,
            0xe3 => PhysicalKey.MetaLeft,
            0xe4 => PhysicalKey.ControlRight,
            0xe5 => PhysicalKey.ShiftRight,
            0xe6 => PhysicalKey.AltRight,
            0xe7 => PhysicalKey.MetaRight,
            _ => PhysicalKey.None
        };
        if (physicalKey == PhysicalKey.None && key != 0)
        {
            return;
        }

        try
        {
            registration.onTransition(physicalKey, pressed != 0);
        }
        catch (Exception error)
        {
            Trace.TraceError("Could not process a macOS modifier event. {0}", error);
        }
    }

    [LibraryImport(LIBRARY, EntryPoint = "an_macos_modifier_monitor_start")]
    private static partial nint StartMonitor(delegate* unmanaged[Cdecl]<nint, byte, byte, void> callback);

    [LibraryImport(LIBRARY, EntryPoint = "an_macos_modifier_monitor_stop")]
    private static partial void StopMonitor(nint monitor);
}

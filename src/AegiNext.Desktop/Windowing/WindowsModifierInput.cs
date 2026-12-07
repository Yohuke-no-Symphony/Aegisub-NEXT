using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Windowing;

[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsModifierInput : IDisposable
{
    private const uint WM_ACTIVATE = 0x0006;
    private const uint WM_NCDESTROY = 0x0082;
    private const uint WM_INPUT_DEVICE_CHANGE = 0x00fe;
    private const uint WM_INPUT = 0x00ff;
    private const nuint GIDC_REMOVAL = 2;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_DEVNOTIFY = 0x00002000;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const int RAW_INPUT_BUFFER_SIZE = 64;
    private const ushort RI_KEY_BREAK = 1;
    private const ushort RI_KEY_E0 = 2;
    private const ushort VK_CONTROL = 0x11;
    private const ushort RIGHT_ALT_MAKE_CODE = 0x38;
    private const nuint SUBCLASS_ID = 1;
    private static readonly Dictionary<nint, WindowsModifierInput> windows = [];
    private readonly HashSet<(nint Device, PhysicalKey Key)> pressedKeys = [];
    private readonly nint window;
    private readonly Action<PhysicalKey, bool> onTransition;

    private WindowsModifierInput(nint window, Action<PhysicalKey, bool> onTransition)
    {
        this.window = window;
        this.onTransition = onTransition;
    }

    internal static WindowsModifierInput Attach(nint window, Action<PhysicalKey, bool> onTransition)
    {
        var registration = new WindowsModifierInput(window, onTransition);
        if (windows.ContainsKey(window) || !SetWindowSubclass(window, &WindowProcedure, SUBCLASS_ID, 0))
        {
            Trace.TraceWarning("Could not attach the Windows modifier input to the workbench window.");
            return registration;
        }

        if (windows.Count == 0 && !RegisterKeyboard(RIDEV_DEVNOTIFY))
        {
            RemoveWindowSubclass(window, &WindowProcedure, SUBCLASS_ID);
            return registration;
        }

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
        pressedKeys.Clear();
        RemoveWindowSubclass(window, &WindowProcedure, SUBCLASS_ID);
        if (windows.Count == 0)
        {
            RegisterKeyboard(RIDEV_REMOVE);
        }
    }

    private static bool RegisterKeyboard(uint flags)
    {
        // A null target follows the focused window and leaves legacy keyboard/IME input enabled.
        var keyboard = new WindowsRawInputDevice { UsagePage = 1, Usage = 6, Flags = flags };
        if (RegisterRawInputDevices(&keyboard, 1, (uint)sizeof(WindowsRawInputDevice)))
        {
            return true;
        }

        Trace.TraceWarning("Could not update Windows Raw Input keyboard registration (error {0}).", Marshal.GetLastPInvokeError());
        return false;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam, nuint subclassId, nuint referenceData)
    {
        try
        {
            if (windows.TryGetValue(window, out var registration))
            {
                registration.ProcessMessage(message, wParam, lParam);
            }
        }
        catch (Exception error)
        {
            Trace.TraceError("Could not process a Windows modifier event. {0}", error);
        }

        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ProcessMessage(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_INPUT when (wParam & 0xff) == 0 && GetForegroundWindow() == window:
                ProcessKeyboardInput(lParam);
                break;
            case WM_INPUT_DEVICE_CHANGE when wParam == GIDC_REMOVAL:
                foreach (var (_, key) in pressedKeys.Where(entry => entry.Device == lParam).ToArray())
                {
                    ReleaseKey(lParam, key);
                }
                break;
            case WM_ACTIVATE when (wParam & 0xffff) == 0:
                pressedKeys.Clear();
                break;
            case WM_NCDESTROY:
                Dispose();
                break;
        }
    }

    private void ProcessKeyboardInput(nint rawInput)
    {
        var data = stackalloc byte[RAW_INPUT_BUFFER_SIZE];
        var size = (uint)RAW_INPUT_BUFFER_SIZE;
        var bytesRead = GetRawInputData(rawInput, RID_INPUT, data, ref size, (uint)sizeof(WindowsRawInputHeader));
        if (bytesRead == uint.MaxValue || bytesRead < sizeof(WindowsRawKeyboardInput))
        {
            return;
        }

        var input = (WindowsRawKeyboardInput*)data;
        if (input->Header.Type != RIM_TYPEKEYBOARD)
        {
            return;
        }

        // Some AltGr layouts also send a synthetic Ctrl packet with the right Alt scan code.
        if (input->VirtualKey == VK_CONTROL && input->MakeCode == RIGHT_ALT_MAKE_CODE && (input->Flags & RI_KEY_E0) != 0)
        {
            return;
        }

        // Raw make/break data retains the first release when both Shift keys are held.
        var key = (input->MakeCode, input->Flags & ~RI_KEY_BREAK) switch
        {
            (0x1d, 0) => PhysicalKey.ControlLeft,
            (0x1d, RI_KEY_E0) => PhysicalKey.ControlRight,
            (0x2a, 0) => PhysicalKey.ShiftLeft,
            (0x36, 0) => PhysicalKey.ShiftRight,
            (RIGHT_ALT_MAKE_CODE, 0) => PhysicalKey.AltLeft,
            (RIGHT_ALT_MAKE_CODE, RI_KEY_E0) => PhysicalKey.AltRight,
            _ => PhysicalKey.None
        };
        if (key == PhysicalKey.None)
        {
            return;
        }

        if ((input->Flags & RI_KEY_BREAK) != 0)
        {
            ReleaseKey(input->Header.Device, key);
            return;
        }

        var previouslyPressed = pressedKeys.Any(entry => entry.Key == key);
        if (pressedKeys.Add((input->Header.Device, key)) && !previouslyPressed)
        {
            onTransition(key, true);
        }
    }

    private void ReleaseKey(nint device, PhysicalKey key)
    {
        if (pressedKeys.Remove((device, key)) && !pressedKeys.Any(entry => entry.Key == key))
        {
            onTransition(key, false);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(WindowsRawInputDevice* devices, uint deviceCount, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(nint rawInput, uint command, byte* data, ref uint size, uint headerSize);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint window,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> procedure, nuint subclassId, nuint referenceData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint window,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> procedure, nuint subclassId);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
}

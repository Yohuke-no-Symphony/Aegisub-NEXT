using System.Runtime.InteropServices;

namespace AegiNext.Desktop.Windowing;

[StructLayout(LayoutKind.Sequential)]
internal struct WindowsRawInputDevice
{
    internal ushort UsagePage;
    internal ushort Usage;
    internal uint Flags;
    internal nint TargetWindow;
}

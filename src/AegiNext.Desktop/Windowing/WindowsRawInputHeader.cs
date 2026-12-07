using System.Runtime.InteropServices;

namespace AegiNext.Desktop.Windowing;

[StructLayout(LayoutKind.Sequential)]
internal struct WindowsRawInputHeader
{
    internal uint Type;
    internal uint Size;
    internal nint Device;
    internal nuint WParam;
}

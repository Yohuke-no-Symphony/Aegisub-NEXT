using System.Runtime.InteropServices;

namespace AegiNext.Desktop.Windowing;

[StructLayout(LayoutKind.Sequential)]
internal struct WindowsRawKeyboardInput
{
    internal WindowsRawInputHeader Header;
    internal ushort MakeCode;
    internal ushort Flags;
    internal ushort Reserved;
    internal ushort VirtualKey;
    internal uint Message;
    internal uint ExtraInformation;
}

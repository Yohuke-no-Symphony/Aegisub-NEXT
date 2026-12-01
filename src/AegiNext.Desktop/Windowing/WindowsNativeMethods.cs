using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AegiNext.Desktop.Windowing;

[SupportedOSPlatform("windows")]
internal static partial class WindowsNativeMethods
{
    internal const uint DWMWA_CAPTION_BUTTON_BOUNDS = 5;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint window, uint attribute, out WindowsRect rect, uint size);
}

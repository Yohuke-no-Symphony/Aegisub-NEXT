using System.Runtime.InteropServices;
using AegiNext.Desktop.Windowing;

namespace AegiNext.Desktop.Tests.Windowing;

public sealed class WindowsChromeInteropLayoutTests
{
    [Fact]
    public void CaptionBoundsMatchTheWin32Rectangle()
    {
        Assert.Equal(4 * sizeof(int), Marshal.SizeOf<WindowsRect>());
    }
}

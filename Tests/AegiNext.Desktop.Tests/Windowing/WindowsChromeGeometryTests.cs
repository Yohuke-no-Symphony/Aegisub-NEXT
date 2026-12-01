using AegiNext.Desktop.Windowing;

namespace AegiNext.Desktop.Tests.Windowing;

public sealed class WindowsChromeGeometryTests
{
    [Theory]
    [InlineData(1, 138)]
    [InlineData(1.25, 172)]
    [InlineData(1.5, 207)]
    [InlineData(2, 276)]
    public void MeasuredButtonsReserveTheirFullWidthInDeviceIndependentPixels(double scaling, int width)
    {
        var rect = new WindowsRect { Left = 800, Top = -8, Right = 800 + width, Bottom = 40 };

        Assert.Equal(width / scaling, WindowsChromeGeometry.GetCaptionWidth(rect, scaling, false, false));
    }

    [Theory]
    [InlineData(true, true, 138)]
    [InlineData(true, false, 92)]
    [InlineData(false, true, 92)]
    [InlineData(false, false, 46)]
    public void UnavailableBoundsReserveOnlySupportedButtons(bool canMinimize, bool canMaximize, double expected)
    {
        Assert.Equal(expected, WindowsChromeGeometry.GetCaptionWidth(null, 1.5, canMinimize, canMaximize));
        Assert.Equal(expected, WindowsChromeGeometry.GetCaptionWidth(default(WindowsRect), 2, canMinimize, canMaximize));
    }
}

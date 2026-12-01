namespace AegiNext.Desktop.Windowing;

internal static class WindowsChromeGeometry
{
    private const double CAPTION_BUTTON_WIDTH = 46;

    internal static double GetCaptionWidth(WindowsRect? bounds, double scaling, bool canMinimize, bool canMaximize)
    {
        if (bounds is { } rect && rect.Right > rect.Left && rect.Bottom > rect.Top)
        {
            return ((long)rect.Right - rect.Left) / scaling;
        }

        var buttonCount = 1 + (canMinimize ? 1 : 0) + (canMaximize ? 1 : 0);
        return CAPTION_BUTTON_WIDTH * buttonCount;
    }
}

using Avalonia;
using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.Common;

internal sealed class TitleBarActions : Panel
{
    internal double MeasureWidestGroup(Size availableSize)
    {
        var width = DesiredSize.Width;
        foreach (var group in Children)
        {
            if (group is not Decorator { IsVisible: false, Child: { } toolbar })
            {
                continue;
            }

            toolbar.Measure(availableSize);
            width = Math.Max(width, toolbar.DesiredSize.Width);
        }

        return width;
    }
}

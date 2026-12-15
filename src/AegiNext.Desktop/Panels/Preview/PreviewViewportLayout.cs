using AegiNext.Desktop.Controls.Common;
using Avalonia;
using Avalonia.Controls;

namespace AegiNext.Desktop.Panels.Preview;

internal sealed class PreviewViewportLayout : OverflowGrid
{
    private Grid? previewOptions;

    /// <summary>Leave a margin between the controls and the top of the interface. This allows for more whitespace at the bottom as the screen size decreases.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        previewOptions ??= this.FindControl<Grid>("PreviewOptions")!;
        previewOptions.Measure(new(availableSize.Width, double.PositiveInfinity));
        RowDefinitions[0].MinHeight = Math.Max(0, previewOptions.DesiredSize.Height - previewOptions.Margin.Bottom);
        return base.MeasureOverride(availableSize);
    }
}

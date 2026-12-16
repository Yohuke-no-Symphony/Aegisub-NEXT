using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>Displays the full navigation when centered or an icon strip beside the title when space is limited.</summary>
public sealed class TitleBarNavigation : ListBox
{
    private double expandedWidth;

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ListBox);

    internal bool IsCompact => Classes.Contains("compact");

    internal void RefreshLabels()
    {
        Classes.Remove("compact");
        InvalidateMeasure();
    }

    internal void Fit(Control presenter, double centeredWidth, double height)
    {
        if (IsCompact && centeredWidth < expandedWidth)
        {
            return;
        }

        Classes.Remove("compact");
        presenter.Measure(new(double.PositiveInfinity, height));
        expandedWidth = presenter.DesiredSize.Width;
        Classes.Set("compact", expandedWidth > centeredWidth);
    }
}

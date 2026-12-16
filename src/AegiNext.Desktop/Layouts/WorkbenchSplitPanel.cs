using Avalonia;
using Avalonia.Layout;
using Dock.Controls.ProportionalStackPanel;
using Dock.Model.Controls;

namespace AegiNext.Desktop.Layouts;

internal sealed class WorkbenchSplitPanel : ProportionalStackPanel
{
    /// <summary>Reserve one drawing toolbar row without persisting a different split when the window shrinks.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Orientation != Orientation.Vertical || Children is not [var preview, var splitter, var tools] ||
            preview.DataContext is not IToolDock { VisibleDockables: [{ Id: WorkbenchPanelIds.PREVIEW }] } ||
            tools.DataContext is not IToolDock { VisibleDockables: [{ Id: WorkbenchPanelIds.DRAWING_TOOLS }] } ||
            GetIsCollapsed(preview) || GetIsCollapsed(tools))
        {
            return base.ArrangeOverride(finalSize);
        }

        var available = finalSize.Height - splitter.DesiredSize.Height;
        tools.Measure(new(finalSize.Width, double.PositiveInfinity));
        var height = tools.DesiredSize.Height;
        if (available <= height || available * GetProportion(tools) >= height)
        {
            return base.ArrangeOverride(finalSize);
        }

        var previewSize = new Size(finalSize.Width, available - height);
        preview.Measure(previewSize);
        preview.Arrange(new(previewSize));
        splitter.Arrange(new(0, previewSize.Height, finalSize.Width, splitter.DesiredSize.Height));
        tools.Arrange(new(0, finalSize.Height - height, finalSize.Width, height));
        return finalSize;
    }
}

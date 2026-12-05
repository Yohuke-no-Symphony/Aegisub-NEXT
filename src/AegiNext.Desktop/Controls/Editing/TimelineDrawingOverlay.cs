using Avalonia.Controls;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

internal sealed class TimelineDrawingOverlay : Control
{
    private readonly Action<DrawingContext> draw;

    internal TimelineDrawingOverlay(Action<DrawingContext> draw)
    {
        this.draw = draw;
        IsHitTestVisible = false;
        Focusable = false;
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        draw(context);
    }
}

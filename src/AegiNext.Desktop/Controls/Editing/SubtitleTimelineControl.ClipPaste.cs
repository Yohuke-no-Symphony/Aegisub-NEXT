using Avalonia;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private Point? clipPastePointer;
    private bool clipPasteDisposed;

    /// <summary>Project the mouse position within the timeline to the track and time based on the current viewport. If there is no valid drop point, it will return an empty result.</summary>
    public TimelineClipContextEventArgs? GetClipPasteTarget(KeyModifiers modifiers = KeyModifiers.None)
    {
        return !clipPasteDisposed && VisualRoot is not null && IsEffectivelyVisible && !HasActiveDrag && clipPastePointer is { } point
            ? ClipPasteTargetAt(point, modifiers) : null;
    }

    /// <summary>Drag and drop the material onto the appropriate position to project it onto the actual track and quantify the time.</summary>
    public TimelineClipContextEventArgs? GetClipPlacementTarget(Point point, KeyModifiers modifiers = KeyModifiers.None)
    {
        return !clipPasteDisposed && VisualRoot is not null && IsEffectivelyVisible && !HasActiveDrag
            ? ClipPasteTargetAt(point, modifiers) : null;
    }

    /// <inheritdoc />
    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        clipPastePointer = e.GetPosition(this);
    }

    private TimelineClipContextEventArgs? ClipPasteTargetAt(Point point, KeyModifiers modifiers)
    {
        if (!BodyRectangle().Contains(point) || RowAt(point.Y) is not { } row)
        {
            return null;
        }

        return new(row.TrackId, ContextClipAt(point, row)?.Id, QuantizeEdit(TimeAt(point.X, modifiers), modifiers));
    }
}

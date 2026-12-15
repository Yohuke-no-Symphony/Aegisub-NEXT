using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Material.Icons;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double TRACK_BUTTON_SIZE = 20;
    private const double TRACK_BUTTON_GAP = 4;
    private const double TRACK_NAME_LEFT = 26;
    private static readonly Geometry visibleTrackIcon = Geometry.Parse(MaterialIconDataProvider.GetData(MaterialIconKind.EyeOutline));
    private static readonly Geometry hiddenTrackIcon = Geometry.Parse(MaterialIconDataProvider.GetData(MaterialIconKind.EyeOffOutline));
    private Point? hoveredTrackButtonPosition;
    private string? hoveredTrackButtonKey;

    /// <summary>Request to hide or restore tracks from the preview and video rendering process.</summary>
    public event EventHandler<TimelineTrackVisibilityEventArgs>? TrackVisibilityRequested;

    /// <summary>Obtain the position of the Solo button for the specified track.</summary>
    public Rect? GetTrackSoloToggleRectangle(Guid trackId) => rows.FirstOrDefault(row => row.TrackId == trackId) is { } row
        ? TrackHeaderButtonRectangle(TrackHeaderContentY(row), 0) : null;

    /// <summary>Obtain the position of the visibility button for the specified track.</summary>
    public Rect? GetTrackVisibilityToggleRectangle(Guid trackId) => rows.FirstOrDefault(row => row.TrackId == trackId) is { } row
        ? TrackHeaderButtonRectangle(TrackHeaderContentY(row), 1) : null;

    private Rect? TrackHeaderButtonRectangle(double rowY, int indexFromRight)
    {
        var left = HeaderWidth - (indexFromRight + 1) * (TRACK_BUTTON_SIZE + TRACK_BUTTON_GAP);
        return left >= TRACK_NAME_LEFT + TRACK_BUTTON_GAP
            ? new(left, rowY + TRACK_BUTTON_GAP, TRACK_BUTTON_SIZE, TRACK_BUTTON_SIZE) : null;
    }

    private Rect GetTrackHeaderNameRectangle(double rowY)
    {
        var firstButton = TrackHeaderButtonRectangle(rowY, 1) ?? TrackHeaderButtonRectangle(rowY, 0);
        var right = firstButton?.Left - TRACK_BUTTON_GAP ?? HeaderWidth - 2;
        return new(TRACK_NAME_LEFT, rowY + TRACK_BUTTON_GAP, Math.Max(0, right - TRACK_NAME_LEFT), TRACK_BUTTON_SIZE);
    }

    internal bool TryRequestTrackHeaderButton(Point point)
    {
        if (point.X >= HeaderWidth || RowAt(point.Y) is not { } row)
        {
            return false;
        }

        var top = TrackHeaderContentY(row);
        if (TrackHeaderButtonRectangle(top, 1)?.Contains(point) == true)
        {
            CancelDrag();
            TrackVisibilityRequested?.Invoke(this, new(row.TrackId, !row.IsHidden));
            return true;
        }
        if (TrackHeaderButtonRectangle(top, 0)?.Contains(point) == true)
        {
            CancelDrag();
            TrackSoloRequested?.Invoke(this, new(row.TrackId));
            return true;
        }
        return false;
    }

    private void DrawTrackHeaderButtons(DrawingContext context, TimelineRow row, double rowY)
    {
        if (TrackHeaderButtonRectangle(rowY, 1) is { } visibility)
        {
            DrawTrackButtonBackground(context, visibility, row.IsHidden);
            var icon = visibility.Deflate(3);
            using (context.PushTransform(Matrix.CreateScale(icon.Width / 24, icon.Height / 24) *
                Matrix.CreateTranslation(icon.Left, icon.Top)))
            {
                context.DrawGeometry(drawingPalette.Foreground, null, row.IsHidden ? hiddenTrackIcon : visibleTrackIcon);
            }
        }
        if (TrackHeaderButtonRectangle(rowY, 0) is { } solo)
        {
            DrawTrackButtonBackground(context, solo, SoloTrackId == row.TrackId);
            var layout = GetTextLayout("S", 11, drawingPalette.Foreground, solo.Height);
            var origin = WorkbenchTextFormatting.CenteredOrigin(layout, solo);
            layout.Draw(context, new(origin.X + (solo.Width - layout.Width) / 2, origin.Y));
        }
    }

    private void DrawTrackButtonBackground(DrawingContext context, Rect rectangle, bool active)
    {
        context.DrawRectangle(active ? drawingPalette.StyleBadge : drawingPalette.Track,
            new Pen(active ? drawingPalette.ActiveClipBorder : drawingPalette.Grid.Brush, active ? 1.5 : 1), rectangle, 3, 3);
    }

    private void UpdateTrackButtonHover(Point point)
    {
        string? key = null;
        if (point.X < HeaderWidth && RowAt(point.Y) is { } row)
        {
            var top = TrackHeaderContentY(row);
            if (TrackHeaderButtonRectangle(top, 1)?.Contains(point) == true)
            {
                key = row.IsHidden ? "Workbench.ShowTrack" : "Workbench.HideTrack";
            }
            else if (TrackHeaderButtonRectangle(top, 0)?.Contains(point) == true)
            {
                key = "Workbench.SoloSubtitleTrack";
            }
        }
        hoveredTrackButtonPosition = key is null ? null : point;
        if (key == hoveredTrackButtonKey)
        {
            return;
        }
        hoveredTrackButtonKey = key;
        ToolTip.SetIsOpen(this, false);
        if (key is not null || hoveredMaskClipId is null && hoveredEffectClipId is null)
        {
            ToolTip.SetTip(this, key is null ? null : Localization.Get(key));
        }
    }

    private void RefreshTrackButtonTooltip()
    {
        if (hoveredTrackButtonPosition is { } point)
        {
            UpdateTrackButtonHover(point);
            if (hoveredTrackButtonKey is { } key)
            {
                ToolTip.SetTip(this, Localization.Get(key));
            }
        }
    }

    private void ClearTrackButtonHover()
    {
        if (hoveredTrackButtonKey is not null)
        {
            hoveredTrackButtonPosition = null;
            hoveredTrackButtonKey = null;
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetTip(this, null);
        }
    }
}

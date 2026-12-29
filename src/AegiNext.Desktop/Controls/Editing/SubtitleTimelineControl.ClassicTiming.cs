using AegiNext.Core.Editing;
using AegiNext.Koumori;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private TimelineTimingPreview? timingPreview;

    public bool IsClassicTimingEnabled { get; set; }
    public event EventHandler<TimelineClassicTimingEventArgs>? ClassicTimingRequested;

    /// <summary>Only the display range of the new subtitle is updated, while the track rows, selection, and navigation gestures are retained.</summary>
    public void SetTimingPreview(TimelineTimingPreview? value)
    {
        if (timingPreview == value)
        {
            return;
        }

        var cueChanged = timingPreview?.CueId != value?.CueId;
        timingPreview = value;
        previewDrawing.Dispose();
        previewMarkersSnapshot = null;
        if (cueChanged)
        {
            InvalidateSceneDrawing();
        }
        InvalidateVisual();
    }

    internal bool TryRequestClassicTiming(PointerPressedEventArgs e, bool preserveFocus = false)
    {
        var point = e.GetPosition(this);
        var properties = e.GetCurrentPoint(this).Properties;
        if (!IsClassicTimingEnabled || point.X < HeaderWidth || point.Y < RulerHeight || IsSpeakerRowAt(point.Y) ||
            (!properties.IsLeftButtonPressed && !properties.IsRightButtonPressed) ||
            properties.IsLeftButtonPressed && IsPlaybackRangeClearPoint(point))
        {
            return false;
        }

        if (FindEffectClip(point) is not null || FindKeyframe(point) is not null)
        {
            return false;
        }

        clipPastePointer = point;
        CancelDrag();
        if (!preserveFocus)
        {
            Focus();
        }
        if (TrySetSpeakerBoundary(point, e.KeyModifiers, properties.IsLeftButtonPressed))
        {
            e.Handled = true;
            return true;
        }
        if (selectedCue is { } cueId && cuesById.ContainsKey(cueId))
        {
            CacheSnapBoundaries(selectedLayer?.Id ?? cueId);
            var time = Max(MediaTime.Zero, TimeFromSeconds(ViewStart + (point.X - HeaderWidth) / PixelsPerSecond,
                e.KeyModifiers | KeyModifiers.Alt));
            time = QuantizeEdit(time, e.KeyModifiers);
            var snapping = (IsSnapEnabled != ((e.KeyModifiers & KeyModifiers.Shift) != 0)) &&
                (e.KeyModifiers & KeyModifiers.Alt) == 0;
            var speakerSnapping = ShouldSnapKoumori(e.KeyModifiers, true);
            var ordinary = snapping ? TimelineQuantization.ResolveSnap(time, SubtitleClipSnapBoundaries(speakerSnapping), PixelsPerSecond) : new TimelineSnapResult(time, null);
            FreezeKoumoriBoundaries(selectedLayer?.Id ?? cueId);
            time = speakerSnapping
                ? ResolveFrozenKoumori(time, properties.IsLeftButtonPressed ? KoumoriBoundaryKind.Start : KoumoriBoundaryKind.End,
                    ordinary).Value
                : ordinary.Value;

            ClassicTimingRequested?.Invoke(this, new(cueId, time, properties.IsLeftButtonPressed));
        }

        e.Handled = true;
        return true;
    }

    private ProjectLayer ApplyTimingPreview(ProjectLayer layer) =>
        timingPreview is { } preview && layer.SubtitleId == preview.CueId
            ? LayerAnimationTiming.Retime(layer, preview.Start, preview.End, TimelineEditMode.CROP) : layer;
}

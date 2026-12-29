using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Koumori;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double SPEAKER_ROW_HEIGHT = 24;
    private IReadOnlyList<TimelineSpeakerRow> speakerRows = [];
    private bool areSpeakerRowsVisible;
    private Guid? selectedSpeakerTurn;
    private IReadOnlyList<MediaTime>? speakerClipSnapBoundaries;
    private TimelineSpeakerRow? frozenSpeakerRow;
    private Guid? frozenSpeakerCue;

    internal event EventHandler<TimelineSelectionEventArgs>? SpeakerTurnSelected;

    private double SpeakerRowsHeight => areSpeakerRowsVisible ? speakerRows.Count * SPEAKER_ROW_HEIGHT : 0;
    private double SpeakerRowsTop => AudioTracksY + spectrumTrackHeight + waveformTrackHeight;

    internal void SetSpeakerRows(IReadOnlyList<TimelineSpeakerRow> nextRows, Guid? selection, bool visible, IReadOnlySet<Guid>? selected = null)
    {
        var changedRows = !ReferenceEquals(speakerRows, nextRows);
        var changedVisibility = areSpeakerRowsVisible != visible;
        var selectionChanged = selectedSpeakerTurn != selection ||
            (selected is not null ? !speakerSelection.SetEquals(selected) : speakerSelection.Count > 0);
        if (!changedRows && !changedVisibility && !selectionChanged)
        {
            return;
        }

        if (dragMode == TimelineDragMode.SPEAKER && selectionChanged)
        {
            CancelDrag();
        }
        speakerSelection = selected?.ToHashSet() ?? [];
        if (!visible || selection.HasValue && selected is { Count: 0 })
        {
            SpeakerEditFocus = false;
        }
        speakerRows = nextRows;
        areSpeakerRowsVisible = visible;
        selectedSpeakerTurn = selection;
        if (changedRows || changedVisibility)
        {
            if (HasActiveDrag && !IsSeeking)
            {
                CancelDrag();
            }
            ClearHover();
            DisposeDrawingCaches();
            PublishViewport(viewport, false);
        }
        InvalidateVisual();
    }

    private bool IsSpeakerRowAt(double y) => y >= Math.Max(RulerHeight, SpeakerRowsTop) &&
        y < Math.Min(Bounds.Height, SpeakerRowsTop + SpeakerRowsHeight);

    private void DrawSpeakerRows(DrawingContext context)
    {
        if (!areSpeakerRowsVisible || speakerRows.Count == 0 || Bounds.Width <= HeaderWidth || Bounds.Height <= RulerHeight)
        {
            return;
        }
        var first = Math.Max(0, (int)Math.Floor((RulerHeight - SpeakerRowsTop) / SPEAKER_ROW_HEIGHT));
        var end = Math.Min(speakerRows.Count, (int)Math.Ceiling((Bounds.Height - SpeakerRowsTop) / SPEAKER_ROW_HEIGHT));
        var lastTime = ViewStart + (Bounds.Width - HeaderWidth) / PixelsPerSecond;
        using var clip = context.PushClip(new Rect(0, RulerHeight, Bounds.Width, Bounds.Height - RulerHeight));
        for (var i = first; i < end; i++)
        {
            var row = speakerRows[i];
            var y = SpeakerRowsTop + i * SPEAKER_ROW_HEIGHT;
            var header = new Rect(0, y, HeaderWidth, SPEAKER_ROW_HEIGHT);
            context.DrawRectangle(drawingPalette.Track, null, header);
            context.DrawRectangle(row.Accent, null, new Rect(4, y + 5, 3, SPEAKER_ROW_HEIGHT - 10));
            DrawCenteredText(context, row.Name, header.Deflate(new Thickness(11, 0, 4, 0)), drawingPalette.Foreground, 11);
            context.DrawLine(gridPens.TrackSeparator, new(0, y + SPEAKER_ROW_HEIGHT), new(Bounds.Width, y + SPEAKER_ROW_HEIGHT));
            using var bodyClip = context.PushClip(new Rect(HeaderWidth, y, Bounds.Width - HeaderWidth, SPEAKER_ROW_HEIGHT));
            var visible = speakerDraft.Count == 0 ? row.InRange(ViewStart, lastTime) : row.Turns;
            foreach (var turn in visible)
            {
                var range = speakerDraft.GetValueOrDefault(turn.Id);
                var startX = X(Seconds(range?.Start ?? turn.Start));
                var endX = X(Seconds(range?.End ?? turn.End));
                var left = Math.Max(HeaderWidth, startX);
                var right = Math.Min(Bounds.Width, endX);
                if (right < left)
                {
                    continue;
                }
                var selected = turn.Id == selectedSpeakerTurn || speakerSelection.Contains(turn.Id);
                var block = new Rect(left, y + 2, Math.Max(1, right - left), SPEAKER_ROW_HEIGHT - 4);
                using (context.PushOpacity(turn.NeedsReview ? 0.16 : 0.32))
                {
                    context.DrawRectangle(row.Accent, null, block, 3, 3);
                }
                var border = new Pen(selected ? drawingPalette.Foreground : row.Accent,
                    selected ? 2 : 1, turn.NeedsReview ? DashStyle.Dash : null);
                context.DrawRectangle(null, border, block, 3, 3);
                if (selected && turn.Editable && block.Width >= 12)
                {
                    var inset = SpeakerGripWidth(endX - startX) / 2;
                    if (startX >= HeaderWidth)
                    {
                        DrawSpeakerGrip(context, startX + inset, block.Center.Y);
                    }
                    if (endX <= Bounds.Width)
                    {
                        DrawSpeakerGrip(context, endX - inset, block.Center.Y);
                    }
                }
            }
        }
    }

    private void DrawSpeakerGrip(DrawingContext context, double x, double y)
    {
        context.DrawRectangle(drawingPalette.Surface, null, new Rect(x - 2.5, y - 7, 5, 14), 2, 2);
        context.DrawRectangle(drawingPalette.Foreground, null, new Rect(x - 1.5, y - 6, 3, 12), 1.5, 1.5);
    }

    private TimelineSnapResult ResolveFrozenKoumori(MediaTime value, KoumoriBoundaryKind kind, TimelineSnapResult ordinary)
    {
        if (frozenSpeakerRow is not null)
        {
            return frozenSpeakerRow.ClosestBoundary(value, kind, frozenSpeakerCue) is { } nearest
                ? KoumoriSnapResolver.Resolve(value, kind, [nearest], PixelsPerSecond, KoumoriMaximumSnapMilliseconds, ordinary)
                : ordinary;
        }
        return KoumoriSnapResolver.Resolve(value, kind, frozenKoumoriBoundaries, PixelsPerSecond, KoumoriMaximumSnapMilliseconds, ordinary);
    }

    private Guid? SpeakerOf(Guid layerOrCueId)
    {
        var cueId = layersById.TryGetValue(layerOrCueId, out var layer) ? layer.SubtitleId : layerOrCueId;
        return cueId is { } id ? cuesById.GetValueOrDefault(id)?.SpeakerId : null;
    }

    private IReadOnlyList<MediaTime> SubtitleClipSnapBoundaries(bool speakerSnapping) =>
        speakerSnapping && speakerClipSnapBoundaries is not null ? speakerClipSnapBoundaries : snapBoundaries;
}

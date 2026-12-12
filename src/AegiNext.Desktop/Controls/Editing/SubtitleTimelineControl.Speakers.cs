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

    internal void SetSpeakerRows(IReadOnlyList<TimelineSpeakerRow> rows, Guid? selection, bool visible)
    {
        var changedRows = !ReferenceEquals(speakerRows, rows);
        var changedVisibility = areSpeakerRowsVisible != visible;
        if (!changedRows && !changedVisibility && selectedSpeakerTurn == selection)
        {
            return;
        }

        speakerRows = rows;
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

    private bool TrySelectSpeakerTurn(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(this);
        if (!IsSpeakerRowAt(point.Y))
        {
            return false;
        }
        if (point.X >= HeaderWidth && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var row = speakerRows[(int)((point.Y - SpeakerRowsTop) / SPEAKER_ROW_HEIGHT)];
            var time = ViewStart + (point.X - HeaderWidth) / PixelsPerSecond;
            var turn = row.InRange(time, Math.BitIncrement(time)).LastOrDefault();
            if (turn is not null)
            {
                Focus();
                SpeakerTurnSelected?.Invoke(this, new(turn.Id));
            }
        }
        e.Handled = true;
        return true;
    }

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
            foreach (var turn in row.InRange(ViewStart, lastTime))
            {
                var left = Math.Max(HeaderWidth, X(Seconds(turn.Start)));
                var right = Math.Min(Bounds.Width, X(Seconds(turn.End)));
                var block = new Rect(left, y + 2, Math.Max(1, right - left), SPEAKER_ROW_HEIGHT - 4);
                using (context.PushOpacity(turn.NeedsReview ? 0.16 : 0.32))
                {
                    context.DrawRectangle(row.Accent, null, block, 3, 3);
                }
                var border = new Pen(turn.Id == selectedSpeakerTurn ? drawingPalette.Foreground : row.Accent,
                    turn.Id == selectedSpeakerTurn ? 2 : 1, turn.NeedsReview ? DashStyle.Dash : null);
                context.DrawRectangle(null, border, block, 3, 3);
                if (block.Width > 26 && turn.Text.Length > 0)
                {
                    DrawCenteredText(context, turn.Text, block.Deflate(new Thickness(5, 0)), drawingPalette.Foreground, 11);
                }
            }
        }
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

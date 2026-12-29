using AegiNext.Core.Timing;
using AegiNext.Koumori;
using Avalonia;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private HashSet<Guid> speakerSelection = [];
    private TimelineSpeakerTurn[] movingTurns = [];
    private TimelineSpeakerTurn? speakerAnchor;
    private TimelineSpeakerTurn? speakerPartner;
    private Dictionary<Guid, MediaTimeRange> speakerDraft = [];
    private double speakerPressX;
    private int speakerEdge;
    internal bool SpeakerEditFocus { get; private set; }
    internal event Action<IReadOnlyDictionary<Guid, MediaTimeRange>>? SpeakerTimingRequested;
    internal event Action<Guid?, MediaTime>? SpeakerMenuRequested;

    private static double SpeakerGripWidth(double width) => Math.Min(9, width / 3);

    // Use the same hit for hover and press. The painted outline straddles the point
    // where the time interval ends, so include a small margin into empty space.
    private (TimelineSpeakerTurn? Turn, int Edge) HitSpeakerTurn(TimelineSpeakerRow row, double x)
    {
        const double margin = 5;
        var time = ViewStart + (x - HeaderWidth) / PixelsPerSecond;
        var radius = (margin + 0.5) / PixelsPerSecond;
        TimelineSpeakerTurn? inside = null;
        TimelineSpeakerTurn? outside = null;
        var insideEdge = 0;
        var outsideEdge = 0;
        var nearest = double.PositiveInfinity;
        foreach (var turn in row.InRange(time - radius, time + radius))
        {
            var left = X(Seconds(turn.Start));
            var right = X(Seconds(turn.End));
            var start = x - left <= right - x;
            var boundary = start ? left : right;
            var distance = Math.Abs(x - boundary);
            var edge = start ? -1 : 1;
            var usable = turn.Editable && boundary >= HeaderWidth && boundary <= Bounds.Width;
            if (x >= left && x < right)
            {
                inside = turn;
                insideEdge = usable && distance <= SpeakerGripWidth(right - left) ? edge : 0;
            }
            else if (usable && distance <= margin && distance < nearest)
            {
                nearest = distance;
                outside = turn;
                outsideEdge = edge;
            }
            // At a shared boundary keep the selected side. Moving inside either
            // neighbour still allows that side to be picked independently.
            if (usable && distance < 0.5 && turn.Id == selectedSpeakerTurn)
            {
                return (turn, edge);
            }
        }
        return inside is not null ? (inside, insideEdge) : (outside, outsideEdge);
    }

    private bool UpdateSpeakerCursor(Point point)
    {
        if (dragMode != TimelineDragMode.NONE || !IsSpeakerRowAt(point.Y) || point.X < HeaderWidth)
        {
            return false;
        }
        var row = speakerRows[(int)((point.Y - SpeakerRowsTop) / SPEAKER_ROW_HEIGHT)];
        var (turn, edge) = HitSpeakerTurn(row, point.X);
        Cursor = turn?.Editable != true ? null : edge == 0 ? effectMoveCursor : resizeCursor;
        return true;
    }

    private bool TrySelectSpeakerTurn(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(this);
        if (!IsSpeakerRowAt(point.Y))
        {
            if (!IsClassicTimingEnabled || point.X < HeaderWidth || point.Y < RulerHeight ||
                RowAt(point.Y) is { } track && ContextClipAt(point, track) is not null)
            {
                SpeakerEditFocus = false;
            }
            return false;
        }
        e.Handled = true;
        var buttons = e.GetCurrentPoint(this).Properties;
        if (point.X < HeaderWidth || !buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed)
        {
            return true;
        }
        var row = speakerRows[(int)((point.Y - SpeakerRowsTop) / SPEAKER_ROW_HEIGHT)];
        var time = ViewStart + (point.X - HeaderWidth) / PixelsPerSecond;
        var (turn, edge) = HitSpeakerTurn(row, point.X);
        Focus();
        CancelDrag();
        SpeakerEditFocus = turn?.Editable == true || turn is null && buttons.IsRightButtonPressed;
        if (turn is not null)
        {
            var extend = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Shift)) != 0;
            var ids = new HashSet<Guid> { turn.Id };
            if (turn.Editable && (extend || speakerSelection.Contains(turn.Id)))
            {
                ids.UnionWith(speakerSelection);
                if (extend && speakerSelection.Contains(turn.Id) && ids.Count > 1)
                {
                    ids.Remove(turn.Id);
                }
            }
            SpeakerTurnSelected?.Invoke(this, new(ids.Contains(turn.Id) ? turn.Id : ids.First(), ids.ToArray()));
            if (turn.Editable && buttons.IsLeftButtonPressed && !extend && speakerSelection.Contains(turn.Id))
            {
                BeginSpeakerDrag(e, row, turn, point, edge);
            }
        }
        if (buttons.IsRightButtonPressed)
        {
            SpeakerMenuRequested?.Invoke(turn?.Id, TimeFromSeconds(time, KeyModifiers.Alt));
        }
        return true;
    }

    private void BeginSpeakerDrag(PointerPressedEventArgs e, TimelineSpeakerRow row, TimelineSpeakerTurn turn, Point point, int edge)
    {
        speakerEdge = edge;
        Cursor = edge == 0 ? effectMoveCursor : resizeCursor;
        if (speakerEdge != 0 && speakerSelection.Count == 2)
        {
            speakerPartner = row.Turns.FirstOrDefault(t => t.Id != turn.Id && speakerSelection.Contains(t.Id) &&
                (speakerEdge < 0 ? t.End == turn.Start : t.Start == turn.End));
        }
        speakerPressX = point.X;
        speakerAnchor = turn;
        movingTurns = speakerRows.SelectMany(r => r.Turns).Where(t => speakerSelection.Contains(t.Id)).ToArray();
        CacheSpeakerBoundaries();
        dragMode = TimelineDragMode.SPEAKER;
        capturedPointer = e.Pointer;
        e.Pointer.Capture(this);
    }

    private void CacheSpeakerBoundaries()
    {
        CacheSnapBoundaries(Guid.Empty);
        snapBoundaries = snapBoundaries.Concat(speakerRows.SelectMany(r => r.Turns)
            .Where(t => !speakerSelection.Contains(t.Id)).SelectMany(t => new[] { t.Start, t.End })).Distinct().Order().ToArray();
        frozenSpeakerRow = null;
        frozenKoumoriBoundaries = KoumoriBoundaries.ToArray();
    }

    private void UpdateSpeakerDrag(Point point, KeyModifiers modifiers)
    {
        if (speakerAnchor is not { } turn)
        {
            return;
        }
        speakerDraft = [];
        InvalidateVisual();
        if (Math.Abs(point.X - speakerPressX) < 2)
        {
            return;
        }
        var offset = TimeFromSeconds((point.X - speakerPressX) / PixelsPerSecond, KeyModifiers.Alt);
        if (speakerEdge == 0)
        {
            var left = SnapSubtitleEdge(turn.Start + offset, modifiers, KoumoriBoundaryKind.Start) - turn.Start;
            var leftSnap = snapTarget;
            var right = SnapSubtitleEdge(turn.End + offset, modifiers, KoumoriBoundaryKind.End) - turn.End;
            var useLeft = snapTarget is null || leftSnap is not null &&
                Math.Abs(Seconds(left - offset)) <= Math.Abs(Seconds(right - offset));
            var delta = useLeft ? left : right;
            if (useLeft)
            {
                snapTarget = leftSnap;
            }
            foreach (var t in movingTurns)
            {
                speakerDraft[t.Id] = new(t.Start + delta, t.End + delta);
            }
            return;
        }
        var first = speakerEdge < 0;
        var boundary = SnapSubtitleEdge((first ? turn.Start : turn.End) + offset, modifiers,
            first ? KoumoriBoundaryKind.Start : KoumoriBoundaryKind.End);
        if ((first ? boundary >= turn.End : boundary <= turn.Start) ||
            speakerPartner is { } adjacent && (first ? boundary <= adjacent.Start : boundary >= adjacent.End))
        {
            return;
        }
        speakerDraft[turn.Id] = first ? new(boundary, turn.End) : new(turn.Start, boundary);
        if (speakerPartner is { } partner)
        {
            speakerDraft[partner.Id] = first ? new(partner.Start, boundary) : new(boundary, partner.End);
        }
    }

    private bool TrySetSpeakerBoundary(Point point, KeyModifiers modifiers, bool first)
    {
        if (!SpeakerEditFocus || selectedSpeakerTurn is not { } id ||
            speakerRows.SelectMany(r => r.Turns).FirstOrDefault(t => t.Id == id && t.Editable) is not { } turn)
        {
            return false;
        }
        CacheSpeakerBoundaries();
        var value = TimeFromSeconds(ViewStart + (point.X - HeaderWidth) / PixelsPerSecond, KeyModifiers.Alt);
        var edge = SnapSubtitleEdge(value, modifiers, first ? KoumoriBoundaryKind.Start : KoumoriBoundaryKind.End);
        var other = first ? turn.End : turn.Start;
        if (edge != other)
        {
            SpeakerTimingRequested?.Invoke(new Dictionary<Guid, MediaTimeRange>
            {
                [id] = edge < other ? new(edge, other) : new(other, edge)
            });
        }
        return true;
    }
}

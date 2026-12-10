using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Koumori;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private IReadOnlyList<KoumoriBoundary> frozenKoumoriBoundaries = [];
    public bool IsKoumoriAvailable { get; set; }
    public bool IsKoumoriSnapEnabled { get; set; }
    public int KoumoriMaximumSnapMilliseconds { get; set; } = 250;
    public IReadOnlyList<KoumoriBoundary> KoumoriBoundaries { get; set; } = [];

    private void FreezeKoumoriBoundaries(Guid id)
    {
        frozenSpeakerCue = layersById.TryGetValue(id, out var layer) ? layer.SubtitleId : id;
        var line = frozenSpeakerCue is { } cue ? cuesById.GetValueOrDefault(cue) : null;
        frozenSpeakerRow = line?.SpeakerId is { } speakerId ? speakerRows.FirstOrDefault(row => row.Id == speakerId) : null;
        frozenKoumoriBoundaries = line is { SpeakerId: null } ? KoumoriBoundaries.ToArray() : [];
    }

    private bool ShouldSnapKoumori(KeyModifiers modifiers, bool classic = false) => IsKoumoriAvailable &&
        (IsKoumoriSnapEnabled != (classic && (modifiers & KeyModifiers.Shift) != 0)) &&
        (modifiers & KeyModifiers.Alt) == 0;

    private MediaTime SnapSubtitleEdge(MediaTime value, KeyModifiers modifiers, KoumoriBoundaryKind kind)
    {
        var quantized = QuantizeEdit(value, modifiers);
        var speakerSnapping = ShouldSnapKoumori(modifiers);
        var ordinary = ShouldSnap(modifiers)
            ? TimelineQuantization.ResolveSnap(quantized, SubtitleClipSnapBoundaries(speakerSnapping), PixelsPerSecond, position)
            : new TimelineSnapResult(quantized, null);
        var snap = speakerSnapping
            ? ResolveFrozenKoumori(quantized, kind, ordinary) : ordinary;
        snapTarget = snap.Boundary;
        return snap.Value;
    }

    private TimelineSnapResult SnapSubtitleMove(MediaTime start, MediaTime end, KeyModifiers modifiers)
    {
        var speakerSnapping = ShouldSnapKoumori(modifiers);
        var ordinary = ShouldSnap(modifiers)
            ? TimelineQuantization.ResolveSnapOffset(start, end, SubtitleClipSnapBoundaries(speakerSnapping), PixelsPerSecond, position)
            : new TimelineSnapResult(MediaTime.Zero, null);
        if (!speakerSnapping)
        {
            return ordinary;
        }
        var startSnap = ResolveFrozenKoumori(start, KoumoriBoundaryKind.Start, new(start + ordinary.Value, ordinary.Boundary));
        var endSnap = ResolveFrozenKoumori(end, KoumoriBoundaryKind.End, new(end + ordinary.Value, ordinary.Boundary));
        var startDistance = startSnap.Boundary.HasValue ? Math.Abs(Seconds(startSnap.Value - start)) : double.PositiveInfinity;
        var endDistance = endSnap.Boundary.HasValue ? Math.Abs(Seconds(endSnap.Value - end)) : double.PositiveInfinity;
        return startDistance <= endDistance
            ? new(startSnap.Value - start, startSnap.Boundary)
            : new(endSnap.Value - end, endSnap.Boundary);
    }
}

using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using Avalonia.Media;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed class SpeakerResultRow(TimelineSpeakerRow speaker, TimelineSpeakerTurn turn)
{
    internal TimelineSpeakerTurn Turn { get; } = turn;
    internal Guid SpeakerId => speaker.Id;

    public Guid Id => Turn.Id;
    public string SpeakerName => speaker.Name;
    public IBrush Accent => speaker.Accent;
    public string Text => Turn.Text;
    public bool NeedsReview => Turn.NeedsReview;
    public string StartText { get; } = TimelineTimeText.Format(turn.Start);
    public string RangeText => $"{StartText} – {TimelineTimeText.Format(Turn.End)}";
}

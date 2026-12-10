using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Workspace;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed class SpeakerTimelineSnapshot
{
    internal SpeakerTimelineSnapshot(ProjectDocument document, SpeakerAnalysisPreview? analysis)
    {
        Analysis = analysis;
        if (document.Speakers.IsDefaultOrEmpty && analysis is null)
        {
            return;
        }
        Turns = analysis?.Turns.ToDictionary(turn => turn.Id) ?? [];
        Speakers = document.Speakers.Concat(analysis?.Speakers ?? []).DistinctBy(speaker => speaker.Id).ToArray();
        Saved = document.Subtitles.Where(line => line.SpeakerId.HasValue || Turns.ContainsKey(line.Id)).ToDictionary(line => line.Id);
        var groups = Saved.Values.Select(line => (Speaker: line.SpeakerId ?? Guid.Empty,
                Turn: new TimelineSpeakerTurn(line.Id, line.Start, line.End, line.Text, false)))
            .Concat(Turns.Values.Where(turn => !Saved.ContainsKey(turn.Id)).Select(turn => (Speaker: turn.SpeakerId,
                Turn: new TimelineSpeakerTurn(turn.Id, turn.Start, turn.End, turn.Text, turn.NeedsReview))))
            .ToLookup(item => item.Speaker, item => item.Turn);
        var rows = Speakers.Where(speaker => groups.Contains(speaker.Id))
            .Select(speaker => new TimelineSpeakerRow(speaker.Id, speaker.Name, speaker.Color, groups[speaker.Id])).ToList();
        if (groups.Contains(Guid.Empty))
        {
            rows.Add(new(Guid.Empty, Localization.Get("Workbench.SpeakerUnassigned"), "#8491A4", groups[Guid.Empty]));
        }
        Rows = rows;
    }

    internal SpeakerAnalysisPreview? Analysis { get; }
    internal Dictionary<Guid, SubtitleLine> Saved { get; } = [];
    internal Dictionary<Guid, SpeakerTurnPreview> Turns { get; } = [];
    internal IReadOnlyList<ProjectSpeaker> Speakers { get; } = [];
    internal IReadOnlyList<TimelineSpeakerRow> Rows { get; } = [];

    internal bool MatchesOriginalAudio(SpeakerTurnPreview turn) => !Saved.TryGetValue(turn.Id, out var line) ||
        line.SpeakerId == turn.SpeakerId && line.Start == turn.Start && line.End == turn.End;

    internal bool CanGenerate(TimelineSpeakerTurn turn) => !Saved.ContainsKey(turn.Id) && Turns.ContainsKey(turn.Id) &&
        !turn.NeedsReview && !string.IsNullOrWhiteSpace(turn.Text);
}

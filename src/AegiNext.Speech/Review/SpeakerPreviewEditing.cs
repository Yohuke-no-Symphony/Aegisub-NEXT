using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Speech;

/// <summary>Non-destructive edits to an analysis. All times remain on the absolute project clock.</summary>
public static class SpeakerPreviewEditing
{
    public static SpeakerAnalysisPreview Retiming(SpeakerAnalysisPreview preview,
        IReadOnlyDictionary<Guid, MediaTimeRange> changes, string? text = null)
    {
        if (text is not null)
        {
            ProjectValidator.ValidateText(text);
        }
        var found = 0;
        var turns = preview.Turns.Select(turn =>
        {
            if (!changes.TryGetValue(turn.Id, out var time))
            {
                return turn;
            }
            found++;
            var next = Retime(turn, time.Start, time.End);
            return text is null ? next : next with { Text = text };
        }).ToArray();
        if (found != changes.Count || text is not null && found != 1)
        {
            throw new ArgumentException(nameof(changes));
        }
        return Replace(preview, turns);
    }

    public static SpeakerAnalysisPreview Split(SpeakerAnalysisPreview preview, Guid id, MediaTime point)
    {
        var turn = preview.Turns.Single(t => t.Id == id);
        var left = Retime(turn, turn.Start, point);
        var right = Retime(turn, point, turn.End) with { Id = Guid.NewGuid() };
        return Replace(preview, preview.Turns.Where(t => t.Id != id).Append(left).Append(right));
    }

    public static SpeakerAnalysisPreview Merge(SpeakerAnalysisPreview preview, IReadOnlySet<Guid> ids)
    {
        var selected = preview.Turns.Where(t => ids.Contains(t.Id)).OrderBy(t => t.Start).ToArray();
        if (selected.Length < 2 || selected.Length != ids.Count)
        {
            throw new ArgumentException(nameof(ids));
        }
        var first = selected[0];
        var last = selected[^1];
        if (selected.Any(turn => turn.SpeakerId != first.SpeakerId) ||
            selected.Zip(selected.Skip(1)).Any(pair => pair.First.End > pair.Second.Start) ||
            preview.Turns.Any(t => !ids.Contains(t.Id) && t.SpeakerId == first.SpeakerId &&
                t.Start < last.End && t.End > first.Start))
        {
            throw new ArgumentException(nameof(ids));
        }
        var combined = Retime(first, first.Start, last.End) with
        {
            Text = string.Join("\n", selected.Select(t => t.Text).Where(t => t.Length > 0)),
            IsOverlap = selected.Any(t => t.IsOverlap),
            IsIndividuallyReviewed = selected.Any(t => t.IsIndividuallyReviewed),
            GroupId = null, IdentityId = null,
            ReviewReason = selected.Select(t => t.ReviewReason).FirstOrDefault(reason => reason is not null)
        };
        ProjectValidator.ValidateText(combined.Text);
        return Replace(preview, preview.Turns.Where(t => !ids.Contains(t.Id)).Append(combined));
    }

    public static SpeakerAnalysisPreview Paste(SpeakerAnalysisPreview preview, IReadOnlyList<SpeakerTurnPreview> copies,
        MediaTime position)
    {
        var delta = position - copies.Min(t => t.Start);
        return Replace(preview, preview.Turns.Concat(copies.Select(t => Retime(t, t.Start + delta, t.End + delta)
            with { Id = Guid.NewGuid(), GroupId = null, IdentityId = null })));
    }

    private static SpeakerTurnPreview Retime(SpeakerTurnPreview turn, MediaTime start, MediaTime end)
    {
        if (start == turn.Start && end == turn.End)
        {
            return turn;
        }
        // Scores, stems and group votes belong to the original samples only.
        var revised = new SpeakerTurnPreview(turn.Id, turn.SpeakerId, start, end, turn.Text,
            turn.IsOverlap, turn.ReviewReason, false, turn.SourceIndex)
        {
            TimingEdited = true, TimingReason = "manual", IdentitySource = turn.IdentitySource,
            IsIndividuallyReviewed = turn.IsIndividuallyReviewed
        };
        return revised.IsIndividuallyReviewed && revised.ReviewReason == "speaker_fragment" && !revised.IsTooShort
            ? revised with { ReviewReason = null } : revised;
    }

    private static SpeakerAnalysisPreview Replace(SpeakerAnalysisPreview preview, IEnumerable<SpeakerTurnPreview> source)
    {
        var turns = source.OrderBy(t => t.Start).ThenBy(t => t.End).ToArray();
        if (turns.Any(t => t.TimingEdited && (t.Start < preview.Start || t.End > preview.End || t.End - t.Start < new MediaTime(1, 1000))))
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        return preview with { Turns = turns };
    }
}

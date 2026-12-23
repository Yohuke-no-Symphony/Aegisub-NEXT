using AegiNext.Core.Projects;

namespace AegiNext.Speech;

public static class SpeakerReview
{
    public static (SpeakerTurnPreview[] Turns, int Updated, int Matched) AssignGroup(
        SpeakerAnalysisPreview preview, Guid? groupId, Guid? identityId, ProjectSpeaker role, IReadOnlySet<Guid> saved)
    {
        if (groupId.HasValue == identityId.HasValue)
        {
            throw new ArgumentException("Choose exactly one group or identity.");
        }
        var matched = 0;
        var count = 0;
        var turns = preview.Turns.Select(turn =>
        {
            if (groupId.HasValue ? turn.GroupId != groupId : turn.IdentityId != identityId)
            {
                return turn;
            }

            matched++;
            if (!turn.CanAssignGroup(role.Id) || saved.Contains(turn.Id) ||
                (turn.CanApply && turn.SpeakerId == role.Id))
            {
                return turn;
            }

            var changed = turn.Assign(role.Id, individual: false);
            if (changed != turn)
            {
                count++;
            }
            return changed;
        }).ToArray();
        return (turns, count, matched);
    }

    public static SubtitleLine[]? SelectSubtitles(SpeakerAnalysisPreview preview, IReadOnlyCollection<Guid>? turnIds)
    {
        var requested = turnIds?.ToHashSet();
        var turns = preview.Turns.Where(turn => requested is null || requested.Contains(turn.Id)).ToArray();
        if (requested is not null && (turns.Length != requested.Count || turns.Any(turn => !turn.CanApply)))
        {
            return null;
        }
        var lines = turns.Where(turn => turn.CanApply).Select(turn =>
            new SubtitleLine { Id = turn.Id, Start = turn.Start, End = turn.End, Text = turn.Text, SpeakerId = turn.SpeakerId }).ToArray();
        return lines;
    }
}

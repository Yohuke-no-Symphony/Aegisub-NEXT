using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Workspace;

internal sealed record SpeakerTurnPreview(Guid Id, Guid SpeakerId, MediaTime Start, MediaTime End, string Text,
    bool IsOverlap, string? ReviewReason, bool HasTargetAudio, int SourceIndex, double? VoiceMatchScore = null)
{
    internal bool NeedsReview => ReviewReason is not null || SpeakerId == Guid.Empty;
}

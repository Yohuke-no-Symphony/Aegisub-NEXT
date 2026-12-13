namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerSampleEvidence(Guid RoleId, int SampleIndex, double Score, double? PeerScore);

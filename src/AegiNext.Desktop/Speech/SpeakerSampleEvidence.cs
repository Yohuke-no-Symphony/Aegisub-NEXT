namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerSampleEvidence(Guid RoleId, int SampleIndex, double Score, double? PeerScore,
    string Source = "sample", Guid? ModelVersionId = null, bool HasOriginalAudio = true, bool IsCompatible = true);

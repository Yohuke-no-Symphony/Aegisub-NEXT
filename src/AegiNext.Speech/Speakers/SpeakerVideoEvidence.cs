namespace AegiNext.Speech;

public sealed record SpeakerVideoEvidence(int GroupIndex, Guid RoleId, double Score, int SupportingClips,
    double? CombinedLibraryScore = null);

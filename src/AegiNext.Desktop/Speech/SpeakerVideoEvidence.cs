namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerVideoEvidence(int GroupIndex, Guid RoleId, double Score, int SupportingClips,
    double? CombinedLibraryScore = null);

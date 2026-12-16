namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerMatchCandidate(Guid RoleId, string Name, double Score, double BestSampleScore,
    int SupportingSamples, int SampleCount, int SupportingClips = 0, string Source = "sample", Guid? ModelVersionId = null,
    bool IsCompatible = true);

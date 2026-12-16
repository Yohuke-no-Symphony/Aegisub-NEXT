using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

/// <summary>Training summary containing only content fingerprints and aggregate recording statistics.</summary>
public sealed record SpeakerVoiceModelMetadata(DateTimeOffset CreatedAtUtc, int SampleCount, MediaTime Duration,
    string SampleFingerprint, string LibraryFingerprint, double? Consistency);

using AegiNext.Core.Projects;
using AegiNext.Desktop.Speech;
using AegiNext.Core.Timing;
using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Koumori;

internal sealed record KoumoriPreview(ProjectDocument Document, long Generation, long MediaEpoch,
    string MediaPath, MediaTime Origin, MediaTime Duration, string ModelDirectory, string ModelIdentity, long FileLength, DateTime LastWriteTimeUtc, KoumoriAnalysisResult Result)
{
    internal Guid ResultId { get; } = Guid.NewGuid();
    internal InferenceBackend? BackendPreference { get; init; }
    internal SpeakerFrameCoverage? Coverage { get; init; }
    internal bool ReusedTiming { get; init; }
}

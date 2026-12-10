using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisRequest(string MediaPath, int AudioStreamIndex, MediaTime MediaOrigin,
    MediaTimeRange Range, SpeakerAnalysisModels Models, IReadOnlyList<SpeakerVoiceReference> References,
    Func<string, MediaTimeRange, CancellationToken, Task<IReadOnlyList<SpeakerRecognizedSegment>>>? Transcribe,
    string? KoumoriModelDirectory, string ScratchDirectory, IProgress<double>? Progress = null)
{
    internal IReadOnlyList<Guid>? TargetRoleIds { get; init; }
    internal int? MaximumSnapMilliseconds { get; init; }
}

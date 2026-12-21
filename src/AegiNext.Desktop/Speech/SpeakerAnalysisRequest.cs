using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisRequest(string MediaPath, int AudioStreamIndex, MediaTime MediaOrigin,
    MediaTimeRange Range, SpeakerAnalysisModels Models, IReadOnlyList<SpeakerVoiceReference> References,
    string? KoumoriModelDirectory, string ScratchDirectory,
    Action<AegiTaskProgress> ReportProgress)
{
    internal SpeakerVoiceSnapshot? VoiceSnapshot { get; init; }
    internal InferenceBackend? SpeakerBackend { get; init; }
    internal InferenceBackend? KoumoriBackend { get; init; }
    internal MediaTime? MediaDuration { get; init; }
    internal IReadOnlyList<Guid>? TargetRoleIds { get; init; }
    internal int? MaximumSnapMilliseconds { get; init; }
    internal IReadOnlyList<KoumoriAnalysisRange>? PrecomputedRanges { get; init; }
}

using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisRequest(string MediaPath, int AudioStreamIndex, MediaTime MediaOrigin,
    MediaTimeRange Range, SpeakerAnalysisModels Models, IReadOnlyList<SpeakerVoiceReference> References,
    SpeakerWhisperTranscription? Transcriber, string? KoumoriModelDirectory, string ScratchDirectory,
    Action<AegiTaskProgress> ReportProgress)
{
    internal IReadOnlyList<Guid>? TargetRoleIds { get; init; }
    internal int? MaximumSnapMilliseconds { get; init; }
}

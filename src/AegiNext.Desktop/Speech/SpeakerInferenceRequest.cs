using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerInferenceRequest(SpeakerAnalysisModels Models, IReadOnlyList<SpeakerVoiceReference> References,
    IReadOnlyList<Guid>? TargetRoleIds = null, IReadOnlyList<KoumoriAnalysisRange>? Sentences = null);

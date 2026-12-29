using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Speech;

public sealed record SpeakerInferenceRequest(SpeakerAnalysisModels Models, IReadOnlyList<SpeakerVoiceReference> References,
    IReadOnlyList<SpeakerVoiceTemplate>? Templates = null, Dictionary<string, float[]>? Cached = null,
    bool Training = false, InferenceBackend? Backend = null)
{
    public bool Nemotron { get; init; }
    public NemotronMixturePlan? Mixtures { get; init; }
    public IReadOnlyList<KoumoriAnalysisRange>? CamWindows { get; init; }

    public void ValidateStep()
    {
        var count = (Training ? 1 : 0) + (Nemotron ? 1 : 0) + (Mixtures is null ? 0 : 1) + (CamWindows is null ? 0 : 1);
        if (count != 1)
        {
            throw new InvalidDataException("Specify exactly one speaker task: enrollment, Nemotron, CAM++ windows or SOND.");
        }
    }
}

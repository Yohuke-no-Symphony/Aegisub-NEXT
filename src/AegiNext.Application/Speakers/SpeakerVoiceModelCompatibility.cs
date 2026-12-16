namespace AegiNext.Application.Speakers;

/// <summary>Identifies the extractor and the signal processing contract used to train a role.</summary>
public sealed record SpeakerVoiceModelCompatibility(string ModelId, string ModelSha256, int Dimension,
    int AlgorithmVersion = 1, int PreprocessingVersion = 1, int NormalizationVersion = 1, int ExtractionVersion = 1)
{
    public bool IsSupported => AlgorithmVersion == 1 && PreprocessingVersion == 1 && NormalizationVersion == 1 && ExtractionVersion == 1;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(ModelId) || ModelId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.') ||
            Dimension <= 0 || AlgorithmVersion <= 0 || PreprocessingVersion <= 0 || NormalizationVersion <= 0 || ExtractionVersion <= 0)
        {
            throw new InvalidDataException("The voice model compatibility metadata is invalid.");
        }
        SpeakerVoiceModelStore.RequireDigest(ModelSha256);
    }
}

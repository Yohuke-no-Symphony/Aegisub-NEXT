namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerRecognitionPolicy(double Recognition, double Suggestion, double GroupSimilarity)
{
    internal const double ROLE_MARGIN = 0.10;
    internal const double STEM_MARGIN = 0.08;
    internal const double STEM_MATCH = 0.55;
    internal const double STEM_MINIMUM = 0.35;
    internal const long MINIMUM_EVIDENCE = 3 * SpeakerWaveFile.SAMPLE_RATE;
    internal const long RELIABLE_OVERLAP = SpeakerWaveFile.SAMPLE_RATE / 2;

    internal static SpeakerRecognitionPolicy ForModel(string? modelId) =>
        modelId == "campplus-zh-en" ? new(0.70, 0.60, 0.70) : new(0.65, 0.50, 0.65);
}

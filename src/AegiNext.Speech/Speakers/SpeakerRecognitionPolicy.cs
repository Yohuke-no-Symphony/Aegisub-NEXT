namespace AegiNext.Speech;

public sealed record SpeakerRecognitionPolicy(double Recognition, double Suggestion, double GroupSimilarity)
{
    public const double ROLE_MARGIN = 0.10;
    public const double STEM_MARGIN = 0.08;
    public const double STEM_MATCH = 0.55;
    public const double STEM_MINIMUM = 0.35;
    public const long MINIMUM_EVIDENCE = 3 * SpeakerWaveFile.SAMPLE_RATE;
    public const long RELIABLE_OVERLAP = SpeakerWaveFile.SAMPLE_RATE / 2;

    public static SpeakerRecognitionPolicy ForModel(string? modelId) =>
        modelId == "campplus-zh-en" ? new(0.70, 0.60, 0.70) : new(0.65, 0.50, 0.65);
}

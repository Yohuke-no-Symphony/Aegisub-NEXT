using AegiNext.Core.Timing;

namespace AegiNext.Speech;

public sealed record SpeechSegment(long StartTimeUs, long EndTimeUs, string Text)
{
    private const double LOW_TOKEN_LOGPROB = -1;
    private const int SHORT_CONTEXT_SECONDS = 3;

    public IReadOnlyList<SpeechToken>? Tokens { get; init; }
    public double? AvgTokenLogprob { get; init; }
    public bool NeedsReview => ReviewReasons.Count != 0;
    public IReadOnlyList<string> ReviewReasons { get; init; } = [];

    public static SpeechSegment Create(long start, long end, string text, IReadOnlyList<SpeechToken> tokens, MediaTime context)
    {
        var missing = tokens.Count == 0;
        var zero = false;
        var sum = 0d;
        foreach (var token in tokens)
        {
            if (token.Probability is not { } probability)
            {
                missing = true;
            }
            else if (probability == 0)
            {
                zero = true;
            }
            else
            {
                sum += Math.Log(probability);
            }
        }

        double? average = missing || zero ? null : sum / tokens.Count;
        var reasons = new List<string>();
        if (zero || average < LOW_TOKEN_LOGPROB)
        {
            reasons.Add("low_token_probability");
        }
        if (context < new MediaTime(SHORT_CONTEXT_SECONDS))
        {
            reasons.Add("short_context");
        }
        if (missing)
        {
            reasons.Add("probability_unavailable");
        }

        return new(start, end, text) { Tokens = tokens, AvgTokenLogprob = average, ReviewReasons = reasons };
    }
}

using AegiNext.Inference;

namespace AegiNext.Speech;

public sealed record TranscriptionRequest(WhisperModel Model, string Language, long StartTimeUs, long EndTimeUs,
    InferenceBackend? Backend = null)
{
    public static bool IsValidLanguage(string language) => language == "auto" ||
        language.Length is 2 or 3 && language.All(char.IsAsciiLetterLower);

    public static bool SupportsLanguage(WhisperModel model, string language) =>
        IsValidLanguage(language) && (!model.EnglishOnly || language is "auto" or "en");

    public void Validate()
    {
        if (StartTimeUs < 0 || EndTimeUs <= StartTimeUs)
        {
            throw new ArgumentOutOfRangeException(nameof(EndTimeUs));
        }
        if (!SupportsLanguage(Model, Language))
        {
            throw new ArgumentException("Unsupported transcription language.", nameof(Language));
        }
    }

    public string MatchText(IEnumerable<SpeechSegment> segments)
    {
        Validate();
        var words = new List<string>();
        foreach (var segment in segments.OrderBy(segment => segment.StartTimeUs))
        {
            if (segment.StartTimeUs >= EndTimeUs || segment.EndTimeUs <= StartTimeUs)
            {
                continue;
            }
            if (segment.Tokens is { Count: > 0 } tokens && tokens.All(item => item.StartTimeUs.HasValue && item.EndTimeUs.HasValue))
            {
                words.AddRange(tokens.Where(item => ContainsCenter(item.StartTimeUs!.Value, item.EndTimeUs!.Value))
                    .Select(item => item.Text));
            }
            else if (ContainsCenter(segment.StartTimeUs, segment.EndTimeUs))
            {
                words.Add(segment.Text);
            }
        }
        return string.Concat(words).Trim();
    }

    private bool ContainsCenter(long start, long end)
    {
        var center = start + (end - start) / 2;
        return center >= StartTimeUs && center < EndTimeUs;
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerInferenceProgress(string Stage, long Completed, long Total)
{
    private const string PREFIX = "aeginext-speaker-progress";
    internal const string LOAD_MODELS = "SpeechAnalysis.ProgressLoadModels";
    internal const string DIARIZE = SpeakerInferencePipeline.DIARIZE;
    internal const string REFERENCES = SpeakerInferencePipeline.REFERENCES;
    internal const string EXTRACT = SpeakerInferencePipeline.EXTRACT;
    internal const string REVIEW = SpeakerInferencePipeline.REVIEW;

    internal string ToProtocolLine() => string.Create(CultureInfo.InvariantCulture, $"{PREFIX}\t{Stage}\t{Completed}\t{Total}");

    internal static bool TryParse(string line, [NotNullWhen(true)] out SpeakerInferenceProgress? value)
    {
        value = null;
        if (!line.StartsWith(PREFIX + "\t", StringComparison.Ordinal) ||
            line.Split('\t', 5) is not [PREFIX, var stage, var completedText, var totalText] ||
            stage is not (LOAD_MODELS or DIARIZE or REFERENCES or EXTRACT or REVIEW) ||
            !long.TryParse(completedText, NumberStyles.None, CultureInfo.InvariantCulture, out var completed) ||
            !long.TryParse(totalText, NumberStyles.None, CultureInfo.InvariantCulture, out var total) ||
            completed > total)
        {
            return false;
        }

        value = new(stage, completed, total);
        return true;
    }
}

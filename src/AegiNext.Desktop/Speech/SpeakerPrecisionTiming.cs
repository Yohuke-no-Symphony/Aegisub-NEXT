using AegiNext.Application.Tasks;
using AegiNext.Desktop.I18n;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerTimingProgress(Action<AegiTaskProgress> report) : IProgress<KoumoriAnalysisProgress>
{
    public void Report(KoumoriAnalysisProgress value) =>
        report(new("SpeechAnalysis.ProgressTiming", value.CompletedFrames, value.TotalFrames));
}

internal static class SpeakerTimingResolver
{
    internal static void RequireKoumori(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !File.Exists(Path.Combine(directory, "manifest.json")))
        {
            throw new InvalidOperationException(Localization.Get("SpeechAnalysis.JointNeedsTiming"));
        }
    }
}

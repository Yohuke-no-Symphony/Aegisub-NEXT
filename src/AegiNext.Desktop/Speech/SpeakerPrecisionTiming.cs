using System.Diagnostics;
using AegiNext.Application.Tasks;
using AegiNext.Koumori;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerPrecisionTiming(string Mode, string? FallbackReason, IReadOnlyList<KoumoriAnalysisRange>? Ranges)
{
    private const string LOAD_MODELS = "SpeechAnalysis.ProgressLoadModels";
    private const string TIMING = "SpeechAnalysis.ProgressTiming";

    internal static async Task<SpeakerPrecisionTiming> ResolveAsync(SpeakerAnalysisRequest request, SpeakerWaveFile original,
        Action<AegiTaskProgress> report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.PrecomputedRanges is { } external)
        {
            return new("koumori", null, external);
        }

        if (request.KoumoriModelDirectory is not { Length: > 0 } directory)
        {
            return new("activity_only", null, null);
        }

        report(new(LOAD_MODELS));
        KoumoriAnalyzer analyzer;
        try
        {
            analyzer = await KoumoriAnalyzer.LoadAsync(directory, token).ConfigureAwait(false);
        }
        catch (Exception error) when (IsModelFailure(error))
        {
            Trace.TraceWarning("Could not load the speaker timing model: {0}", error.Message);
            return new("activity_only", "koumori_unavailable", null);
        }

        await using (analyzer.ConfigureAwait(false))
        {
            report(new(TIMING));
            try
            {
                var timing = await analyzer.AnalyzeAsync(original, cancellationToken: token).ConfigureAwait(false);
                return new("koumori", null, timing.Segments.Select(segment => new KoumoriAnalysisRange(segment.StartSample, segment.EndSample)).ToArray());
            }
            catch (Exception error) when (IsModelFailure(error))
            {
                Trace.TraceWarning("Could not analyze speaker timing: {0}", error.Message);
                return new("activity_only", "koumori_failed", null);
            }
        }
    }

    private static bool IsModelFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        System.Text.Json.JsonException or OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException ||
        error is TypeInitializationException { InnerException: { } inner } && IsModelFailure(inner);
}

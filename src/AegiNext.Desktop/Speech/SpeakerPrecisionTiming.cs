using System.Diagnostics;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Inference;
using AegiNext.Inference;
using AegiNext.Koumori;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerPrecisionTiming(string Mode, string? FallbackReason, IReadOnlyList<KoumoriAnalysisRange>? Ranges)
{
    private const string LOAD_MODELS = "SpeechAnalysis.ProgressLoadModels";
    private const string TIMING = "SpeechAnalysis.ProgressTiming";

    internal Guid? TimingResultId { get; init; }
    internal bool Reused { get; init; }
    internal IReadOnlyList<int> CandidateIndices { get; init; } = [];
    internal IReadOnlyList<StageExecution> Executions { get; init; } = [];

    internal static SpeakerPrecisionTiming FromResult(KoumoriAnalysisResult result, KoumoriAnalysisRange requested,
        Guid resultId, bool reused)
    {
        if (!SpeakerTimingRanges.Covers(result.Range, requested))
        {
            throw new ArgumentException("The timing result does not cover the requested audio.", nameof(result));
        }
        var indices = new List<int>();
        var candidates = SpeakerTimingRanges.Clip(result.Segments, requested, indices);
        return new("koumori", null, candidates)
        {
            TimingResultId = resultId, Reused = reused, CandidateIndices = indices, Executions = result.Executions
        };
    }

    internal static async Task<SpeakerPrecisionTiming> ResolveAsync(SpeakerAnalysisRequest request, IKoumoriAudioSource original,
        Action<AegiTaskProgress> report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.PrecomputedRanges is { } external)
        {
            return new("koumori", null, external) { Reused = true };
        }

        if (request.KoumoriModelDirectory is not { Length: > 0 } directory)
        {
            return new("activity_only", null, null);
        }

        report(new(LOAD_MODELS));
        KoumoriAnalyzer analyzer;
        try
        {
            analyzer = await KoumoriAnalyzer.LoadWithBackendAsync(directory, request.KoumoriBackend, token,
                InferencePreferences.CoreMLCacheDirectory).ConfigureAwait(false);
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
                var requested = SpeakerTimingRanges.OnProjectGrid(request.Range);
                var timing = await analyzer.AnalyzeAsync(original, requested, cancellationToken: token).ConfigureAwait(false);
                return FromResult(timing, requested, Guid.NewGuid(), false);
            }
            catch (Exception error) when (IsModelFailure(error))
            {
                Trace.TraceWarning("Could not analyze speaker timing: {0}", error.Message);
                return new("activity_only", "koumori_failed", null);
            }
        }
    }

    internal static bool IsModelFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        System.Text.Json.JsonException or OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException ||
        error is TypeInitializationException { InnerException: { } inner } && IsModelFailure(inner);
}

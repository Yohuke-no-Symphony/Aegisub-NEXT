using System.Security.Cryptography;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Diagnostics;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Inference;

namespace AegiNext.Desktop.Speech;

// Session-local. Only the most recent audio can be reused after changing the roster.
// Hash the actual selection PCM, not a media filename, mutable selection or speaker name.
internal sealed class SpeakerNemotronCache
{
    private sealed record Entry(byte[] Digest, float[] Logits);
    private Entry? latest;

    internal async Task<(float[] Logits, IReadOnlyList<StageExecution> Executions)> ReadAsync(string directory,
        SpeakerAnalysisModels models, Action<AegiTaskProgress> report, CancellationToken token)
    {
        SpeakerModelCatalog.RequireAnalysisWeights(localize: key => Localization.Get(key));
        byte[] digest;
        await using (var input = File.OpenRead(Path.Combine(directory, SpeakerInferenceWorker.INPUT)))
        {
            digest = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
        }
        if (latest is { } hit && hit.Digest.AsSpan().SequenceEqual(digest))
        {
            return (hit.Logits, []);
        }

        var request = new SpeakerInferenceRequest(models, [], Backend: InferenceBackend.Cpu) { Nemotron = true };
        var result = await SpeakerWorkerClient.RunAsync(directory, request, report, token).ConfigureAwait(false);
        var logits = result.ActivityLogits ?? throw new InvalidDataException("Missing Nemotron timeline.");
        token.ThrowIfCancellationRequested();
        latest = new(digest, logits);
        return (logits, result.Executions);
    }
}

internal static class SpeakerNemotronAnalysis
{
    internal static async Task<SpeakerAnalysisResult> RunAsync(Guid resultId, string directory, SpeakerAnalysisRequest request,
        SpeakerPrecisionTiming timing, Action<AegiTaskProgress> report, CancellationToken token)
    {
        if (timing.Original is null || timing.Ranges is null)
        {
            throw new InvalidOperationException(Localization.Get("SpeechAnalysis.JointNeedsTiming"));
        }
        if (request.Models.EmbeddingModelId != SpeakerModelCatalog.CAM_PLUS_ID)
        {
            throw new InvalidOperationException(Localization.Get("SpeechAnalysis.JointNeedsCam"));
        }

        var (logits, stages) = await request.NemotronCache.ReadAsync(directory, request.Models, report, token).ConfigureAwait(false);
        var input = new SpeakerInferenceRequest(request.Models, request.VoiceSnapshot.References, Templates: request.VoiceSnapshot.Templates,
            Cached: request.VoiceSnapshot.Batch.Hits, Backend: InferenceBackend.Cpu);
        var analysis = new NemotronAnalysis(resultId, directory, request.Range, timing, request.ExpectedSpeakerCount);
        return await analysis.RunAsync(input, logits, stages, request.VoiceSnapshot, Run, report, OnFailure, token)
            .ConfigureAwait(false);

        Task<SpeakerInferenceOutput> Run(SpeakerInferenceRequest step, CancellationToken cancellation) =>
            SpeakerWorkerClient.RunAsync(directory, step, report, cancellation);

        static void OnFailure(string warning, Exception error)
        {
            if (warning == "SpeechAnalysis.SondFailed")
            {
                SpeakerModelCatalog.RequireAnalysisWeights(localize: key => Localization.Get(key));
            }
            DebugLogFile.Write($"{warning}: {error}");
        }
    }
}

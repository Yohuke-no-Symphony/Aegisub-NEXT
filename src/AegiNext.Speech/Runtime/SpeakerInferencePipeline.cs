using AegiNext.Inference;

namespace AegiNext.Speech;

public static class SpeakerInferencePipeline
{
    public const string INPUT = "source.wav";
    public const string DIARIZE = "SpeechAnalysis.ProgressDiarize";
    public const string REFERENCES = "SpeechAnalysis.ProgressReferences";
    public const string EXTRACT = "SpeechAnalysis.ProgressExtract";
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;

    public static SpeakerInferenceOutput Analyze(SpeakerInferenceRequest request, ISpeakerAudioSource? wave,
        ISpeakerRuntime runtime, string directory, Action<string, long, long> progress, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        void report(string stage, long completed, long total)
        {
            token.ThrowIfCancellationRequested();
            progress(stage, completed, total);
        }

        var models = request.Models;
        var computed = new Dictionary<string, float[]>(StringComparer.Ordinal);
        if (request.Training)
        {
            Enroll(request, runtime.Embed, computed, report);
            return new([], []) { Computed = computed };
        }
        ArgumentNullException.ThrowIfNull(wave);
        var diarizer = new SpeakerDiarizer(runtime);
        var turns = diarizer.Analyze(wave, (completed, total) => report(DIARIZE, completed, total))
            .SelectMany(SplitLongTurn).ToList();
        var referenceCount = request.References.Count;
        var library = Enroll(request, diarizer.Embed, computed, report);
        var index = new SpeakerVoiceIndex(library, SpeakerRecognitionPolicy.ForModel(models.EmbeddingModelId), request.Templates);
        library.Clear();
        var targeted = request.TargetRoleIds is { Count: > 0 };
        var extraction = targeted || turns.Any(turn => turn.IsOverlap) || index.Count > 1;
        var voxLock = extraction ? runtime.VoxLock : null;
        void ReportExtraction(long completed, long total) => report(EXTRACT, completed, total);
        if (targeted)
        {
            if (voxLock is null)
            {
                throw new InvalidOperationException("Target speaker analysis requires both VoxLock models.");
            }
            return TargetSpeakerExtraction.Analyze(request.TargetRoleIds!, index, turns, wave, diarizer, voxLock, directory, ReportExtraction)
                with { Computed = computed };
        }

        var sentences = request.Sentences is { Count: > 0 } ranges
            ? diarizer.AnalyzeSentences(wave, ranges, (completed, total) =>
                report(REFERENCES, referenceCount + completed, referenceCount + total))
            : null;
        var speakers = SpeakerIdentityResolver.Resolve(diarizer.Profiles, turns, index).ToList();
        var extractionPass = new SpeakerMixtureAnalysis(wave, diarizer, index, voxLock, directory);
        extractionPass.Verify(turns, speakers, ReportExtraction);
        return new(speakers, turns, sentences) { Computed = computed };
    }

    public static List<SpeakerEnrollment> Enroll(SpeakerInferenceRequest request, Func<float[], float[]?> encode,
        Dictionary<string, float[]> computed, Action<string, long, long> report)
    {
        var library = new List<SpeakerEnrollment>();
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        var known = request.Cached ?? new Dictionary<string, float[]>();
        var models = new Dictionary<(Guid, string), float[]>();
        foreach (var model in request.Templates ?? [])
        {
            for (var index = 0; index < model.SampleHashes.Length; index++)
            {
                models.Add((model.RoleId, model.SampleHashes[index]), model.Embeddings[index]);
            }
        }
        var count = request.References.Count;
        for (var i = 0; i < count; i++)
        {
            report(REFERENCES, i, count);
            var reference = request.References[i];
            var hash = reference.Sha256;
            float[]? audio = null;
            var vector = hash is null ? null : models.GetValueOrDefault((reference.RoleId, hash))
                ?? known.GetValueOrDefault(hash) ?? computed.GetValueOrDefault(hash);
            if (vector is null && (hash is null || attempted.Add(hash)))
            {
                audio = reference.ReadAudio();
                vector = encode(audio);
                if (hash is not null && vector is not null)
                {
                    computed.Add(hash, vector);
                }
            }
            if (!request.Training && vector is not null)
            {
                library.Add(new(reference, vector, hash is null && request.Models.VoxLockEnrollPath is not null ? audio : null));
            }
        }
        if (count > 0)
        {
            report(REFERENCES, count, count);
        }
        return library;
    }

    public static string SpeakerId(int cluster) => $"speaker-{cluster + 1}";

    private static IEnumerable<SpeakerInferenceTurn> SplitLongTurn(SpeakerInferenceTurn turn)
    {
        for (var start = turn.StartSample; start < turn.EndSample; start += 60 * RATE)
        {
            yield return turn with { StartSample = start, EndSample = Math.Min(turn.EndSample, start + 60 * RATE) };
        }
    }

    public static async Task<SpeakerInferenceOutput> RunWithFallbackAsync(SpeakerInferenceRequest request,
        IReadOnlyList<BackendCapability> capabilities, Func<SpeakerInferenceRequest, Task<SpeakerInferenceOutput>> run,
        CancellationToken cancellationToken)
    {
        var candidates = capabilities.ToList();
        var failures = new List<string>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var backend = InferenceBackendSelector.Select(request.Backend, candidates);
            try
            {
                var output = await run(request with { Backend = backend }).ConfigureAwait(false);
                return output with { ComputeFallbackReason = failures.Count == 0 ? null : string.Join(", ", failures) };
            }
            catch (InferenceBackendException error) when (request.Backend is null && backend != InferenceBackend.Cpu)
            {
                failures.Add($"{backend}: {error.Message}");
                candidates.RemoveAll(candidate => candidate.Backend == backend);
            }
        }
    }
}

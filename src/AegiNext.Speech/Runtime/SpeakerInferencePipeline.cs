using AegiNext.Inference;

namespace AegiNext.Speech;

public static class SpeakerInferencePipeline
{
    public const string INPUT = "source.wav";
    public const string DIARIZE = "SpeechAnalysis.ProgressDiarize";
    public const string REFERENCES = "SpeechAnalysis.ProgressReferences";
    public const string REVIEW = "SpeechAnalysis.ProgressTurnReview";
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

        request.ValidateStep();
        if (request.Nemotron || request.Mixtures is not null)
        {
            throw new NotSupportedException("Nemotron logits and SOND scores require a dedicated inference worker.");
        }
        if (request.CamWindows is not null)
        {
            ArgumentNullException.ThrowIfNull(wave);
            return AnalyzeWindows(request, wave, runtime.EmbedReference, [runtime.Embed], report, token);
        }

        var computed = new Dictionary<string, float[]>(StringComparer.Ordinal);
        Enroll(request, runtime.EmbedReference, computed, report);
        return new([], []) { Computed = computed };
    }

    // Each encoder owns a separate session. Preserve the original probe order across parallel workers.
    public static SpeakerInferenceOutput AnalyzeWindows(SpeakerInferenceRequest request, ISpeakerAudioSource source,
        Func<float[], float[]?> encodeReference, IReadOnlyList<Func<float[], float[]?>> encoders,
        Action<string, long, long> report, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var windows = request.CamWindows ?? throw new ArgumentException("Missing CAM++ windows.", nameof(request));
        ArgumentOutOfRangeException.ThrowIfZero(encoders.Count);
        var computed = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var enrolled = Enroll(request, encodeReference, computed, report);
        var voices = new SpeakerVoiceIndex(enrolled, SpeakerRecognitionPolicy.CamPlus,
            request.Templates, multiCenter: true);
        var observations = new SpeakerCamObservation[windows.Count];
        var workers = encoders.Count;
        var completed = 0;
        if (workers == 1)
        {
            // Preserve backend exceptions so an automatic device selection can retry on CPU.
            ProcessWindows(0);
        }
        else
        {
            Parallel.For(0, workers, new ParallelOptions { CancellationToken = token }, ProcessWindows);
        }

        void ProcessWindows(int worker)
        {
            // Ordered overlapping probes share the same decoded samples. Keep
            // a small per-worker buffer instead of reopening the WAV for each one.
            long start = 0;
            float[] buffer = [];
            for (var i = worker; i < windows.Count; i += workers)
            {
                token.ThrowIfCancellationRequested();
                var range = windows[i];
                var length = checked((int)(range.EndSample - range.StartSample));
                if (range.StartSample < start || range.EndSample > start + buffer.Length)
                {
                    start = range.StartSample;
                    var ahead = (int)Math.Min(16 * RATE, source.SampleCount - start);
                    buffer = source.Read(start, Math.Max(length, ahead));
                }
                var samples = buffer.AsSpan(checked((int)(range.StartSample - start)), length).ToArray();
                var vector = encoders[worker](samples);
                observations[i] = new(vector, voices.Rank(vector));
                lock (observations)
                {
                    report(REVIEW, ++completed, windows.Count);
                }
            }
        }

        // SOND requires a suitable waveform as a
        // usable permanent reference. Never return the source waveforms.
        var trained = request.Templates?.Select(model => model.RoleId).ToHashSet();
        return new([], [])
        {
            Computed = computed, Observations = observations,
            CamReferences = enrolled.Where(item => trained?.Contains(item.Reference.RoleId) != true ||
                item.CanUseVoxLock)
                .Select(item => new SpeakerCamReference(item.Reference, item.Embedding)).ToArray()
        };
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

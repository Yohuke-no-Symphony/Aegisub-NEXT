using System.Diagnostics;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Koumori;

internal sealed class KoumoriNetwork : IDisposable
{
    private readonly List<BackendCapability> candidates;
    private readonly InferenceBackend? preference;
    private readonly string? directory;
    private readonly string? cacheDirectory;
    private readonly string file;
    private readonly string hash;
    private readonly string input;
    private readonly string output;
    private readonly bool encoder;
    private OnnxBackendSession session;

    internal KoumoriNetwork(KoumoriModelPackage package, InferenceBackend? preference, string? directory, CancellationToken token,
        string? cacheDirectory)
    {
        this.preference = preference;
        this.directory = directory;
        this.cacheDirectory = cacheDirectory;
        var manifest = package.Manifest;
        encoder = manifest.SchemaVersion is 2 or 3;
        file = encoder ? manifest.EncoderFile! : manifest.ModelFile;
        hash = encoder ? manifest.EncoderSha256! : manifest.ModelSha256;
        input = encoder ? manifest.EncoderInputName! : manifest.InputName;
        output = encoder ? manifest.EncoderOutputName! : manifest.OutputName;
        candidates = preference == InferenceBackend.Cpu ? [new(InferenceBackend.Cpu, true)] : [.. OnnxBackendProbe.GetCapabilities()];
        session = Create(encoder ? package.EncoderModel! : package.Model, token);
    }

    internal InferenceSession Session => session.Session;
    internal StageExecution? Execution => session.Execution;

    internal static SessionOptions CreateOptions(bool encoder = false)
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            InterOpNumThreads = 1,
            EnableCpuMemArena = !encoder,
            EnableMemoryPattern = !encoder
        };
        options.AddSessionConfigEntry("optimization.enable_gelu_approximation", "0");
        options.AddSessionConfigEntry("mlas.enable_gemm_fastmath_arm64_bfloat16", "0");
        return options;
    }

    internal async ValueTask<IDisposableReadOnlyCollection<OrtValue>> RunAsync(RunOptions run, OrtValue value, CancellationToken token)
    {
        while (true)
        {
            try
            {
                return session.Run(run, [input], [value], [output], token);
            }
            catch (InferenceBackendException error) when (preference is null && session.Backend != InferenceBackend.Cpu)
            {
                Reject(session.Backend, error);
                var model = await KoumoriModelPackage.ReadVerifiedAsync(directory!, file, hash, token).ConfigureAwait(false);
                var replacement = Create(model, token);
                session.Dispose();
                session = replacement;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => session.Dispose();

    private OnnxBackendSession Create(byte[] model, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var backend = InferenceBackendSelector.Select(preference, candidates);
            try
            {
                using var options = CreateOptions(encoder);
                var cache = backend == InferenceBackend.CoreML && cacheDirectory is not null
                    ? Path.Combine(cacheDirectory, OrtEnv.Instance().GetVersionString(), hash)
                    : null;
                return new(model, options, backend, encoder ? "encoder" : "generation", cache);
            }
            catch (InferenceBackendException error) when (preference is null && backend != InferenceBackend.Cpu)
            {
                Reject(backend, error);
            }
        }
    }

    private void Reject(InferenceBackend backend, Exception error)
    {
        candidates.RemoveAll(item => item.Backend == backend);
        Trace.TraceWarning("Koumori skipped {0}: {1}", backend, error.Message);
    }
}

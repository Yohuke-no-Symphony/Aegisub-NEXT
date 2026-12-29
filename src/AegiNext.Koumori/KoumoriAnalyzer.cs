using System.Text.Json;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Koumori;

/// <summary>
/// Runs the versioned Koumori frontend, ONNX networks and subtitle decoder on bounded PCM windows.
/// </summary>
public sealed class KoumoriAnalyzer : IDisposable, IAsyncDisposable
{
    public const int SAMPLE_RATE = 16000;
    public const int HOP_SAMPLES = 160;

    private readonly KoumoriManifest manifest;
    private readonly KoumoriFrontendDefinition frontendDefinition;
    private readonly KoumoriEncoderFrontendDefinition? encoderFrontendDefinition;
    private readonly KoumoriDecoderDefinition decoderDefinition;
    private readonly KoumoriFrontend frontend;
    private readonly KoumoriEncoderFrontend? encoderFrontend;
    private readonly KoumoriNetwork network;
    private readonly InferenceSession? generationSession;
    private readonly InferenceSession? snapSession;
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private int disposed;

    internal KoumoriAnalyzer(KoumoriModelPackage package, CancellationToken cancellationToken)
        : this(package, InferenceBackend.Cpu, null, cancellationToken)
    {
    }

    private KoumoriAnalyzer(KoumoriModelPackage package, InferenceBackend? preference, string? directory,
        CancellationToken cancellationToken, string? cacheDirectory = null)
    {
        // ONNX sessions consume the verified byte arrays synchronously. Retain only inference metadata.
        manifest = package.Manifest;
        frontendDefinition = package.Frontend;
        encoderFrontendDefinition = package.EncoderFrontend;
        decoderDefinition = package.Decoder;
        frontend = new(frontendDefinition);
        if (encoderFrontendDefinition is not null)
        {
            encoderFrontend = new(encoderFrontendDefinition);
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            network = new(package, preference, directory, cancellationToken, cacheDirectory);
        }
        catch
        {
            lifetime.Dispose();
            throw;
        }
        try
        {
            using var options = KoumoriNetwork.CreateOptions();
            if (manifest.SchemaVersion is 2 or 3)
            {
                ValidateTensor(network.Session.InputMetadata, manifest.EncoderInputName!, [1, 80, 3000]);
                ValidateTensor(network.Session.OutputMetadata, manifest.EncoderOutputName!, [1, 1500, 768]);
                cancellationToken.ThrowIfCancellationRequested();
                generationSession = new(package.Model, options);
            }
            var session = generationSession ?? network.Session;
            var inputCount = generationSession is null ? 1 : 2;
            ValidateTensor(session.InputMetadata, manifest.InputName, [1, 82, 2048], inputCount);
            ValidateTensor(session.OutputMetadata, manifest.OutputName, [1, 1024, manifest.Slots, 3]);
            if (manifest.SchemaVersion is 2 or 3)
            {
                ValidateTensor(session.InputMetadata, manifest.ContextInputName!, [1, 768, 512], inputCount);
            }
            if (manifest.SchemaVersion == 3)
            {
                cancellationToken.ThrowIfCancellationRequested();
                snapSession = new(package.SnapModel!, options);
                ValidateTensor(snapSession.InputMetadata, manifest.InputName, [1, 82, 2048], inputCount);
                ValidateTensor(snapSession.InputMetadata, manifest.ContextInputName!, [1, 768, 512], inputCount);
                ValidateTensor(snapSession.OutputMetadata, manifest.OutputName, [1, 1024, manifest.Slots, 3]);
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            DisposeSessions();
            throw;
        }
    }

    public static string DefaultModelDirectory => Path.Combine(AppContext.BaseDirectory, "models", "koumori");

    public string ModelId => manifest.ModelId;

    public int SampleRate => SAMPLE_RATE;

    public string QualityStatus => manifest.Training.ValueKind == JsonValueKind.Object
        && manifest.Training.TryGetProperty("qualityAcceptance", out var acceptance)
        && acceptance.ValueKind == JsonValueKind.Object && acceptance.TryGetProperty("status", out var status)
        && status.ValueKind == JsonValueKind.String ? status.GetString()! : "unassessed";

    public bool IsExperimental => QualityStatus != "passed";

    /// <summary>
    /// Validates a complete model package and creates its CPU session. Missing or invalid packages fail explicitly.
    /// </summary>
    public static Task<KoumoriAnalyzer> LoadAsync(string modelDirectory, CancellationToken cancellationToken = default)
    {
        return LoadWithBackendAsync(modelDirectory, InferenceBackend.Cpu, cancellationToken);
    }

    /// <summary>Runs the core network on a selected device. Only a null preference permits ordered fallback.</summary>
    public static async Task<KoumoriAnalyzer> LoadWithBackendAsync(string modelDirectory, InferenceBackend? preference,
        CancellationToken cancellationToken = default, string? cacheDirectory = null)
    {
        var package = await KoumoriModelPackage.LoadAsync(modelDirectory, cancellationToken).ConfigureAwait(false);
        var directory = Path.GetFullPath(modelDirectory);
        return await Task.Run(() => new KoumoriAnalyzer(package, preference, directory, cancellationToken, cacheDirectory),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Analyzes a media range with global frame alignment and automatic surrounding context reads.
    /// Concurrent requests serialize; cancellation interrupts native inference and leaves no partial result.
    /// </summary>
    public Task<KoumoriAnalysisResult> AnalyzeAsync(IKoumoriAudioSource source, KoumoriAnalysisRange? range = null,
        IProgress<KoumoriAnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        return AnalyzeProfileAsync(source, "default", range, progress, cancellationToken);
    }

    /// <summary>
    /// Analyzes using a named package profile; unknown profile names use the package default.
    /// </summary>
    public Task<KoumoriAnalysisResult> AnalyzeProfileAsync(IKoumoriAudioSource source, string profile,
        KoumoriAnalysisRange? range = null, IProgress<KoumoriAnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        => AnalyzeInternalAsync(source, profile, range, progress, cancellationToken, pipeline: false);

    /// <summary>Overlaps feature extraction with ordered inference for long speaker analysis requests.</summary>
    public Task<KoumoriAnalysisResult> AnalyzeSpeakerTimingAsync(IKoumoriAudioSource source, KoumoriAnalysisRange range,
        IProgress<KoumoriAnalysisProgress>? progress, CancellationToken cancellationToken)
        => AnalyzeInternalAsync(source, "default", range, progress, cancellationToken, pipeline: true);

    private async Task<KoumoriAnalysisResult> AnalyzeInternalAsync(IKoumoriAudioSource source, string profile,
        KoumoriAnalysisRange? range, IProgress<KoumoriAnalysisProgress>? progress, CancellationToken cancellationToken,
        bool pipeline)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        ArgumentOutOfRangeException.ThrowIfNegative(source.SampleCount);
        var requested = range ?? new KoumoriAnalysisRange(0, source.SampleCount);
        if (requested.StartSample < 0 || requested.EndSample < requested.StartSample || requested.EndSample > source.SampleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(range), "The analysis range must lie inside the media sample range.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = linked.Token;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            return await Task.Run(() => AnalyzeCoreAsync(source, requested, profile, progress, token, pipeline), token).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        lifetime.Cancel();
        gate.Wait();
        try
        {
            DisposeSessions();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        await lifetime.CancelAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            DisposeSessions();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<KoumoriAnalysisResult> AnalyzeCoreAsync(IKoumoriAudioSource source, KoumoriAnalysisRange requested,
        string profile, IProgress<KoumoriAnalysisProgress>? progress, CancellationToken cancellationToken, bool pipeline)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (requested.StartSample == requested.EndSample)
        {
            progress?.Report(new(0, 0));
            return new(ModelId, requested, [], []);
        }

        var outputFrames = frontendDefinition.OutputFrames;
        var sampleCount = source.SampleCount;
        var totalFrames = FrameCount(sampleCount);
        var firstFrame = requested.StartSample / HOP_SAMPLES / outputFrames * outputFrames;
        var lastFrame = Math.Min(totalFrames, checked((FrameCount(requested.EndSample) + outputFrames - 1) / outputFrames * outputFrames));
        var decoder = new KoumoriDecoder(decoderDefinition, manifest.Slots, firstFrame, profile);
        var executions = new List<StageExecution>();
        progress?.Report(new(0, lastFrame - firstFrame));
        pipeline &= encoderFrontendDefinition is not null && lastFrame - firstFrame > outputFrames;
        var previousLogMel = pipeline ? new float[encoderFrontendDefinition!.MelBins * encoderFrontendDefinition.InputFrames] : null;
        Task? inference = null;
        try
        {
            for (var centerFrame = firstFrame; centerFrame < lastFrame; centerFrame += outputFrames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var firstInputFrame = Math.Max(0, centerFrame - frontendDefinition.ContextFrames);
                var lastInputFrame = Math.Min(totalFrames, centerFrame + outputFrames + frontendDefinition.RightContextFrames);
                var readStart = Math.Max(0, checked((firstInputFrame - 1) * HOP_SAMPLES - frontendDefinition.WindowSamples / 2));
                var readEnd = Math.Min(sampleCount, checked((lastInputFrame - 1) * HOP_SAMPLES + frontendDefinition.WindowSamples / 2));
                var pcmStart = readStart;
                var pcmLength = checked((int)Math.Max(0, readEnd - readStart));
                if (encoderFrontendDefinition is { } encoderDefinition)
                {
                    pcmStart = checked(centerFrame * HOP_SAMPLES - encoderDefinition.LeftContextSamples);
                    pcmLength = encoderDefinition.InputSamples;
                    readStart = Math.Max(0, pcmStart);
                    readEnd = Math.Min(sampleCount, checked(pcmStart + pcmLength));
                }

                var pcm = new float[pcmLength];
                var readOffset = checked((int)(readStart - pcmStart));
                var readLength = checked((int)Math.Max(0, readEnd - readStart));
                var read = 0;
                while (read < readLength)
                {
                    var count = await source.ReadAsync(readStart + read, pcm.AsMemory(readOffset + read, readLength - read), cancellationToken).ConfigureAwait(false);
                    if (count < 0 || count > readLength - read)
                    {
                        throw new InvalidDataException("The PCM source returned an invalid sample count.");
                    }

                    if (count == 0)
                    {
                        sampleCount = Math.Min(sampleCount, readStart + read);
                        totalFrames = FrameCount(sampleCount);
                        lastFrame = Math.Min(lastFrame, totalFrames);
                        break;
                    }

                    read += count;
                }

                if (centerFrame >= lastFrame)
                {
                    break;
                }

                var features = frontend.ExtractInput(pcm, pcmStart, centerFrame, totalFrames, cancellationToken);
                var mel = encoderFrontend?.ExtractInput(pcm, cancellationToken, previousLogMel, centerFrame != firstFrame);
                var countFrames = (int)Math.Min(outputFrames, lastFrame - centerFrame);
                var completed = centerFrame + countFrames - firstFrame;
                var total = lastFrame - firstFrame;

                // At most one in-flight native call and one prepared chunk.
                // The decoder and backend fallback always run in media order.
                if (inference is not null)
                {
                    await inference.ConfigureAwait(false);
                    inference = null;
                }
                if (pipeline && Environment.ProcessorCount >= 4)
                {
                    inference = Task.Run(RunChunkAsync, cancellationToken);
                }
                else
                {
                    await RunChunkAsync().ConfigureAwait(false);
                }

                async Task RunChunkAsync()
                {
                    await AnalyzeChunkAsync(features, mel, countFrames, decoder, cancellationToken).ConfigureAwait(false);
                    if (network.Execution is { } execution && !executions.Contains(execution))
                    {
                        executions.Add(execution);
                    }
                    progress?.Report(new(completed, total));
                }
            }
        }
        finally
        {
            // Also drain on EOF, cancellation or a read error before releasing the session gate.
            if (inference is not null)
            {
                await inference.ConfigureAwait(false);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var actualRange = new KoumoriAnalysisRange(Math.Min(requested.StartSample, sampleCount), Math.Min(requested.EndSample, sampleCount));
        if (executions.Count > 0 && generationSession is not null)
        {
            executions.Add(new("generation", InferenceBackend.Cpu, "CPUExecutionProvider", true));
            if (snapSession is not null)
            {
                executions.Add(new("snap", InferenceBackend.Cpu, "CPUExecutionProvider", true));
            }
        }
        return decoder.Complete(ModelId, actualRange, sampleCount, cancellationToken) with { Executions = executions.ToArray() };
    }

    private static long FrameCount(long sampleCount)
    {
        return sampleCount / HOP_SAMPLES + (sampleCount % HOP_SAMPLES == 0 ? 0 : 1);
    }

    private async ValueTask AnalyzeChunkAsync(float[] features, float[]? mel, int frameCount, KoumoriDecoder decoder,
        CancellationToken cancellationToken)
    {
        using var input = OrtValue.CreateTensorValueFromMemory(features, [1, 82, 2048]);
        using var run = new RunOptions();
        using var registration = cancellationToken.Register(static state => ((RunOptions)state!).Terminate = true, run);
        try
        {
            if (generationSession is null)
            {
                using var outputs = await network.RunAsync(run, input, cancellationToken).ConfigureAwait(false);
                AppendOutput(outputs[0], frameCount, decoder, cancellationToken);
            }
            else
            {
                var context = await ExtractContextAsync(mel!, run, cancellationToken).ConfigureAwait(false);
                using var contextInput = OrtValue.CreateTensorValueFromMemory(context, [1, 768, 512]);
                using var outputs = generationSession.Run(run, [manifest.InputName, manifest.ContextInputName!],
                    [input, contextInput], [manifest.OutputName]);
                if (snapSession is null)
                {
                    AppendOutput(outputs[0], frameCount, decoder, cancellationToken);
                }
                else
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var snapOutputs = snapSession.Run(run, [manifest.InputName, manifest.ContextInputName!],
                        [input, contextInput], [manifest.OutputName]);
                    var generation = ReadProbabilities(outputs[0], cancellationToken);
                    var snap = ReadProbabilities(snapOutputs[0], cancellationToken);
                    decoder.Append(generation, snap, frameCount, cancellationToken);
                }
            }
        }
        catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private async ValueTask<float[]> ExtractContextAsync(float[] mel, RunOptions run, CancellationToken cancellationToken)
    {
        var definition = encoderFrontendDefinition!;
        using var input = OrtValue.CreateTensorValueFromMemory(mel, [1, definition.MelBins, definition.InputFrames]);
        using var outputs = await network.RunAsync(run, input, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var hidden = outputs[0].GetTensorDataAsSpan<float>();
        if (hidden.Length != definition.HiddenFrames * definition.HiddenSize)
        {
            throw new InvalidDataException("Koumori encoder returned an invalid hidden tensor.");
        }

        for (var index = 0; index < hidden.Length; index++)
        {
            if (!float.IsFinite(hidden[index]))
            {
                throw new InvalidDataException("Koumori encoder returned non-finite hidden values.");
            }
        }

        var context = new float[definition.HiddenSize * definition.ContextFrames];
        for (var frame = 0; frame < definition.ContextFrames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offset = (definition.ContextStartFrame + frame) * definition.HiddenSize;
            for (var feature = 0; feature < definition.HiddenSize; feature++)
            {
                context[feature * definition.ContextFrames + frame] = hidden[offset + feature];
            }
        }

        return context;
    }

    private void AppendOutput(OrtValue output, int frameCount, KoumoriDecoder decoder, CancellationToken cancellationToken)
    {
        decoder.Append(ReadProbabilities(output, cancellationToken), frameCount, cancellationToken);
    }

    private ReadOnlySpan<float> ReadProbabilities(OrtValue output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var probabilities = output.GetTensorDataAsSpan<float>();
        if (probabilities.Length != frontendDefinition.OutputFrames * manifest.Slots * 3)
        {
            throw new InvalidDataException("Koumori returned an invalid probability tensor.");
        }

        return ValidateModelOutput(probabilities, cancellationToken);
    }

    internal static ReadOnlySpan<float> ValidateModelOutput(ReadOnlySpan<float> probabilities,
        CancellationToken cancellationToken)
    {
        float[]? corrected = null;
        for (var index = 0; index < probabilities.Length; index++)
        {
            if ((index & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            var value = probabilities[index];
            if (value is >= 0 and <= 1)
            {
                continue;
            }
            // The CPU sigmoid kernel can overshoot 1 by one float step.
            // Copy only on that exact rounding error. Do not mutate ORT memory.
            if (value != MathF.BitIncrement(1f))
            {
                throw new InvalidDataException("Koumori output must contain finite sigmoid probabilities.");
            }
            corrected ??= probabilities.ToArray();
            corrected[index] = 1f;
        }
        return corrected is null ? probabilities : corrected;
    }

    private void DisposeSessions()
    {
        try
        {
            snapSession?.Dispose();
        }
        finally
        {
            try
            {
                generationSession?.Dispose();
            }
            finally
            {
                try
                {
                    network.Dispose();
                }
                finally
                {
                    lifetime.Dispose();
                }
            }
        }
    }

    private static void ValidateTensor(IReadOnlyDictionary<string, NodeMetadata> metadata, string name, int[] shape, int expectedCount = 1)
    {
        if (metadata.Count != expectedCount || !metadata.TryGetValue(name, out var node) || !node.IsTensor
            || node.ElementType != typeof(float) || !node.Dimensions.SequenceEqual(shape))
        {
            throw new InvalidDataException($"Koumori ONNX tensor '{name}' does not match its manifest.");
        }
    }
}

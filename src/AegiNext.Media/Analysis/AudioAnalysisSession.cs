using AegiNext.Core.Timing;
using AegiNext.Media.Audio;

namespace AegiNext.Media.Analysis;

/// <summary>It manages single persistent cache constructions, read-only viewports, and independent ultra-fine waveform decoding.</summary>
public sealed class AudioAnalysisSession : IAsyncDisposable
{
    private const long DEFAULT_CACHE_BYTES = 16L * 1024 * 1024;
    private readonly Lock gate = new();
    private readonly AudioAnalysisCacheStore store;
    private readonly AudioAnalysisCacheBuilder builder;
    private readonly AudioWaveformDetailProvider detail;
    private AudioAnalysisOptions options;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> reads = [];
    private readonly SemaphoreSlim migrationGate = new(1);
    private readonly string? temporaryDirectory;
    private CancellationTokenSource? viewportCancellation;
    private Task? preparation;
    private Task? closing;
    private bool closed;

    /// <summary>Injects each exclusive scan and detailed sources; uses temporary caches that are cleared along with the session when directories are omitted.</summary>
    public AudioAnalysisSession(Func<CancellationToken, IAudioSampleSource> sourceFactory, MediaTimelineMapping mapping,
        MediaTime duration, long maximumCachedBytes = DEFAULT_CACHE_BYTES, string? cacheDirectory = null,
        string? cacheIdentity = null, Func<CancellationToken, IAudioSampleSource>? detailSourceFactory = null,
        int maximumWorkers = 0, AudioAnalysisOptions? options = null, AudioAnalysisWorkerBudget? workerBudget = null)
    {
        ArgumentNullException.ThrowIfNull(sourceFactory);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, MediaTime.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCachedBytes);
        this.options = options ?? new()
        {
            Execution = new() { MaximumWorkers = maximumWorkers }
        };
        this.options.Validate();
        if (options is not null)
        {
            maximumCachedBytes = options.Execution.ReadCacheBytes;
        }
        Duration = duration;
        if (cacheDirectory is null)
        {
            temporaryDirectory = Path.Combine(Path.GetTempPath(), "AegiNext", "audio-analysis", Guid.NewGuid().ToString("N"));
            cacheDirectory = temporaryDirectory;
        }
        var summaryBytes = Math.Min(maximumCachedBytes / 4, 16L * 1024 * 1024);
        store = new(cacheDirectory, cacheIdentity ?? Guid.NewGuid().ToString("N"), mapping, duration, summaryBytes, this.options.Recipe);
        builder = new(sourceFactory, mapping, duration, store, maximumWorkers, options: this.options, budget: workerBudget);
        detail = new(detailSourceFactory ?? sourceFactory, mapping, duration, maximumCachedBytes - summaryBytes, workerBudget);
        store.Changed += OnCacheChanged;
    }

    public MediaTime Duration { get; }
    public MediaTime AvailableDuration => store.AvailableDuration;
    public bool IsCacheComplete => store.IsComplete;
    public string CacheDirectory => store.DirectoryPath;
    public AudioAnalysisOptions Options
    {
        get
        {
            lock (gate)
            {
                return options;
            }
        }
    }
    public int EffectiveWorkers => builder.EffectiveWorkers;
    internal long CachedBytes => store.CachedBytes + detail.CachedBytes;

    /// <summary>The cache update notification has been committed, possibly from the worker thread.</summary>
    public event EventHandler? CacheUpdated;

    /// <summary>Create a temporary cache for independent analysis of calls; the project workspace should explicitly specify the cache directory.</summary>
    public static AudioAnalysisSession Open(string path, int streamIndex, MediaTimelineMapping mapping, MediaTime duration)
    {
        return OpenCore(path, streamIndex, mapping, duration, null);
    }

    /// <summary>Open the project cache; do not create a decoder when the cache is hit.</summary>
    public static AudioAnalysisSession Open(string path, int streamIndex, MediaTimelineMapping mapping, MediaTime duration,
        string cacheDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        return OpenCore(path, streamIndex, mapping, duration, cacheDirectory);
    }

    /// <summary>Open the project cache according to the verified configuration, and share the analysis of the application for the CPU budget.</summary>
    public static AudioAnalysisSession Open(string path, int streamIndex, MediaTimelineMapping mapping, MediaTime duration,
        string cacheDirectory, AudioAnalysisOptions options, AudioAnalysisWorkerBudget? workerBudget = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return OpenCore(path, streamIndex, mapping, duration, cacheDirectory, options, workerBudget);
    }

    private static AudioAnalysisSession OpenCore(string path, int streamIndex, MediaTimelineMapping mapping,
        MediaTime duration, string? cacheDirectory, AudioAnalysisOptions? options = null, AudioAnalysisWorkerBudget? workerBudget = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
        path = Path.GetFullPath(path);
        var identity = AudioAnalysisCacheIdentity.Create(path, streamIndex, mapping, duration, options?.Recipe);
        var session = new AudioAnalysisSession(
            token => FfmpegAudioDecoder.Open(path, streamIndex, new(WaveformAnalyzer.SAMPLE_RATE, 1), token),
            mapping, duration, cacheDirectory: cacheDirectory, cacheIdentity: identity, options: options, workerBudget: workerBudget);
        session.store.ValidateSource = () =>
        {
            if (AudioAnalysisCacheIdentity.Create(path, streamIndex, mapping, duration, options?.Recipe) != identity)
            {
                throw new IOException("The media files have changed during the caching process.");
            }
        };
        return session;
    }

    /// <summary>Update the execution budget; DSP will adopt a new configuration after the current batch is emptied, while the cache content remains unchanged.</summary>
    public void UpdateExecutionOptions(AudioAnalysisExecutionOptions value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            options = options with { Execution = value };
            builder.UpdateExecutionOptions(value);
            var summaryBytes = Math.Min(value.ReadCacheBytes / 4, 16L * 1024 * 1024);
            store.SetMaximumCachedBytes(summaryBytes);
            detail.SetMaximumCachedBytes(value.ReadCacheBytes - summaryBytes);
        }
    }

    /// <summary>Explicitly invalidate the idle cache so that it can be regenerated by users. The ongoing builds must be canceled and emptied first.</summary>
    public void InvalidateCache()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (preparation is { IsCompleted: false })
            {
                throw new InvalidOperationException("The audio cache in use must be canceled and cleared first.");
            }
            store.Invalidate();
        }
    }

    /// <summary>Build a full cache and execute host checkpoints at safe batch boundaries; cancel the build without terminating the viewport.</summary>
    public Task PrepareCacheAsync(Func<CancellationToken, Task>? checkpoint = null,
        IProgress<AudioAnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }
            if (store.IsComplete)
            {
                progress?.Report(new(Duration, Duration, true));
                return Task.CompletedTask;
            }
            if (preparation is null || preparation.IsCompleted)
            {
                store.Reset();
                preparation = Task.Run(async () =>
                {
                    using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
                    await builder.BuildAsync(checkpoint, progress, cancellation.Token).ConfigureAwait(false);
                }, CancellationToken.None);
            }
            return preparation;
        }
    }

    /// <summary>Reading the complete request window; unfinished cache intervals are waiting for backend construction.</summary>
    public Task<AudioAnalysisWindow> GetWindowAsync(WaveformAnalysisRequest request, bool includeSpectrum,
        CancellationToken cancellationToken = default)
    {
        return RequireWaveformAsync(GetLayersAsync(request, true, includeSpectrum, cancellationToken));
    }

    /// <summary>The spectrum and ordinary waveforms are read from the cache, while extremely fine waveforms are processed by independent decoders.</summary>
    public Task<AudioAnalysisLayers> GetLayersAsync(WaveformAnalysisRequest request, bool includeWaveform, bool includeSpectrum,
        CancellationToken cancellationToken = default)
    {
        return ReadAsync(request, includeWaveform, includeSpectrum, false, cancellationToken);
    }

    /// <summary>Returns the currently committed intervals. The layers without any data are set to null. Spectrum calculation is not initiated.</summary>
    public Task<AudioAnalysisLayers> GetAvailableLayersAsync(WaveformAnalysisRequest request, bool includeWaveform,
        bool includeSpectrum, CancellationToken cancellationToken = default)
    {
        return ReadAsync(request, includeWaveform, includeSpectrum, true, cancellationToken);
    }

    /// <summary>Read the full overview; canceling the wait does not affect the build process.</summary>
    public Task<AudioAnalysisWindow> GetOverviewAsync(WaveformAnalysisRequest request, bool includeSpectrum,
        CancellationToken cancellationToken = default)
    {
        return GetWindowAsync(request, includeSpectrum, cancellationToken);
    }

    private Task<AudioAnalysisLayers> ReadAsync(WaveformAnalysisRequest request, bool waveform, bool spectrum,
        bool availableOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<AudioAnalysisLayers>(cancellationToken);
            }
            viewportCancellation?.Cancel();
            viewportCancellation?.Dispose();
            viewportCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
            var token = viewportCancellation.Token;
            var task = Task.Run(() => ReadCoreAsync(request, waveform, spectrum, availableOnly, token), CancellationToken.None);
            reads.Add(task);
            _ = ForgetReadAsync(task);
            return task;
        }
    }

    private async Task<AudioAnalysisLayers> ReadCoreAsync(WaveformAnalysisRequest request, bool waveform, bool spectrum,
        bool availableOnly, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var fineCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var fine = waveform && request.SamplesPerBucket < options.Recipe.WaveformBaseSamples;
        var fineWaveform = fine ? detail.GetWaveformAsync(request, fineCancellation.Token) : null;
        if (!availableOnly && (spectrum || waveform && !fine))
        {
            _ = PrepareCacheAsync(cancellationToken: lifetime.Token);
        }
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var observed = store.Revision;
                WaveformData? peaks;
                SpectrogramData? levels;
                try
                {
                    peaks = waveform && !fine ? store.ReadWaveform(request, availableOnly) : null;
                    levels = spectrum ? store.ReadSpectrum(request, availableOnly) : null;
                }
                catch (InvalidDataException error) when (store.IsComplete)
                {
                    store.Invalidate();
                    throw new AudioAnalysisCacheCorruptionException(error.Message, error);
                }
                if (availableOnly || (!waveform || fine || peaks is not null) && (!spectrum || levels is not null))
                {
                    if (fineWaveform is not null)
                    {
                        peaks = await fineWaveform.ConfigureAwait(false);
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    return new(peaks, levels);
                }
                await store.WaitForUpdateAsync(observed, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (fineWaveform is not null && !fineWaveform.IsCompletedSuccessfully)
            {
                fineCancellation.Cancel();
                await ((Task)fineWaveform).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task ForgetReadAsync(Task task)
    {
        await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (gate)
        {
            reads.Remove(task);
        }
    }

    private static async Task<AudioAnalysisWindow> RequireWaveformAsync(Task<AudioAnalysisLayers> task)
    {
        var result = await task.ConfigureAwait(false);
        return new(result.Waveform ?? throw new InvalidOperationException("No data was returned for the waveform request."), result.Spectrogram);
    }

    /// <summary>Copy the entire cache to the root of the new project cache. If the copy fails, do not switch the current read handle.</summary>
    public Task RelocateCacheAsync(string cacheDirectory, Func<CancellationToken, Task>? checkpoint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            var task = RelocateCoreAsync(cacheDirectory, checkpoint, cancellationToken);
            reads.Add(task);
            _ = ForgetReadAsync(task);
            return task;
        }
    }

    private async Task RelocateCoreAsync(string cacheDirectory, Func<CancellationToken, Task>? checkpoint,
        CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
        await migrationGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
        try
        {
            await store.RelocateAsync(cacheDirectory, checkpoint, cancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            migrationGate.Release();
        }
    }

    private void OnCacheChanged(object? sender, EventArgs args)
    {
        CacheUpdated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Cancel and release the build, read, and migration processes, then free up the source files and temporary caches.</summary>
    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (closing is null)
            {
                closed = true;
                viewportCancellation?.Cancel();
                lifetime.Cancel();
                closing = CloseAsync();
            }
            return new(closing);
        }
    }

    private async Task CloseAsync()
    {
        await detail.DisposeAsync().ConfigureAwait(false);
        Task[] pending;
        lock (gate)
        {
            pending = [.. reads, preparation ?? Task.CompletedTask];
        }
        await Task.WhenAll(pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        store.Changed -= OnCacheChanged;
        store.Dispose();
        viewportCancellation?.Dispose();
        migrationGate.Dispose();
        lifetime.Dispose();
        if (temporaryDirectory is { } directory && Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }
}

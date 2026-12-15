using System.Diagnostics;
using AegiNext.Core.Timing;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Rendering;

internal sealed class EffectPresetPreviewScheduler : IDisposable, IAsyncDisposable
{
    private readonly object gate = new();
    private readonly EffectPresetPreviewOptions options;
    private readonly Action<EffectPresetPreviewResult> present;
    private readonly Func<IEffectPresetPreviewRenderer> createRenderer;
    private readonly bool deferLoopUntilPresented;
    private readonly EffectPresetPreviewFrameCache cache;
    private readonly Dictionary<string, EffectPresetPreviewVisibleRequest> visible = new(StringComparer.Ordinal);
    private readonly Queue<string> staticQueue = new();
    private readonly Task worker;
    private readonly long durationFrames;
    private TaskCompletionSource quiescence = CompletedSignal();
    private EffectPresetPreviewWork? activeWork;
    private string? activeId;
    private long nextGeneration;
    private long animationGeneration;
    private long animationStart;
    private long lastAnimationFrame = -1;
    private EffectPresetPreviewResult? closingFrame;
    private bool delayAnimationStart;
    private bool animationFailed;
    private bool preferStatic;
    private bool disposed;

    internal EffectPresetPreviewScheduler(Action<EffectPresetPreviewResult> present,
        EffectPresetPreviewOptions? options = null, Func<IEffectPresetPreviewRenderer>? createRenderer = null,
        bool deferLoopUntilPresented = false)
    {
        ArgumentNullException.ThrowIfNull(present);
        this.options = options ?? new();
        this.options.Validate();
        this.present = present;
        this.deferLoopUntilPresented = deferLoopUntilPresented;
        this.createRenderer = createRenderer ?? (() => new EffectPresetPreviewRenderer(this.options));
        cache = new(this.options.StaticCacheBytes);
        durationFrames = this.options.Duration.ToTimestamp(new(1, this.options.FramesPerSecond), MediaTimeRounding.CEILING).Value;
        worker = Task.Factory.StartNew(Process, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal Task Completion
    {
        get
        {
            lock (gate)
            {
                return quiescence.Task;
            }
        }
    }

    internal EffectPresetPreviewCacheStatistics CacheStatistics => cache.Statistics;

    internal void UpdateVisible(IReadOnlyList<EffectPresetPreviewRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var replacement = new Dictionary<string, EffectPresetPreviewRequest>(StringComparer.Ordinal);
        foreach (var request in requests)
        {
            _ = EffectPresetPreviewCacheKey.GetOutputSize(options, request.RenderScaling);
            if (!replacement.TryAdd(request.PresetId, request))
            {
                throw new ArgumentException("Visible effect presets must have unique IDs.", nameof(requests));
            }
        }
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            var previousActive = activeId is not null ? visible.GetValueOrDefault(activeId) : null;
            foreach (var id in visible.Keys.Where(id => !replacement.ContainsKey(id)).ToArray())
            {
                visible.Remove(id);
            }
            staticQueue.Clear();
            foreach (var request in requests)
            {
                if (!visible.TryGetValue(request.PresetId, out var entry) || !ReferenceEquals(entry.Request, request))
                {
                    entry = new(request, ++nextGeneration);
                    visible[request.PresetId] = entry;
                }
                entry.StaticQueued = false;
                if (!entry.StaticCompleted && !entry.StaticInFlight)
                {
                    QueueStatic(entry);
                }
            }
            var currentActive = activeId is not null ? visible.GetValueOrDefault(activeId) : null;
            if (!ReferenceEquals(previousActive, currentActive))
            {
                activeId = currentActive?.Request.PresetId;
                RestartAnimation();
            }
            if (activeWork is { } work && (!visible.TryGetValue(work.Request.PresetId, out var current) ||
                !ReferenceEquals(current.Request, work.Request)))
            {
                work.Cancellation.Cancel();
            }
            if (staticQueue.Count > 0 || activeId is not null && !animationFailed)
            {
                MarkBusy();
            }
            Monitor.PulseAll(gate);
        }
    }

    internal void SetActive(string? presetId)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            presetId = presetId is not null && visible.ContainsKey(presetId) ? presetId : null;
            if (activeId == presetId)
            {
                return;
            }
            var previous = activeId is not null ? visible.GetValueOrDefault(activeId) : null;
            activeId = presetId;
            RestartAnimation();
            if (previous is not null)
            {
                previous.StaticCompleted = false;
                QueueStatic(previous);
            }
            if (staticQueue.Count > 0 || activeId is not null)
            {
                MarkBusy();
            }
            Monitor.PulseAll(gate);
        }
    }

    internal void Invalidate()
    {
        lock (gate)
        {
            visible.Clear();
            staticQueue.Clear();
            activeId = null;
            RestartAnimation();
            Monitor.PulseAll(gate);
        }
    }

    internal bool IsCurrent(EffectPresetPreviewResult result)
    {
        lock (gate)
        {
            return IsCurrentCore(result);
        }
    }

    internal void CompleteCycle(EffectPresetPreviewResult result)
    {
        lock (gate)
        {
            if (!ReferenceEquals(closingFrame, result) || !IsCurrentCore(result))
            {
                return;
            }
            closingFrame = null;
            animationStart = Stopwatch.GetTimestamp();
            lastAnimationFrame = -1;
            delayAnimationStart = true;
            Monitor.PulseAll(gate);
        }
    }

    private bool IsCurrentCore(EffectPresetPreviewResult result)
    {
        if (disposed || !visible.TryGetValue(result.Request.PresetId, out var entry) || !ReferenceEquals(entry.Request, result.Request))
        {
            return false;
        }
        return result.IsAnimated
            ? activeId == result.Request.PresetId && animationGeneration == result.Generation
            : activeId != result.Request.PresetId && entry.Generation == result.Generation;
    }

    private void RestartAnimation()
    {
        animationGeneration = ++nextGeneration;
        animationStart = 0;
        lastAnimationFrame = -1;
        closingFrame = null;
        delayAnimationStart = false;
        animationFailed = false;
        preferStatic = false;
        activeWork?.Cancellation.Cancel();
    }

    private void QueueStatic(EffectPresetPreviewVisibleRequest entry)
    {
        if (entry.StaticQueued || entry.StaticInFlight)
        {
            return;
        }
        entry.StaticQueued = true;
        staticQueue.Enqueue(entry.Request.PresetId);
    }

    private void MarkBusy()
    {
        if (quiescence.Task.IsCompleted)
        {
            quiescence = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void Process()
    {
        try
        {
            using var renderer = createRenderer();
            while (TakeWork() is { } work)
            {
                ProcessWork(renderer, work);
            }
        }
        catch (Exception failure)
        {
            lock (gate)
            {
                quiescence.TrySetException(failure);
            }
            throw;
        }
        finally
        {
            cache.Clear();
            lock (gate)
            {
                disposed = true;
                closingFrame = null;
                visible.Clear();
                staticQueue.Clear();
                quiescence.TrySetResult();
            }
        }
    }

    private EffectPresetPreviewWork? TakeWork()
    {
        lock (gate)
        {
            while (!disposed)
            {
                var elapsed = activeId is not null && lastAnimationFrame >= 0
                    ? Stopwatch.GetElapsedTime(animationStart).TotalSeconds
                    : 0;
                var frame = (long)(elapsed * options.FramesPerSecond);
                var startDelay = delayAnimationStart
                    ? Math.Max(0, 1d / options.FramesPerSecond - Stopwatch.GetElapsedTime(animationStart).TotalSeconds)
                    : 0;
                var animationReady = activeId is not null && !animationFailed && closingFrame is null &&
                    startDelay == 0 && frame > lastAnimationFrame;
                if (animationReady && (!preferStatic || staticQueue.Count == 0) && visible.TryGetValue(activeId!, out var animated))
                {
                    if (lastAnimationFrame < 0)
                    {
                        animationStart = Stopwatch.GetTimestamp();
                        delayAnimationStart = false;
                    }
                    lastAnimationFrame = frame;
                    preferStatic = true;
                    var completesCycle = frame >= durationFrames - 1;
                    return BeginWork(animated.Request, animationGeneration,
                        new(completesCycle ? durationFrames - 1 : frame, options.FramesPerSecond), true, completesCycle);
                }
                while (staticQueue.TryDequeue(out var id))
                {
                    if (!visible.TryGetValue(id, out var entry) || !entry.StaticQueued)
                    {
                        continue;
                    }
                    entry.StaticQueued = false;
                    entry.StaticInFlight = true;
                    preferStatic = false;
                    return BeginWork(entry.Request, entry.Generation, options.PosterTime, false);
                }
                if (activeId is not null && !animationFailed)
                {
                    if (closingFrame is not null)
                    {
                        Monitor.Wait(gate);
                    }
                    else
                    {
                        var delay = Math.Max(1, (startDelay > 0 ? startDelay :
                            (lastAnimationFrame + 1d) / options.FramesPerSecond - elapsed) * 1000);
                        Monitor.Wait(gate, TimeSpan.FromMilliseconds(delay));
                    }
                }
                else
                {
                    quiescence.TrySetResult();
                    Monitor.Wait(gate);
                }
            }
            return null;
        }
    }

    private EffectPresetPreviewWork BeginWork(EffectPresetPreviewRequest request, long generation, MediaTime position, bool animated,
        bool completesCycle = false)
    {
        MarkBusy();
        activeWork = new(request, generation, position, animated, new(), completesCycle);
        return activeWork;
    }

    private void ProcessWork(IEffectPresetPreviewRenderer renderer, EffectPresetPreviewWork work)
    {
        SdrVideoFrame? frame = null;
        Exception? error = null;
        var token = work.Cancellation.Token;
        var key = EffectPresetPreviewCacheKey.Create(options, work.Request);
        try
        {
            if (work.IsAnimated || !cache.TryGet(key, out frame))
            {
                frame = renderer.Render(work.Request, work.Position, token);
            }
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            error = failure;
        }
        EffectPresetPreviewResult? result = null;
        lock (gate)
        {
            activeWork = null;
            var entry = visible.GetValueOrDefault(work.Request.PresetId);
            var current = !disposed && entry is not null && ReferenceEquals(entry.Request, work.Request);
            if (!work.IsAnimated && current)
            {
                entry!.StaticInFlight = false;
                if (token.IsCancellationRequested)
                {
                    entry.StaticCompleted = false;
                    QueueStatic(entry);
                }
                else
                {
                    entry.StaticCompleted = true;
                    if (frame is not null)
                    {
                        cache.Add(key, frame);
                    }
                }
            }
            if (!token.IsCancellationRequested && current)
            {
                var delivered = new EffectPresetPreviewResult(work.Request, work.Generation, work.Position, work.IsAnimated, frame, error)
                {
                    CompletesCycle = work.CompletesCycle
                };
                if (IsCurrentCore(delivered))
                {
                    result = delivered;
                    if (work.IsAnimated && error is not null)
                    {
                        animationFailed = true;
                    }
                    else if (work.CompletesCycle)
                    {
                        closingFrame = delivered;
                    }
                }
            }
            work.Cancellation.Dispose();
        }
        if (result is not null && IsCurrent(result))
        {
            present(result);
            if (result.CompletesCycle && !deferLoopUntilPresented)
            {
                CompleteCycle(result);
            }
        }
    }

    private static TaskCompletionSource CompletedSignal()
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.SetResult();
        return signal;
    }

    /// <summary>Immediate rejection of all subsequent requests and late frames; asynchronous shutdown still requires waiting for DisposeAsync.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            closingFrame = null;
            activeId = null;
            visible.Clear();
            staticQueue.Clear();
            activeWork?.Cancellation.Cancel();
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Stop previewing and wait for the worker to release the renderer and native cache on the thread that created it.</summary>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await worker.ConfigureAwait(false);
    }
}

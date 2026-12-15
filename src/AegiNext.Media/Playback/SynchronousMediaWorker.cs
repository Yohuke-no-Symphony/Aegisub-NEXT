using System.Threading.Channels;

namespace AegiNext.Media.Playback;

/// <summary>Synchronous media operations are performed serially using a single dedicated background thread. Only one task can be retained at a time.</summary>
public sealed class SynchronousMediaWorker : IAsyncDisposable
{
    private readonly Channel<Action> jobs = Channel.CreateBounded<Action>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false,
        FullMode = BoundedChannelFullMode.Wait
    });
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread thread;
    private int closing;

    /// <summary>Creates a named thread for the owner of the media resources. The creation, usage, and destruction of resources should be performed through the same instance.</summary>
    public SynchronousMediaWorker(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        thread = new(Run)
        {
            IsBackground = true,
            Name = name
        };
        thread.Start();
    }

    /// <summary>Waiting for the actual result of the operation; Tasks that are currently running will not lose their media resources if the caller cancels the wait operation.</summary>
    public async Task<T> ExecuteAsync<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ThrowIfReentrant();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref closing) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await jobs.Writer.WriteAsync(() =>
            {
                try
                {
                    if (Volatile.Read(ref closing) != 0)
                    {
                        completion.TrySetCanceled(new(true));
                        return;
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    completion.TrySetResult(action());
                }
                catch (OperationCanceledException cancelled)
                {
                    completion.TrySetCanceled(cancelled.CancellationToken);
                }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw new ObjectDisposedException(nameof(SynchronousMediaWorker));
        }
        return await completion.Task.ConfigureAwait(false);
    }

    /// <summary>Execute the operation without returning any value, and wait for it to complete properly.</summary>
    public Task ExecuteAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ExecuteAsync(() =>
        {
            action();
            return true;
        }, cancellationToken);
    }

    /// <summary>Reject new tasks, cancel those that have not yet started, and wait asynchronously for the ongoing tasks to reclaim their resources before exiting the thread.</summary>
    public ValueTask DisposeAsync()
    {
        ThrowIfReentrant();
        if (Interlocked.Exchange(ref closing, 1) == 0)
        {
            jobs.Writer.TryComplete();
        }
        return new(stopped.Task);
    }

    private void ThrowIfReentrant()
    {
        if (Environment.CurrentManagedThreadId == thread.ManagedThreadId)
        {
            throw new InvalidOperationException("Threads dedicated to media operations cannot enter a nested state or wait for themselves to be closed.");
        }
    }

    private void Run()
    {
        try
        {
            while (jobs.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                while (jobs.Reader.TryRead(out var job))
                {
                    job();
                }
            }
        }
        finally
        {
            stopped.TrySetResult();
        }
    }
}

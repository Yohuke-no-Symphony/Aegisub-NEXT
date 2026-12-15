using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace AegiNext.Media.Processes;

/// <summary>Running media tools with timeout settings, maximum output limits, and process tree cancellation features.</summary>
public static class MediaToolProcess
{
    private static readonly TimeSpan cleanupTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Execute the parameter list and wait for exit. If there is a failure, exceeding limits, or cancellation occurs, the sub-processes and their outputs will be reclaimed.</summary>
    public static Task<MediaToolProcessOutput> RunAsync(string executablePath, IReadOnlyList<string> arguments,
        TimeSpan timeout, int outputLimit, int errorLimit, CancellationToken cancellationToken) =>
        RunAsync(executablePath, arguments, timeout, outputLimit, errorLimit, cancellationToken, workingDirectory: null);

    /// <summary>Runs a media tool in a specified directory, which allows relative input and output arguments.</summary>
    public static async Task<MediaToolProcessOutput> RunAsync(string executablePath, IReadOnlyList<string> arguments,
        TimeSpan timeout, int outputLimit, int errorLimit, CancellationToken cancellationToken, string? workingDirectory,
        bool captureStandardOutput = true, MediaToolProcessMonitor? monitor = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(errorLimit);
        if (monitor is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(monitor.InactivityTimeout, TimeSpan.Zero);
        }

        using var deadline = new CancellationTokenSource(timeout);
        using var inactivity = monitor is null ? null : new CancellationTokenSource(monitor.InactivityTimeout);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token,
            inactivity?.Token ?? CancellationToken.None);
        using var process = new Process();
        process.StartInfo = new()
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory ?? string.Empty,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false, true),
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        using var outputReader = process.StandardOutput;
        using var errorReader = process.StandardError;
        void ResetInactivity() => inactivity?.CancelAfter(monitor!.InactivityTimeout);
        var outputLines = monitor?.OnStandardOutputLine is { } observeOutput ? new MediaToolProcessLineReader(observeOutput, ResetInactivity) : null;
        var errorLines = monitor?.OnStandardErrorLine is { } observeError ? new MediaToolProcessLineReader(observeError, ResetInactivity) : null;
        var stdout = captureStandardOutput || outputLines is not null
            ? ReadAsync(outputReader, outputLimit, captureStandardOutput, outputLines, lifetime)
            : DrainAsync(outputReader.BaseStream, lifetime);
        var stderr = ReadAsync(errorReader, errorLimit, true, errorLines, lifetime);
        var completion = Task.WhenAll(stdout, stderr, process.WaitForExitAsync(lifetime.Token));
        try
        {
            process.StandardInput.Close();
            await completion.WaitAsync(lifetime.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
        }
        catch (Exception error)
        {
            var hardDeadlineReached = deadline.IsCancellationRequested;
            var inactivityDeadlineReached = inactivity?.IsCancellationRequested is true;
            await lifetime.CancelAsync().ConfigureAwait(false);
            var cleanupError = await ReclaimAsync(process, completion).ConfigureAwait(false);
            var failure = cancellationToken.IsCancellationRequested
                ? new OperationCanceledException(cancellationToken)
                : stdout.Exception?.InnerException ?? stderr.Exception?.InnerException ?? GetFailure();
            if (cleanupError is not null)
            {
                failure.Data["MediaToolCleanupError"] = cleanupError;
            }

            ExceptionDispatchInfo.Throw(failure);
            throw;

            Exception GetFailure()
            {
                if (hardDeadlineReached)
                {
                    return new TimeoutException($"The media tool exceeded its execution limit of {timeout.TotalSeconds} seconds.");
                }
                if (inactivityDeadlineReached)
                {
                    return new TimeoutException($"The media tool reported no progress for {monitor!.InactivityTimeout.TotalSeconds} seconds.");
                }

                return error;
            }
        }
    }

    private static async Task<string> DrainAsync(Stream stream, CancellationTokenSource lifetime)
    {
        try
        {
            await stream.CopyToAsync(Stream.Null, lifetime.Token).ConfigureAwait(false);
            return string.Empty;
        }
        catch
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<string> ReadAsync(StreamReader reader, int limit, bool capture, MediaToolProcessLineReader? lines,
        CancellationTokenSource lifetime)
    {
        try
        {
            var result = capture ? new StringBuilder(Math.Min(limit, 4096)) : null;
            var buffer = new char[4096];
            while (true)
            {
                var count = await reader.ReadAsync(buffer, lifetime.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    lines?.Complete();
                    return result?.ToString() ?? string.Empty;
                }

                if (result is not null)
                {
                    if (count > limit - result.Length)
                    {
                        throw new InvalidDataException($"Media tool output exceeds the limit of {limit} characters.");
                    }

                    result.Append(buffer, 0, count);
                }

                lines?.Append(buffer.AsSpan(0, count));
            }
        }
        catch
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<Exception?> ReclaimAsync(Process process, Task completion)
    {
        using var grace = new CancellationTokenSource(cleanupTimeout);
        Exception? cleanupError = null;
        try
        {
            await StopAsync(process, grace.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            cleanupError = error;
        }

        var drained = ObserveCompletionAsync(completion);
        await drained.WaitAsync(grace.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return cleanupError ?? (drained.IsCompleted ? null : new TimeoutException("The media tool output could not be drained after termination."));
    }

    private static async Task ObserveCompletionAsync(Task completion) =>
        await completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private static async Task StopAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
    }
}

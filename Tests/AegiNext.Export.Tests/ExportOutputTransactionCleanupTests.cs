using System.Collections.Concurrent;

namespace AegiNext.Export.Tests;

/// <summary>Verified the concurrency idempotence of asynchronous transaction cleanup, as well as the retention of original failures.</summary>
public sealed class ExportOutputTransactionCleanupTests
{
    private const int SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int LOCK_VIOLATION = unchecked((int)0x80070021);

    /// <summary>Concurrent and repeated releases of the same cleanup task can lead to tasks remaining uncompleted until they are fully processed.</summary>
    [Fact]
    public async Task ConcurrentDisposalsWaitForTheSameCleanupTask()
    {
        using var directory = new ExportTestDirectory();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupPaths = new ConcurrentQueue<string>();
        var transaction = new ExportOutputTransaction(Path.Combine(directory.Path, "output.mkv"), async path =>
        {
            cleanupPaths.Enqueue(path);
            await release.Task;
            Directory.Delete(path, true);
        });
        try
        {
            await File.WriteAllTextAsync(transaction.TemporaryOutputPath, "complete output");
            var disposals = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(transaction.DisposeAsync)))
                .WaitAsync(TimeSpan.FromSeconds(5));
            var tasks = disposals.Select(disposal => disposal.AsTask()).ToArray();
            var first = tasks[0];

            Assert.All(tasks, task => Assert.Same(first, task));
            Assert.All(tasks, task => Assert.False(task.IsCompleted));
            Assert.Equal(transaction.TemporaryDirectory, Assert.Single(cleanupPaths));
            Assert.True(Directory.Exists(transaction.TemporaryDirectory));
            Assert.Throws<ObjectDisposedException>(() => transaction.Commit(null, CancellationToken.None));
            release.SetResult();
            await Task.WhenAll(tasks);

            var repeated = transaction.DisposeAsync().AsTask();
            Assert.Same(first, repeated);
            await repeated;
            Assert.Single(cleanupPaths);
            Assert.False(Directory.Exists(transaction.TemporaryDirectory));
        }
        finally
        {
            release.TrySetResult();
            await transaction.DisposeAsync();
        }
    }

    /// <summary>When there is no initial failure, the cleanup process for IO-related issues or permission errors will include the full directory path and the original cause of the problem.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupFailureIncludesTheCompleteDirectoryPath(bool permissionDenied)
    {
        using var directory = new ExportTestDirectory();
        Exception failure = permissionDenied
            ? new UnauthorizedAccessException("Directory access was denied.")
            : new IOException("The temporary video remains locked.", SHARING_VIOLATION);
        var cleanupCalls = 0;
        var transaction = new ExportOutputTransaction(Path.Combine(directory.Path, "字幕 视频.mkv"), path =>
        {
            Assert.True(Path.IsPathFullyQualified(path));
            cleanupCalls++;
            return ValueTask.FromException(failure);
        });

        var task = transaction.DisposeAsync().AsTask();
        var error = await Assert.ThrowsAsync<IOException>(() => task);

        Assert.Contains(transaction.TemporaryDirectory, error.Message, StringComparison.Ordinal);
        Assert.Same(failure, error.InnerException);
        Assert.True(Directory.Exists(transaction.TemporaryDirectory));
        Assert.False(File.Exists(transaction.OutputPath));
        Assert.Same(task, transaction.DisposeAsync().AsTask());
        Assert.Equal(1, cleanupCalls);
    }

    /// <summary>The cleanup process continues to fail. However, the first-time cancellation exceptions, the caller's token, and any final lock-related exceptions are still retained.</summary>
    [Theory]
    [InlineData(SHARING_VIOLATION)]
    [InlineData(LOCK_VIOLATION)]
    public async Task CancellationAndPersistentCleanupFailureRemainAvailable(int hResult)
    {
        using var directory = new ExportTestDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var original = new OperationCanceledException("Export was cancelled.", cancellation.Token);
        var cleanupFailure = new IOException("The temporary video remains locked.", hResult);
        var attempts = 0;
        var delays = 0;
        var transaction = new ExportOutputTransaction(Path.Combine(directory.Path, "output.mkv"), path =>
            ExportTemporaryDirectoryCleanup.DeleteAsync(path, _ =>
            {
                attempts++;
                throw cleanupFailure;
            }, _ =>
            {
                delays++;
                return Task.CompletedTask;
            }));
        transaction.RecordFailure(original);
        transaction.RecordFailure(new InvalidOperationException("A later failure must not replace cancellation."));
        var task = transaction.DisposeAsync().AsTask();
        var repeated = transaction.DisposeAsync().AsTask();

        var error = await Assert.ThrowsAsync<AggregateException>(() => task);

        Assert.Contains(transaction.TemporaryDirectory, error.Message, StringComparison.Ordinal);
        Assert.Collection(error.InnerExceptions,
            failure => Assert.Same(original, failure),
            failure => Assert.Same(cleanupFailure, failure));
        Assert.Equal(cancellation.Token, original.CancellationToken);
        Assert.Equal(8, attempts);
        Assert.Equal(7, delays);
        Assert.Same(task, repeated);
        Assert.Same(error, await Assert.ThrowsAsync<AggregateException>(() => repeated));
        Assert.False(File.Exists(transaction.OutputPath));
    }

    /// <summary>When the caller throws a cancellation exception, and the cleanup process is successful, the same cancellation exception is still received.</summary>
    [Fact]
    public async Task SuccessfulCleanupPreservesTheOriginalCancellation()
    {
        using var directory = new ExportTestDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var original = new OperationCanceledException("Export was cancelled.", cancellation.Token);
        string? temporary = null;

        var error = await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await using var transaction = new ExportOutputTransaction(Path.Combine(directory.Path, "output.mkv"));
            temporary = transaction.TemporaryDirectory;
            await File.WriteAllTextAsync(transaction.TemporaryOutputPath, "partial output");
            transaction.RecordFailure(original);
            throw original;
        });

        Assert.Same(original, error);
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.NotNull(temporary);
        Assert.False(Directory.Exists(temporary));
        Assert.False(File.Exists(Path.Combine(directory.Path, "output.mkv")));
    }

    /// <summary>Non-file system-related errors are propagated according to their original type, and are not categorized as directory deletion errors.</summary>
    [Fact]
    public async Task NonFileSystemCleanupFailureKeepsItsOriginalType()
    {
        using var directory = new ExportTestDirectory();
        var failure = new InvalidOperationException("Unexpected cleanup failure.");
        var transaction = new ExportOutputTransaction(Path.Combine(directory.Path, "output.mkv"), _ => ValueTask.FromException(failure));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.DisposeAsync().AsTask());

        Assert.Same(failure, error);
    }
}

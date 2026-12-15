namespace AegiNext.Export.Tests;

/// <summary>After verifying that the real shared lock on Windows has been released, the temporary files exported can be cleaned up.</summary>
public sealed class ExportWindowsFileLockTests
{
    /// <summary>Exports that have been canceled are still waiting for the exclusive file handle to be released, and the directory deletion is retried asynchronously.</summary>
    [WindowsExportFact]
    public async Task CancellationCleanupWaitsForTheExclusiveVideoHandleToBeReleased()
    {
        using var directory = new ExportTestDirectory();
        using var cancellation = new CancellationTokenSource();
        var transaction = new ExportOutputTransaction(Path.Combine(directory.Path, "output.mkv"));
        using var video = new FileStream(Path.Combine(transaction.TemporaryDirectory, "video.nut"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await cancellation.CancelAsync();
        transaction.RecordFailure(new OperationCanceledException(cancellation.Token));
        try
        {
            var disposal = transaction.DisposeAsync().AsTask();

            Assert.False(disposal.IsCompleted);
            Assert.True(Directory.Exists(transaction.TemporaryDirectory));
            video.Dispose();
            await disposal.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(Directory.Exists(transaction.TemporaryDirectory));
            Assert.False(File.Exists(transaction.OutputPath));
        }
        finally
        {
            video.Dispose();
            await transaction.DisposeAsync();
        }
    }
}

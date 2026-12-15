namespace AegiNext.Export.Tests;

/// <summary>Verifying the commit boundary and asynchronous cleanup will not overwrite existing outputs.</summary>
public sealed class ExportOutputTransactionTests
{
    /// <summary>The commit is executed before the publish, and the temporary directory is deleted asynchronously.</summary>
    [Fact]
    public async Task CommitPublishesOnlyAfterTheCallbackAndDisposalRemovesTemporaryFiles()
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "字幕 视频.MKV");
        string temporary;
        await using (var transaction = new ExportOutputTransaction(output))
        {
            temporary = transaction.TemporaryDirectory;
            var temporaryOutput = transaction.TemporaryOutputPath;
            Assert.Equal(".mkv", transaction.Extension);
            File.WriteAllText(transaction.TemporaryOutputPath, "complete output");
            transaction.Commit(() =>
            {
                Assert.False(File.Exists(output));
                Assert.True(File.Exists(temporaryOutput));
            }, CancellationToken.None);
            Assert.Equal("complete output", File.ReadAllText(output));
        }

        Assert.False(Directory.Exists(temporary));
        Assert.Equal("complete output", File.ReadAllText(output));
    }

    /// <summary>Temporary directories cannot be created when the output file already exists.</summary>
    [Fact]
    public void ExistingOutputIsRejectedBeforeCreatingTemporaryFiles()
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "output.mkv");
        File.WriteAllText(output, "existing output");

        Assert.Throws<IOException>(() => new ExportOutputTransaction(output));

        Assert.Equal("existing output", File.ReadAllText(output));
        Assert.Empty(Directory.GetDirectories(directory.Path));
    }

    /// <summary>Do not enter the commit callback when valid patches are missing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrEmptyOutputCannotEnterTheCommitBoundary(bool empty)
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "output.mkv");
        await using var transaction = new ExportOutputTransaction(output);
        if (empty)
        {
            File.WriteAllText(transaction.TemporaryOutputPath, string.Empty);
        }

        var invoked = false;
        Assert.Throws<InvalidDataException>(() => transaction.Commit(() => invoked = true, CancellationToken.None));

        Assert.False(invoked);
        Assert.False(File.Exists(output));
    }

    /// <summary>When canceling before committing, the caller's token is retained, and publishing is prevented.</summary>
    [Fact]
    public async Task CancellationBeforeTheCommitBoundaryCannotPublish()
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "output.mkv");
        await using var transaction = new ExportOutputTransaction(output);
        File.WriteAllText(transaction.TemporaryOutputPath, "complete output");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var invoked = false;

        var error = Assert.Throws<OperationCanceledException>(() =>
            transaction.Commit(() => invoked = true, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(invoked);
        Assert.False(File.Exists(output));
    }

    /// <summary>Failed to commit the callback, and the original exception is still propagated. The asynchronous release to clean up the rejected output is also failed.</summary>
    [Fact]
    public async Task CallbackFailurePropagatesAndDisposalCleansTheRejectedOutput()
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "output.mkv");
        var failure = new InvalidOperationException("commit rejected");
        string temporary;
        await using (var transaction = new ExportOutputTransaction(output))
        {
            temporary = transaction.TemporaryDirectory;
            File.WriteAllText(transaction.TemporaryOutputPath, "complete output");
            var error = Assert.Throws<InvalidOperationException>(() =>
                transaction.Commit(() => throw failure, CancellationToken.None));
            Assert.Same(failure, error);
        }

        Assert.False(File.Exists(output));
        Assert.False(Directory.Exists(temporary));
    }

    /// <summary>The target files generated during concurrency within the commit boundary remain unchanged.</summary>
    [Fact]
    public async Task AConcurrentOutputCreatedAtTheCommitBoundaryIsNeverOverwritten()
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "output.mkv");
        string temporary;
        await using (var transaction = new ExportOutputTransaction(output))
        {
            temporary = transaction.TemporaryDirectory;
            File.WriteAllText(transaction.TemporaryOutputPath, "complete output");

            Assert.Throws<IOException>(() => transaction.Commit(() =>
                File.WriteAllText(output, "concurrent output"), CancellationToken.None));
        }

        Assert.Equal("concurrent output", File.ReadAllText(output));
        Assert.False(Directory.Exists(temporary));
    }

    /// <summary>Canceling after reaching the commit boundary will not interrupt the approved atomic releases.</summary>
    [Fact]
    public async Task CancellationAfterEnteringTheCommitBoundaryDoesNotInterruptPublishing()
    {
        using var directory = new ExportTestDirectory();
        var output = Path.Combine(directory.Path, "output.mkv");
        await using var transaction = new ExportOutputTransaction(output);
        File.WriteAllText(transaction.TemporaryOutputPath, "complete output");
        using var cancellation = new CancellationTokenSource();

        transaction.Commit(cancellation.Cancel, cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal("complete output", File.ReadAllText(output));
    }
}

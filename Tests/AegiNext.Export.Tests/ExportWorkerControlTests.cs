using AegiNext.Export.Worker;

namespace AegiNext.Export.Tests;

/// <summary>Verifying the control inputs of independent workers and terminating their callback lifecycle processes.</summary>
public sealed class ExportWorkerControlTests
{
    /// <summary>Cancel the command to stop the ongoing export process.</summary>
    [Fact]
    public async Task CancelCommandCancelsTheWorkerToken()
    {
        using var input = new StringReader(ExportWire.CANCEL_COMMAND);
        await using var cancellation = new ExportWorkerCancellation(input, CancellationToken.None);

        await cancellation.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(cancellation.Token.IsCancellationRequested);
        Assert.Null(cancellation.Failure);
        Assert.Throws<OperationCanceledException>(cancellation.ThrowIfCancellationRequested);
    }

    /// <summary>Entering the end of compatibility with single-request hosts does not automatically cancel the export process.</summary>
    [Fact]
    public async Task InputEofDoesNotCancelTheWorker()
    {
        using var input = new StringReader(string.Empty);
        await using var cancellation = new ExportWorkerCancellation(input, CancellationToken.None);

        await cancellation.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(cancellation.Token.IsCancellationRequested);
        cancellation.ThrowIfCancellationRequested();
    }

    /// <summary>An unknown control command error occurred, resulting in the cancellation of the ongoing export process.</summary>
    [Fact]
    public async Task UnknownCommandPreservesProtocolFailure()
    {
        using var input = new StringReader("unknown");
        await using var cancellation = new ExportWorkerCancellation(input, CancellationToken.None);

        await cancellation.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(cancellation.Token.IsCancellationRequested);
        var error = Assert.Throws<InvalidDataException>(cancellation.ThrowIfCancellationRequested);
        Assert.Same(cancellation.Failure, error);
        Assert.Contains("unknown control command", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Failed to control the input reading. The original error will remain unresolved, and the process will not be terminated with a successful outcome.</summary>
    [Fact]
    public async Task InputFailureCancelsAndPreservesTheOriginalError()
    {
        using var input = new ExportControlTestReader();
        await using var cancellation = new ExportWorkerCancellation(input, CancellationToken.None);
        var failure = new IOException("control pipe failed");
        input.Fail(failure);

        await cancellation.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(cancellation.Token.IsCancellationRequested);
        Assert.Same(failure, Assert.Throws<IOException>(cancellation.ThrowIfCancellationRequested));
    }

    /// <summary>The cancellation signal sent by the host can still interrupt the export process.</summary>
    [Fact]
    public async Task ExternalCancellationReachesTheWorkerToken()
    {
        using var external = new CancellationTokenSource();
        using var input = new ExportControlTestReader();
        await using var cancellation = new ExportWorkerCancellation(input, external.Token);

        await external.CancelAsync();
        await cancellation.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(cancellation.Token.IsCancellationRequested);
        Assert.Null(cancellation.Failure);
        Assert.Throws<OperationCanceledException>(cancellation.ThrowIfCancellationRequested);
    }

    /// <summary>Wait for the cancellation callback to complete before releasing the controller, to prevent native callbacks from accessing the released token source.</summary>
    [Fact]
    public async Task DisposalWaitsForTheCancellationCallbackToFinish()
    {
        using var input = new ExportControlTestReader();
        var cancellation = new ExportWorkerCancellation(input, CancellationToken.None);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellation.Token.Register(() =>
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
        });
        try
        {
            input.Send(ExportWire.CANCEL_COMMAND);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var disposal = cancellation.DisposeAsync().AsTask();

            Assert.False(disposal.IsCompleted);
            Assert.False(cancellation.Completion.IsCompleted);
            release.TrySetResult();
            await disposal.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            release.TrySetResult();
            input.Send(null);
            await cancellation.DisposeAsync();
        }
    }
}

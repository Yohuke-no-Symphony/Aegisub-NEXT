using System.Diagnostics.CodeAnalysis;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Media.Analysis;
using AegiNext.Media.Audio;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class AudioRecoveryDiagnosticsTests
{
    /// <summary>After the media opening task is completed, the preview callback can still schedule independent audio restoration processes, and continue to respond to MCP control.</summary>
    [Fact]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure", Justification = "The context drains all dispatch callbacks before the gate is disposed.")]
    public async Task PreviewRecoversAudioAfterTheMediaOpenTaskHasFinished()
    {
        var firstOutput = new CalibrationAudioOutput("speaker");
        var nextOutput = new CalibrationAudioOutput("headphones");
        var seekTarget = new MediaTime(1);
        var failureFrameTime = new MediaTime(26, 25);
        var timeout = TimeSpan.FromSeconds(5);
        var seekFrameContext = new TaskCompletionSource<AegiTaskExecutionContext?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recoveryRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        using var dispatchGate = new SemaphoreSlim(1, 1);
        await using var context = new WorkspaceSessionTestContext(controllerFactory: publish => new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, MediaTime.Zero, new(3), 1)),
            (_, _, position) => new(_ => new PreviewTestSource(10, 0, 1000, 1040, 1100, 2000, 2500), externalPosition: position),
            () => new PreviewTestConverter(), (action, token) => DispatchAsync(dispatchGate, action, token), update =>
            {
                var clockFailed = update.Frame is not null && update.Snapshot.State == VideoPlaybackState.PLAYING &&
                    update.Snapshot.PresentedFrameTime == failureFrameTime;
                if (clockFailed)
                {
                    firstOutput.Quality = AudioClockQuality.UNAVAILABLE;
                }

                publish(update);
                if (update.Frame is not null && update.Snapshot.PresentedFrameTime == seekTarget)
                {
                    seekFrameContext.TrySetResult(AegiTaskExecutionContext.Current);
                }
                if (clockFailed)
                {
                    recoveryRequested.TrySetResult();
                }
            }, (_, _, position, _) => Task.FromResult(new AudioPlaybackSession(new CalibrationAudioSource(),
                Interlocked.Increment(ref opens) == 1 ? firstOutput : nextOutput, position))),
            analysisSessionFactory: (path, _, mapping, duration, directory, options, budget) =>
                new(_ => new AnalysisBudgetSource(3L * WaveformAnalyzer.SAMPLE_RATE), mapping, duration,
                    cacheDirectory: directory, cacheIdentity: path, options: options, workerBudget: budget));
        await context.InitializeAsync();
        var session = context.Session;
        await session.OpenMediaAsync(Path.Combine(context.DirectoryPath, "recover-after-task.mkv"), false).WaitAsync(timeout);
        await session.SeekMcpPreviewAsync(seekTarget, CancellationToken.None).WaitAsync(timeout);
        Assert.Null(await seekFrameContext.Task.WaitAsync(timeout));

        await session.SetMcpPlaybackAsync(true, CancellationToken.None).WaitAsync(timeout);
        firstOutput.Consume(2400);
        await recoveryRequested.Task.WaitAsync(timeout);
        await session.AudioCalibrationCompletion.WaitAsync(timeout);

        Assert.Equal(2, opens);
        Assert.Equal("headphones", session.AudioClock?.DeviceId);
        Assert.Equal(VideoPlaybackState.PLAYING, session.Controller.Snapshot.State);
        Assert.Null(session.Controller.Snapshot.Error);
        Assert.Null(session.Controller.Snapshot.AudioError);

        await session.SetMcpPlaybackAsync(false, CancellationToken.None).WaitAsync(timeout);
        Assert.Equal(VideoPlaybackState.PAUSED, session.Controller.Snapshot.State);
        await session.SeekMcpPreviewAsync(new(2), CancellationToken.None).WaitAsync(timeout);
        Assert.Equal(new MediaTime(2), session.ProjectPosition);
        await session.SetMcpPlaybackAsync(true, CancellationToken.None).WaitAsync(timeout);
        Assert.Equal(VideoPlaybackState.PLAYING, session.Controller.Snapshot.State);
    }

    /// <summary>Earlier UI ticks during the device recovery process cannot be displayed again after the recovery is complete. This means that any error messages that became invalid during this period will no longer be visible.</summary>
    [Fact]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure", Justification = "The context drains all dispatch callbacks before the gate is disposed.")]
    public async Task ACompletedOutputRecoveryCannotRestoreAnErrorFromAnEarlierTickSnapshot()
    {
        var firstOutput = new CalibrationAudioOutput("speaker");
        var nextOutput = new CalibrationAudioOutput("headphones");
        var enteredFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capturedTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        using var dispatchGate = new SemaphoreSlim(1, 1);
        await using var context = new WorkspaceSessionTestContext(controllerFactory: update => new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, MediaTime.Zero, new(20), 1)),
            (_, _, position) => new(_ => new PreviewTestSource(10, 0, 1000, 2000, 5000, 10000), externalPosition: position),
            () => new PreviewTestConverter(), (action, token) => DispatchAsync(dispatchGate, action, token), update,
            async (_, _, position, token) =>
            {
                if (Interlocked.Increment(ref opens) == 1)
                {
                    return new(new CalibrationAudioSource(), firstOutput, position);
                }
                enteredFactory.TrySetResult();
                await releaseFactory.Task.WaitAsync(token);
                return new(new CalibrationAudioSource(), nextOutput, position);
            }));
        Task? oldTick = null;
        try
        {
            await context.InitializeAsync();
            var session = context.Session;
            await session.Controller.OpenAsync("recover-diagnostic.mkv");
            await session.Controller.PlayAsync();
            firstOutput.Quality = AudioClockQuality.UNAVAILABLE;
            session.Tick();
            await enteredFactory.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(session.Controller.Snapshot.AudioError);
            Assert.True(await dispatchGate.WaitAsync(TimeSpan.FromSeconds(5)));
            try
            {
                session.ViewModel.Preview.FileTitle = "Force an earlier snapshot across output recovery";
                session.ViewModel.Preview.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == "FileTitle")
                    {
                        capturedTick.TrySetResult();
                        releaseTick.Task.GetAwaiter().GetResult();
                    }
                };
                oldTick = Task.Run(session.Tick);
                await capturedTick.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                dispatchGate.Release();
            }
            releaseFactory.TrySetResult();
            await session.AudioCalibrationCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(session.Controller.Snapshot.AudioError);
            releaseTick.TrySetResult();
            await oldTick.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(session.LastError);
            Assert.Null(session.ViewModel.Error);
            Assert.Equal(AudioClockQuality.SYSTEM, session.AudioClock!.Quality);
            Assert.Equal(2, opens);
        }
        finally
        {
            releaseFactory.TrySetResult();
            releaseTick.TrySetResult();
            if (oldTick is not null)
            {
                await oldTick.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }

    private static async Task DispatchAsync(SemaphoreSlim dispatchGate, Action action, CancellationToken cancellationToken)
    {
        await dispatchGate.WaitAsync(cancellationToken);
        try
        {
            action();
        }
        finally
        {
            dispatchGate.Release();
        }
    }
}

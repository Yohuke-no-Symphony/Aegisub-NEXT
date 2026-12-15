using System.Threading.Channels;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Rendering;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Tests.Controllers;

/// <summary>Displaying callbacks does not occupy the playback control lock. Resources are reclaimed after the callback process is completed.</summary>
public sealed class VideoPreviewPresentationOwnershipTests
{
    /// <summary>The slow canvas rendering mechanism still allows other threads to read and process paused states.</summary>
    [Fact]
    public async Task ASlowPresentationDoesNotBlockSnapshotReadersOrPauseAcceptance()
    {
        var source = new PreviewTestSource(10, 0, 1000, 2000, 3000, 4000, 5000);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        var block = 0;
        var initialFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var controller = new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, MediaTime.Zero, new(6))),
            (_, _) => new(_ => source), () => new PreviewTestConverter(), Dispatch, update =>
            {
                if (update.Frame is null)
                {
                    return;
                }
                initialFrame.TrySetResult();
                if (Interlocked.Exchange(ref block, 0) != 0)
                {
                    entered.TrySetResult();
                    Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
                }
            });
        await controller.OpenAsync("slow-present.mkv");
        await initialFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Volatile.Write(ref block, 1);
        var seek = controller.SeekAsync(new(2));
        Task? pause = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var snapshot = await Task.Run(() => controller.Snapshot).WaitAsync(TimeSpan.FromSeconds(1));
            Assert.Equal(VideoPlaybackState.PAUSED, snapshot.State);
            var accepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pause = Task.Run(async () =>
            {
                var operation = controller.PauseAsync();
                accepted.TrySetResult();
                await operation;
            });
            await accepted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        }
        finally
        {
            release.Set();
            try
            {
                await seek.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException)
            {
            }
            if (pause is not null)
            {
                await pause.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        await controller.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, source.DisposeCount);
        Assert.All(source.IssuedFrames, frame => Assert.Equal(1, frame.DisposeCount));
    }

    /// <summary>When playing and pausing at the same source frame, commit to retain the exact image of the source time.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public async Task PausingInsideTheDisplayedFrameReplacesItsPlaybackSurface(long originMilliseconds)
    {
        var clock = new ManualPlaybackTimeProvider();
        var catalog = new PreviewFrameCatalog();
        var origin = new MediaTime(originMilliseconds, 1000);
        var asset = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, "continuous-to-precise.mkv");
        var document = new ProjectDocument
        {
            Width = 1, Height = 1, Assets = [asset], Media = new(asset.Id, 0, null, origin),
            Layers = [new()
            {
                Kind = LayerKind.SHAPE, Shape = new(ShapeKind.RECTANGLE, 1, 1),
                Fill = new(1, 0, 0), Start = new(120, 1000), End = new(1)
            }]
        };
        var state = new ProjectPreviewState(document, Path.GetTempPath(), CanComposeOnCanvas: true);
        var precise = new PreviewTestConverter();
        var updates = Channel.CreateUnbounded<VideoPreviewUpdate>();
        await using var controller = new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, origin, new(4))),
            (_, _) => new(_ => new PreviewTestSource(10, originMilliseconds, originMilliseconds + 100,
                originMilliseconds + 2000, originMilliseconds + 3000), clock),
            () => new ProjectPreviewConverter(() => state, previewFrames: catalog,
                createConverter: options => options.OptimizeForPlayback ? new PreviewTestConverter() : precise),
            Dispatch, update =>
            {
                if (update.Frame is not null)
                {
                    updates.Writer.TryWrite(update);
                }
            });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await controller.OpenAsync("continuous-to-precise.mkv");
        var initial = await updates.Reader.ReadAsync(deadline.Token);
        Assert.False(catalog.FindIdentity(initial.Frame!)!.ComposeOnCanvas);
        await controller.PlayAsync();
        await clock.WaitForScheduledTimerAsync().WaitAsync(deadline.Token);
        clock.Advance(TimeSpan.FromMilliseconds(125));
        var playing = await updates.Reader.ReadAsync(deadline.Token);
        Assert.Equal(origin + new MediaTime(1, 10), playing.Snapshot.PresentedFrameTime);
        Assert.Equal(new MediaTime(1, 10), catalog.FindIdentity(playing.Frame!)!.Time);
        Assert.True(catalog.FindIdentity(playing.Frame!)!.ComposeOnCanvas);
        Assert.True(playing.PlaybackPresentationLifetime.CanBeCanceled);
        Assert.False(playing.PlaybackPresentationLifetime.IsCancellationRequested);
        var handoff = Assert.IsType<PlaybackPauseHandoff>(playing.PauseHandoff);
        Assert.False(handoff.IsHolding);
        var holdingWhenCancelled = false;
        using var registration = playing.PlaybackPresentationLifetime.Register(() => holdingWhenCancelled = handoff.IsHolding);

        precise.BlockNextConversion();
        try
        {
            await controller.PauseAsync().WaitAsync(deadline.Token);
            await precise.Entered.Task.WaitAsync(deadline.Token);
            Assert.True(playing.PlaybackPresentationLifetime.IsCancellationRequested);
            Assert.True(holdingWhenCancelled);
            Assert.True(handoff.IsHolding);
            Assert.False(updates.Reader.TryPeek(out _));
        }
        finally
        {
            precise.Release();
        }
        var paused = await updates.Reader.ReadAsync(deadline.Token);
        Assert.Equal(VideoPlaybackState.PAUSED, paused.Snapshot.State);
        Assert.Equal(origin + new MediaTime(125, 1000), paused.Snapshot.Position);
        Assert.False(paused.PlaybackPresentationLifetime.CanBeCanceled);
        Assert.Null(paused.PauseHandoff);
        Assert.True(handoff.IsHolding);
        Assert.Equal(playing.Snapshot.PresentedFrameTime, paused.Snapshot.PresentedFrameTime);
        Assert.Equal(playing.Snapshot.PresentedFrameEnd, paused.Snapshot.PresentedFrameEnd);
        Assert.False(catalog.FindIdentity(paused.Frame!)!.ComposeOnCanvas);
        Assert.Equal(new MediaTime(125, 1000), catalog.FindIdentity(paused.Frame!)!.Time);
        Assert.Equal(255, paused.Frame!.Pixels.Span[2]);
        Assert.NotSame(playing.Frame, paused.Frame);
    }

    /// <summary>The new command rolls back the suspension of the transition. The old transitions that are currently blocked cannot overwrite subsequent frames.</summary>
    [Theory]
    [InlineData("resume")]
    [InlineData("seek")]
    [InlineData("replace")]
    [InlineData("invalidate")]
    [InlineData("close")]
    public async Task SupersedingABlockedPauseRejectsTheInFlightConversion(string command)
    {
        var clock = new ManualPlaybackTimeProvider();
        var converter = new PreviewTestConverter();
        Task? replacement = null;
        var updates = Channel.CreateUnbounded<VideoPreviewUpdate>();
        await using var controller = new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, MediaTime.Zero, new(5))),
            (_, _) => new(_ => new PreviewTestSource(10, 0, 100, 200, 500, 3000, 4000), clock),
            () => converter.DisposeCount == 0 ? converter : new PreviewTestConverter(), Dispatch, update =>
            {
                if (update.Frame is not null)
                {
                    updates.Writer.TryWrite(update);
                }
            });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await controller.OpenAsync("replaced-pause.mkv");
        await updates.Reader.ReadAsync(deadline.Token);
        await controller.PlayAsync();
        await clock.WaitForScheduledTimerAsync().WaitAsync(deadline.Token);
        clock.Advance(TimeSpan.FromMilliseconds(125));
        var first = await updates.Reader.ReadAsync(deadline.Token);
        var handoff = Assert.IsType<PlaybackPauseHandoff>(first.PauseHandoff);
        await clock.WaitForScheduledTimerAsync().WaitAsync(deadline.Token);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var second = await updates.Reader.ReadAsync(deadline.Token);
        Assert.Same(handoff, second.PauseHandoff);
        Assert.False(handoff.IsHolding);

        converter.BlockNextConversion();
        try
        {
            await controller.PauseAsync().WaitAsync(deadline.Token);
            await converter.Entered.Task.WaitAsync(deadline.Token);
            Assert.True(handoff.IsHolding);
            switch (command)
            {
                case "resume":
                    await controller.PlayAsync().WaitAsync(deadline.Token);
                    break;
                case "seek":
                    await controller.SeekAsync(new(3)).WaitAsync(deadline.Token);
                    break;
                case "replace":
                    replacement = controller.OpenAsync("replacement.mkv");
                    break;
                case "invalidate":
                    controller.InvalidatePreview();
                    break;
                case "close":
                    _ = controller.CloseAsync();
                    break;
            }
            Assert.Equal(command == "resume", handoff.IsHolding);
        }
        finally
        {
            converter.Release();
        }
        if (command == "resume")
        {
            await clock.WaitForScheduledTimerAsync().WaitAsync(deadline.Token);
            clock.Advance(TimeSpan.FromMilliseconds(300));
            var resumed = await updates.Reader.ReadAsync(deadline.Token);
            Assert.Equal(new MediaTime(1, 2), resumed.Snapshot.PresentedFrameTime);
            Assert.NotNull(resumed.PauseHandoff);
            Assert.NotSame(handoff, resumed.PauseHandoff);
            Assert.False(resumed.PauseHandoff.IsHolding);
            Assert.True(resumed.PauseHandoff.SharesPresentationWith(handoff));
        }
        if (command == "seek")
        {
            var sought = await updates.Reader.ReadAsync(deadline.Token);
            Assert.Equal(new MediaTime(3), sought.Snapshot.PresentedFrameTime);
            Assert.Null(sought.PauseHandoff);
        }
        if (replacement is not null)
        {
            await replacement.WaitAsync(deadline.Token);
            var opened = await updates.Reader.ReadAsync(deadline.Token);
            Assert.Equal(Path.GetFullPath("replacement.mkv"), opened.Snapshot.FilePath);
            Assert.Equal(MediaTime.Zero, opened.Snapshot.PresentedFrameTime);
            Assert.Null(opened.PauseHandoff);
        }
        await controller.CloseAsync().WaitAsync(deadline.Token);
        Assert.False(updates.Reader.TryPeek(out _));
    }

    private static Task Dispatch(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }
}

using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Media.Audio;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Tests.Controllers;

/// <summary>Verifying the ownership relationship between the positioning operation, preview refresh, and subsequent playback commands.</summary>
public sealed class VideoPreviewTransportSeekTests
{
    /// <summary>Updating the image quality will only render the old images ineffective. The ongoing media positioning cannot be canceled.</summary>
    [Fact]
    public async Task QualityInvalidationDoesNotCancelThePendingMediaSeek()
    {
        var frames = new PreviewTestSource(10, 0, 1000, 2000, 3000, 4000, 5000);
        var source = new BlockingPreviewSeekSource(frames);
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("seek-quality.mkv");
        source.BlockNextSeek();
        var seek = controller.SeekAsync(new(2));
        try
        {
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            controller.InvalidatePreview();
            source.Release();
            await seek.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(new MediaTime(2), controller.Snapshot.Position);
            Assert.Equal(VideoPlaybackState.PAUSED, controller.Snapshot.State);
            Assert.Null(controller.Snapshot.Error);
            Assert.Null(controller.Snapshot.AudioError);
        }
        finally
        {
            source.Release();
        }
    }

    /// <summary>The playback positioning process retains both the pause/play intention and the actual output gain.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TransportSeekKeepsTheRequestedPlayingStateAndGain(bool playing, bool muted)
    {
        var source = new BlockingPreviewSeekSource(new(10, 0, 1000, 2000, 3000, 4000, 5000));
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("seek-state.mkv");
        controller.SetVolume(0.35F);
        controller.SetMuted(muted);
        if (playing)
        {
            await controller.PlayAsync();
        }
        await controller.SeekForPlaybackAsync(new(2), playing);

        Assert.Equal(playing ? VideoPlaybackState.PLAYING : VideoPlaybackState.PAUSED, controller.Snapshot.State);
        Assert.Equal(new MediaTime(2), controller.Snapshot.Position);
        Assert.Equal(!playing, output.Paused);
        Assert.Equal(muted ? 0 : 0.35F, output.Gain);
        output.Consume(2400);
        Assert.Equal(playing ? new MediaTime(41, 20) : new(2), controller.Snapshot.Position);
        Assert.Null(controller.Snapshot.AudioError);
    }

    /// <summary>During playback, the step function will pause the audio. When playback resumes, the audio clock will continue from the starting point of the target frame.</summary>
    [Fact]
    public async Task SteppingWhilePlayingResumesAudioFromTheSelectedFrame()
    {
        var source = new BlockingPreviewSeekSource(new(10, 0, 40, 120, 160));
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("step-audio.mkv");
        await controller.PlayAsync();
        output.Consume(2400);
        await controller.StepFrameAsync(controller.Snapshot.Position, true);

        Assert.True(output.Paused);
        Assert.Equal(VideoPlaybackState.PAUSED, controller.Snapshot.State);
        Assert.Equal(new MediaTime(120, 1000), controller.Snapshot.Position);
        await controller.PlayAsync();
        output.Consume(480);
        Assert.Equal(new MediaTime(130, 1000), controller.Snapshot.Position);
        Assert.Null(controller.Snapshot.AudioError);
    }

    /// <summary>Changing the quality during dragging does not affect the positioning requests that are currently being processed.</summary>
    [Fact]
    public async Task QualityRefreshDuringABlockedPlayingSeekWaitsWithoutSubmittingAPausedSeek()
    {
        var source = new BlockingPreviewSeekSource(new(10, 0, 1000, 2000, 3000, 4000, 5000));
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("playing-seek-quality.mkv");
        await controller.PlayAsync();
        source.BlockNextSeek();
        var seek = controller.SeekForPlaybackAsync(new(2), true);
        try
        {
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            controller.InvalidatePreview();
            var refresh = controller.RefreshPausedPreviewAsync();
            source.Release();
            await Task.WhenAll(seek, refresh).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(VideoPlaybackState.PLAYING, controller.Snapshot.State);
            Assert.False(output.Paused);
            Assert.Equal(1, source.SeekTargets.Count(target => target == new MediaTime(2)));
            output.Consume(2400);
            Assert.Equal(new MediaTime(41, 20), controller.Snapshot.Position);
        }
        finally
        {
            source.Release();
        }
    }

    /// <summary>The new pause mechanism has control over the process. It cannot be resumed by the old system's delayed recovery phase.</summary>
    [Fact]
    public async Task ANewerPausePreventsAnOlderBlockedSeekFromResumingAudioOrVideo()
    {
        var source = new BlockingPreviewSeekSource(new(10, 0, 1000, 2000, 3000, 4000, 5000));
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        var starts = 0;
        output.PlaybackStarted = () => Interlocked.Increment(ref starts);
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("seek-pause.mkv");
        await controller.PlayAsync();
        source.BlockNextSeek();
        var seek = controller.SeekForPlaybackAsync(new(2), true);
        try
        {
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var pause = controller.PauseAsync();
            source.Release();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => seek.WaitAsync(TimeSpan.FromSeconds(5)));
            await pause.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(VideoPlaybackState.PAUSED, controller.Snapshot.State);
            Assert.True(output.Paused);
            Assert.Equal(1, starts);
        }
        finally
        {
            source.Release();
        }
    }

    /// <summary>The latest identified targets will be used to replace the old ones, along with the corresponding playback intentions.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewerSeekOwnsBothTheTargetAndThePlayingIntent(bool resume)
    {
        var frames = new PreviewTestSource(10, 0, 1000, 2000, 3000, 4000, 5000);
        var source = new BlockingPreviewSeekSource(frames);
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("seek-latest.mkv");
        await controller.PlayAsync();
        source.BlockNextSeek();
        var first = controller.SeekForPlaybackAsync(new(2), true);
        try
        {
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var latest = controller.SeekForPlaybackAsync(new(4), resume);
            source.Release();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));
            await latest.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new MediaTime(4), controller.Snapshot.Position);
            Assert.Equal(resume ? VideoPlaybackState.PLAYING : VideoPlaybackState.PAUSED, controller.Snapshot.State);
            Assert.Equal(!resume, output.Paused);
        }
        finally
        {
            source.Release();
        }
        await controller.CloseMediaAsync();
        Assert.Equal(1, frames.DisposeCount);
        Assert.All(frames.IssuedFrames, frame => Assert.Equal(1, frame.DisposeCount));
    }

    /// <summary>When the function is disabled, any unfinished positioning processes will be canceled. The old recovery phase cannot be reopened, and audio/video output will not be available again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingDuringABlockedSeekCannotResumeTheRetiredMedia(bool closeController)
    {
        var frames = new PreviewTestSource(10, 0, 1000, 2000, 3000, 4000, 5000);
        var source = new BlockingPreviewSeekSource(frames);
        var output = new PreviewAudioOutput { ClockQuality = AudioClockQuality.SYSTEM };
        await using var controller = CreateController(source, output);
        await controller.OpenAsync("seek-close.mkv");
        await controller.PlayAsync();
        source.BlockNextSeek();
        var seek = controller.SeekForPlaybackAsync(new(2), true);
        try
        {
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var close = closeController ? controller.CloseAsync() : controller.CloseMediaAsync();
            await close.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => seek.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(closeController ? VideoPlaybackState.CLOSED : VideoPlaybackState.CREATED, controller.Snapshot.State);
            Assert.False(controller.Snapshot.AudioAvailable);
            Assert.True(output.Paused);
            Assert.Equal(1, output.DisposeCount);
            Assert.Equal(1, frames.DisposeCount);
            Assert.All(frames.IssuedFrames, frame => Assert.Equal(1, frame.DisposeCount));
        }
        finally
        {
            source.Release();
        }
    }

    private static VideoPreviewController CreateController(BlockingPreviewSeekSource source, PreviewAudioOutput output)
    {
        return new((_, _) => Task.FromResult(new VideoPreviewMedia(0, MediaTime.Zero, new(6), 1)),
            (_, _, clock) => new(_ => source, externalPosition: clock),
            () => new PreviewTestConverter(), Dispatch, _ => { },
            (_, _, position, _) => Task.FromResult(new AudioPlaybackSession(new PreviewAudioSource(), output, position)));
    }

    private static Task Dispatch(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }
}

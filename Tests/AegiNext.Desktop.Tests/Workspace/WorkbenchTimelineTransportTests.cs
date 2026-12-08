using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Media.Audio;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class WorkbenchTimelineTransportTests
{
    [Fact]
    public async Task SelectionStartsAtCurrentPositionAndReturnsToTheStartOnTheNextPass()
    {
        var source = new PreviewTestSource(10, 3000, 3040, 3100, 3200, 3600, 3990);
        var audioSource = new PreviewAudioSource();
        var output = new PreviewAudioOutput();
        var clock = new ManualPlaybackTimeProvider();
        await using var context = new WorkspaceSessionTestContext(controllerFactory: update => new VideoPreviewController(
            (_, _) => Task.FromResult(new VideoPreviewMedia(0, new(3), new MediaTime(1), 1)),
            (_, _, position) => new(_ => source, clock, externalPosition: position),
            () => new PreviewTestConverter(), Dispatch, update,
            (_, _, position, _) => Task.FromResult(new AudioPlaybackSession(audioSource, output, position))));
        await context.InitializeAsync();
        var session = context.Session;
        await session.Controller.OpenAsync("timeline-range.mkv");
        await session.SeekProjectTimeAsync(new(1, 5));
        await session.SetTimelinePlaybackRangeAsync(new(new(1, 10), new(3, 5)));

        await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);

        Assert.Equal(new MediaTime(16, 5), audioSource.LastSeek);
        Assert.Equal(new MediaTime(1, 5), session.ProjectPosition);
        output.Consume(48_000);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (session.Controller.Snapshot.State != VideoPlaybackState.ENDED || session.Controller.IsRangePlaybackActive)
        {
            output.Consume(48_000);
            clock.Advance(TimeSpan.FromMilliseconds(5));
            await Task.Delay(5, timeout.Token);
        }
        Assert.Equal(new MediaTime(3, 5), session.ProjectPosition);

        await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);
        Assert.Equal(new MediaTime(31, 10), audioSource.LastSeek);
        Assert.Equal(new MediaTime(1, 10), session.ProjectPosition);

        await session.SeekProjectTimeAsync(new(4, 5));
        Assert.Equal(new MediaTime(4, 5), session.ProjectPosition);
        Assert.False(session.IsTransportPlaybackRequested);
        Assert.NotNull(session.ViewModel.Timeline.PlaybackRange);

        var starts = 0;
        output.PlaybackStarted = () => Interlocked.Increment(ref starts);
        session.ViewModel.Timeline.PlaybackRange = null;
        session.ViewModel.Preview.IsLoopPlaybackEnabled = true;
        await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);
        Assert.Equal(new MediaTime(19, 5), audioSource.LastSeek);
        while (Volatile.Read(ref starts) < 2)
        {
            output.Consume(48_000);
            clock.Advance(TimeSpan.FromMilliseconds(5));
            await Task.Delay(5, timeout.Token);
        }
        Assert.Equal(new MediaTime(3), audioSource.LastSeek);
        await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);
        Assert.False(session.IsTransportPlaybackRequested);
    }

    private static Task Dispatch(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }
}

using AegiNext.Core.Timing;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Controllers;

public sealed partial class VideoPreviewController
{
    internal Task BeginInteractiveSeekAsync()
    {
        lock (gate)
        {
            CancelPlaybackRangeUnderLock();
        }
        return ExecuteAsync(async (run, session, operationRevision) =>
        {
            await ClearMediaRangeAsync(run, session, operationRevision).ConfigureAwait(false);
            Task pause;
            lock (gate)
            {
                ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                pause = Task.WhenAll(SubmitAudioCommandAsync(run, operationRevision, audio => audio.PauseAsync()),
                    session.Snapshot.State == VideoPlaybackState.PLAYING ? session.PauseAsync() : Task.CompletedTask);
            }
            await pause.ConfigureAwait(false);
        }, true);
    }

    /// <summary>
    /// The playback is scheduled based on the original media time, taking into account the user's playback intentions. However, subsequent playback commands render all previous transactions ineffective.
    /// Stay in the final position until the media ends, without initiating any empty audio output.
    /// </summary>
    public Task SeekForPlaybackAsync(MediaTime target, bool resumePlayback)
    {
        return SeekCoreAsync(target, resumePlayback);
    }

    internal Task StepFrameAsync(MediaTime position, bool forward)
    {
        return SeekCoreAsync(position, false, forward ? VideoPreviewSeekMode.NEXT_FRAME : VideoPreviewSeekMode.PREVIOUS_FRAME);
    }

    internal Task SeekInteractiveAsync(MediaTime target)
    {
        return SeekCoreAsync(target, false, VideoPreviewSeekMode.INTERACTIVE);
    }

    internal Task CompleteInteractiveSeekAsync(MediaTime target, bool resumePlayback)
    {
        return SeekCoreAsync(target, resumePlayback, VideoPreviewSeekMode.INTERACTIVE_COMPLETION);
    }

    private Task SeekCoreAsync(MediaTime target, bool resumePlayback, VideoPreviewSeekMode mode = VideoPreviewSeekMode.TRANSPORT)
    {
        lock (gate)
        {
            CancelPlaybackRangeUnderLock();
            if (!closed && pendingSeek is { IsCompleted: false } && pendingSeekTarget == target &&
                pendingSeekResumePlayback == resumePlayback && pendingSeekEpoch == epoch &&
                pendingSeekSequence == commandSequence && pendingSeekPresentationRevision == revision && pendingSeekMode == mode)
            {
                return pendingSeek;
            }

            pendingSeek = ExecuteAsync(async (run, session, operationRevision) =>
            {
                var interactive = mode is VideoPreviewSeekMode.INTERACTIVE or VideoPreviewSeekMode.INTERACTIVE_COMPLETION;
                await ClearMediaRangeAsync(run, session, operationRevision).ConfigureAwait(false);
                if (!interactive)
                {
                    await SubmitAudioCommandAsync(run, operationRevision, audio => audio.PauseAsync()).ConfigureAwait(false);
                }
                while (true)
                {
                    Task seek;
                    Task cachedPreview;
                    long presentationRevision;
                    lock (gate)
                    {
                        ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                        presentationRevision = revision;
                        if (mode is VideoPreviewSeekMode.PREVIOUS_FRAME or VideoPreviewSeekMode.NEXT_FRAME)
                        {
                            run.SeekPreviewState = null;
                            seek = session.StepFrameAsync(target, mode == VideoPreviewSeekMode.NEXT_FRAME, run.Token);
                        }
                        else
                        {
                            seek = session.SeekAsync(target);
                            CaptureSeekPreviewStateUnderLock(run, session, target);
                        }
                        cachedPreview = mode == VideoPreviewSeekMode.INTERACTIVE
                            ? StartCachedPreviewUnderLock(run, session, target, presentationRevision)
                            : Task.CompletedTask;
                    }
                    await Task.WhenAll(seek, cachedPreview).ConfigureAwait(false);
                    if (!interactive ||
                        await WaitForSeekPresentationAsync(run, session, operationRevision, presentationRevision).ConfigureAwait(false) ||
                        mode == VideoPreviewSeekMode.INTERACTIVE)
                    {
                        break;
                    }
                }

                if (mode != VideoPreviewSeekMode.INTERACTIVE)
                {
                    await SubmitAudioCommandAsync(run, operationRevision,
                        audio => audio.SeekAsync(session.Snapshot.Position)).ConfigureAwait(false);
                }

                lock (gate)
                {
                    ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                    if (!resumePlayback || session.Snapshot.State == VideoPlaybackState.ENDED)
                    {
                        return;
                    }
                }
                await SubmitAudioCommandAsync(run, operationRevision, audio => audio.PlayAsync()).ConfigureAwait(false);
                Task play;
                lock (gate)
                {
                    ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                    run.SeekPreviewState = null;
                    play = session.PlayAsync();
                }
                await play.ConfigureAwait(false);
            }, true);
            pendingSeekTarget = target;
            pendingSeekResumePlayback = resumePlayback;
            pendingSeekEpoch = epoch;
            pendingSeekSequence = commandSequence;
            pendingSeekPresentationRevision = revision;
            pendingSeekMode = mode;
            return pendingSeek;
        }
    }

    private async Task<bool> WaitForSeekPresentationAsync(VideoPreviewRun run, VideoPlaybackSession session, long operationRevision,
        long presentationRevision)
    {
        while (true)
        {
            Task changed;
            lock (gate)
            {
                ThrowIfCommandObsoleteUnderLock(run, operationRevision);
                if (run.Error is { } error)
                {
                    throw new InvalidOperationException("Video preview conversion failed.", error);
                }
                var snapshot = session.Snapshot;
                if (presentationRevision != revision)
                {
                    return false;
                }
                if (snapshot.DisplayTime is null || run.PresentedGeneration == snapshot.Generation && run.PresentedRevision == revision)
                {
                    return true;
                }
                changed = run.PresentationChanged.Task;
            }
            await changed.WaitAsync(run.Token).ConfigureAwait(false);
        }
    }

    private static void PulsePresentationUnderLock(VideoPreviewRun run)
    {
        var changed = run.PresentationChanged;
        run.PresentationChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        changed.TrySetResult();
    }

    private async Task RefreshAfterPendingSeekAsync(VideoPreviewRun run, long requestedRevision, Task seek)
    {
        try
        {
            await seek.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Task refresh;
        lock (gate)
        {
            if (!IsCurrentUnderLock(run) || requestedRevision != revision || run.Error is not null ||
                run.Session is not { } session || session.Snapshot.State != VideoPlaybackState.PAUSED ||
                run.PresentedGeneration == session.Snapshot.Generation && run.PresentedRevision == revision)
            {
                return;
            }
            refresh = SeekAsync(session.Snapshot.Position);
        }
        await refresh.ConfigureAwait(false);
    }
}

using AegiNext.Desktop.Shortcuts;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    internal bool CanAuditionSubtitle => !closing && !IsProjectBusy && !playback.HasPendingSeek &&
        SelectedCue is { } cue && SelectedLayer?.SubtitleId == cue.Id &&
        controller.Snapshot.AudioAvailable && controller.Snapshot.AudioError is null && controller.Snapshot.Error is null &&
        controller.Snapshot.State is VideoPlaybackState.PAUSED or VideoPlaybackState.PLAYING or VideoPlaybackState.ENDED;

    internal async Task PlaySubtitleAuditionAsync(WorkbenchCommand command)
    {
        if (!CanAuditionSubtitle || !TryCommitDrafts(false) || SelectedCue is not { } cue ||
            controller.MediaInfo is not { } media ||
            SubtitleAuditionRange.Resolve(cue, media, command, Preferences.SubtitleAuditionMilliseconds) is not { } range)
        {
            return;
        }

        ViewModel.Timeline.ResumePlaybackFollow();
        ViewModel.CancelGestures();
        await controller.PlayRangeAsync(range.Start, range.End, false);
    }

    internal Action? BeginHeldSubtitlePreview()
    {
        var snapshot = controller.Snapshot;
        if (closing || IsProjectBusy || IsSwitchingAudioDevice || IsPreviewDecodeModeSwitching ||
            workflow.IsNewProjectDialogOpen || playback.HasPendingSeek || SelectedCue is not { } cue ||
            SelectedLayer?.SubtitleId != cue.Id || snapshot.MediaInfo is not { } media || snapshot.IsOpening ||
            snapshot.Error is not null || snapshot.State is not (VideoPlaybackState.PAUSED or VideoPlaybackState.PLAYING or VideoPlaybackState.ENDED) ||
            media.IsAudioOnly && (!snapshot.AudioAvailable || snapshot.AudioError is not null) ||
            SubtitleAuditionRange.Resolve(cue, media, WorkbenchCommand.AUDITION_SUBTITLE) is not { } range)
        {
            return null;
        }

        ViewModel.Timeline.ResumePlaybackFollow();
        ViewModel.CancelGestures();
        var cancellation = new CancellationTokenSource();
        var ownerToken = cancellation.Token;
        var start = controller.PlayRangeAsync(range.Start, range.End, true, ownerToken);
        _ = ObserveHeldSubtitlePreviewAsync(start);
        if (start.IsCompleted && !start.IsCompletedSuccessfully)
        {
            cancellation.Dispose();
            return null;
        }

        var ended = false;
        return End;

        void End()
        {
            if (!ended)
            {
                ended = true;
                _ = ObserveHeldSubtitlePreviewAsync(RewindAsync());
            }
        }

        async Task RewindAsync()
        {
            using (cancellation)
            {
                var rewind = controller.StopPlaybackRangeAndRewindAsync(ownerToken);
                await Task.WhenAll(rewind, cancellation.CancelAsync());
            }
        }
    }

    private async Task ObserveHeldSubtitlePreviewAsync(Task operation)
    {
        try
        {
            await operation;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!closing)
            {
                ShowError(error);
            }
        }
    }
}

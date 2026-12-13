using AegiNext.Core.Projects;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Media.Playback;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    internal bool CanAuditionSubtitle => CanPlaySubtitleAudition &&
        SelectedCue is { } cue && SelectedLayer?.SubtitleId == cue.Id;

    private bool CanPlaySubtitleAudition => !closing && !IsProjectBusy && !playback.HasPendingSeek &&
        controller.Snapshot is
        {
            AudioAvailable: true, AudioError: null, Error: null,
            State: VideoPlaybackState.PAUSED or VideoPlaybackState.PLAYING or VideoPlaybackState.ENDED
        };

    internal bool CanAuditionSubtitleClip(Guid projectId, Guid clipId) =>
        DocumentSnapshot.Id == projectId && !IsSwitchingAudioDevice && !workflow.IsNewProjectDialogOpen &&
        CanPlaySubtitleAudition && ClipIndex.TryGetClip(clipId, out var clip) && clip.SubtitleId.HasValue;

    internal Task AuditionSubtitleClipAsync(WorkbenchCommand command, Guid projectId, Guid clipId)
    {
        if (!CanAuditionSubtitleClip(projectId, clipId))
        {
            return Task.CompletedTask;
        }

        return RunCommandAsync(async () =>
        {
            InvalidateTimingSession();
            LogInfo("Command", command.ToString());
            if (TryCommitDrafts(false) && DocumentSnapshot.Id == projectId &&
                ClipIndex.TryGetClip(clipId, out var clip) && clip.SubtitleId is { } subtitleId &&
                FindSubtitle(DocumentSnapshot, subtitleId) is { } cue)
            {
                await PlaySubtitleAuditionRangeAsync(command, cue);
            }
        });
    }

    internal async Task PlaySubtitleAuditionAsync(WorkbenchCommand command)
    {
        if (CanAuditionSubtitle && TryCommitDrafts(false) && SelectedCue is { } cue)
        {
            await PlaySubtitleAuditionRangeAsync(command, cue);
        }
    }

    private async Task PlaySubtitleAuditionRangeAsync(WorkbenchCommand command, SubtitleLine cue)
    {
        if (controller.MediaInfo is not { } media ||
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

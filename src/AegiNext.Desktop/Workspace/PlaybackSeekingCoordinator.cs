using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Media.Playback;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed class PlaybackSeekingCoordinator(WorkbenchSession session, VideoPreviewController controller)
{
    private readonly CancellationTokenSource transportRangeOwner = new();
    private long revision;
    private readonly DispatcherTimer interactiveTimer = new() { Interval = InteractiveSeekingState.UPDATE_INTERVAL };
    private readonly InteractiveSeekingState interaction = new();
    private Task interactiveOperation = Task.CompletedTask;
    private Task frameStep = Task.CompletedTask;
    private long frameStepRevision;
    private bool refreshPending;
    private bool completingInteraction;
    private MediaTime? queuedTarget;
    private bool? transportResumePlayback;
    private bool HasPendingFrameStep => frameStepRevision == revision && !frameStep.IsCompleted;
    internal bool HasPendingSeek => PendingPosition.HasValue || HasPendingFrameStep;
    internal bool IsInteractive => interaction.IsActive;
    internal bool UsesInteractiveQuality => interaction.UsesInteractiveQuality;
    internal void RequestRefresh() => refreshPending = true;
    internal bool IsPlaybackRequested => IsInteractive ? interaction.ResumePlayback :
        transportResumePlayback ?? (!HasPendingFrameStep &&
            (controller.IsPlaybackRangeOwnedBy(transportRangeOwner.Token) ||
                controller.Snapshot.State == VideoPlaybackState.PLAYING));

    internal void SetInteractive(bool value)
    {
        if (IsInteractive == value)
        {
            return;
        }
        if (value)
        {
            session.InteractionDiagnostics.Begin();
            interaction.Begin(IsPlaybackRequested);
            completingInteraction = false;
            var requestRevision = ++revision;
            interactiveOperation = ObservePauseAsync(requestRevision, true);
            session.ViewModel.Timeline.ResumePlaybackFollow();
            session.TryCommitDrafts(false);
            session.CancelSceneGesture();
            session.ClearKeyframeSelection();
            interactiveTimer.Tick += OnInteractiveTick;
            interactiveTimer.Start();
        }
        else
        {
            session.InteractionDiagnostics.Record("released");
            var finalTarget = interaction.Target ?? queuedTarget ?? PendingPosition ?? controller.Snapshot.Position;
            var resumePlayback = interaction.ResumePlayback;
            interaction.End();
            completingInteraction = true;
            interactiveTimer.Stop();
            interactiveTimer.Tick -= OnInteractiveTick;
            queuedTarget = null;
            refreshPending = false;
            controller.InvalidatePreview();
            _ = SeekCoreAsync(finalTarget, false, resumePlayback, true);
        }
        session.Tick();
    }

    private void OnInteractiveTick(object? sender, EventArgs e)
    {
        if (!IsInteractive)
        {
            return;
        }
        var settled = interaction.TrySettle();
        if (settled)
        {
            session.InteractionDiagnostics.Record("settled");
            queuedTarget = interaction.Target;
            controller.InvalidatePreview();
            refreshPending = true;
        }
        if ((!settled && !interactiveOperation.IsCompleted) || queuedTarget is not { } target)
        {
            if (refreshPending)
            {
                refreshPending = false;
                session.Tick();
            }
            return;
        }
        refreshPending = false;
        queuedTarget = null;
        interactiveOperation = SeekCoreAsync(target, false, false);
    }

    private async Task ObservePauseAsync(long requestRevision, bool beginning = false)
    {
        try
        {
            await (beginning ? controller.BeginInteractiveSeekAsync() : controller.PauseAsync());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!session.IsClosing && requestRevision == revision)
            {
                session.ShowError(error);
            }
        }
    }

    internal void Cancel()
    {
        var wasInteractive = IsInteractive || completingInteraction;
        Invalidate();
        if (wasInteractive && !session.IsClosing)
        {
            controller.InvalidatePreview();
            interactiveOperation = ObservePauseAsync(revision);
            session.Tick();
        }
    }

    internal MediaTime? PendingPosition { get; private set; }

    internal async Task TogglePlaybackAsync()
    {
        var pausePlayback = IsPlaybackRequested;
        var target = interaction.Target ?? queuedTarget ?? PendingPosition;
        Invalidate();
        session.ViewModel.Timeline.ResumePlaybackFollow();
        session.TryCommitDrafts(false);
        session.ViewModel.CancelGestures();
        session.ClearKeyframeSelection();

        var snapshot = controller.Snapshot;
        if (snapshot.AudioAuditionActive)
        {
            await controller.ClearPlaybackRangeAsync();
            return;
        }
        if (!pausePlayback && TryGetTransportRange(snapshot, out var range))
        {
            if (range is not null)
            {
                await StartTransportRangeAsync(range, target ?? snapshot.Position);
            }
            return;
        }
        if (target is { } pendingTarget)
        {
            completingInteraction = true;
            await SeekCoreAsync(pendingTarget, false, !pausePlayback, true);
            return;
        }
        if (pausePlayback)
        {
            await controller.PauseAsync();
            return;
        }
        if (snapshot.State == VideoPlaybackState.ENDED)
        {
            var mediaStart = snapshot.Start ?? MediaTime.Zero;
            var resumePosition = snapshot.PlaybackRangeInstalled &&
                (snapshot.Duration is not { } mediaDuration || snapshot.Position < mediaStart + mediaDuration)
                ? snapshot.Position : mediaStart;
            await SeekCoreAsync(resumePosition, false, true);
            return;
        }
        await controller.PlayAsync();
    }

    internal async Task UpdateTransportRangeAsync(bool selectionChanged)
    {
        var snapshot = controller.Snapshot;
        var ownsRange = controller.IsPlaybackRangeOwnedBy(transportRangeOwner.Token);
        if (!IsPlaybackRequested || snapshot.AudioAuditionActive || controller.IsRangePlaybackActive && !ownsRange)
        {
            return;
        }
        if (ownsRange && !selectionChanged)
        {
            controller.SetPlaybackRangeLoop(session.ViewModel.Preview.IsLoopPlaybackEnabled, transportRangeOwner.Token);
            return;
        }

        var target = PendingPosition ?? snapshot.Position;
        if (TryGetTransportRange(snapshot, out var range))
        {
            if (range is not null)
            {
                await StartTransportRangeAsync(range, target);
            }
            else
            {
                await controller.PauseAsync();
            }
        }
    }

    private bool TryGetTransportRange(VideoPreviewSnapshot snapshot, out MediaTimeRange? range)
    {
        range = null;
        var selection = session.ViewModel.Timeline.PlaybackRange;
        var start = snapshot.Start ?? MediaTime.Zero;
        if (selection is not null)
        {
            var lower = selection.Start > MediaTime.Zero ? start + selection.Start : start;
            var upper = start + selection.End;
            if (snapshot.Duration is { } mediaDuration && upper > start + mediaDuration)
            {
                upper = start + mediaDuration;
            }
            if (lower < upper)
            {
                range = new(lower, upper);
            }

            return true;
        }

        if (session.ViewModel.Preview.IsLoopPlaybackEnabled && snapshot.Duration is { } duration && duration > MediaTime.Zero)
        {
            range = new(start, start + duration);
            return true;
        }
        return false;
    }

    private async Task StartTransportRangeAsync(MediaTimeRange range, MediaTime position)
    {
        var requestRevision = ++revision;
        var target = range.Contains(position) ? position : range.Start;
        PendingPosition = target;
        transportResumePlayback = true;
        session.Tick();
        try
        {
            await controller.PlayTransportRangeAsync(range, target, session.ViewModel.Preview.IsLoopPlaybackEnabled,
                transportRangeOwner.Token);
        }
        finally
        {
            if (requestRevision == revision)
            {
                PendingPosition = null;
                transportResumePlayback = null;
                if (!session.IsClosing)
                {
                    session.Tick();
                }
            }
        }
    }

    internal void Dispose() => transportRangeOwner.Dispose();

    internal void Invalidate()
    {
        if (IsInteractive)
        {
            session.InteractionDiagnostics.Record("cancelled");
        }
        revision++;
        PendingPosition = null;
        queuedTarget = null;
        transportResumePlayback = null;
        completingInteraction = false;
        refreshPending = false;
        interactiveTimer.Stop();
        interactiveTimer.Tick -= OnInteractiveTick;
        interaction.End();
    }

    internal Task SeekForEditingAsync(MediaTime position)
    {
        Invalidate();
        return SeekCoreAsync(position, false, null);
    }

    internal Task SeekFromUserAsync(MediaTime position)
    {
        var resumePlayback = IsPlaybackRequested;
        if (IsInteractive || completingInteraction)
        {
            Invalidate();
            session.ViewModel.CancelGestures();
        }
        return SeekCoreAsync(position, true, resumePlayback);
    }

    private async Task SeekCoreAsync(MediaTime position, bool clearEditingTarget, bool? resumePlayback, bool completeInteraction = false)
    {
        session.InvalidateTimingSession();
        if (clearEditingTarget)
        {
            session.ViewModel.Timeline.ResumePlaybackFollow();
            session.TryCommitDrafts(false);
            session.CancelSceneGesture();
            session.ClearKeyframeSelection();
        }
        var snapshot = controller.Snapshot;
        var start = snapshot.Start ?? MediaTime.Zero;
        var target = position < start ? start : position;
        if (snapshot.Duration is { } duration && target > start + duration)
        {
            target = start + duration;
        }

        MediaTimeRange? rangeToResume = null;
        if (resumePlayback == true && TryGetTransportRange(snapshot, out var range))
        {
            resumePlayback = false;
            if (range?.Contains(position) == true)
            {
                rangeToResume = range;
            }
        }

        var requestRevision = ++revision;
        transportResumePlayback = rangeToResume is not null ? true : resumePlayback;
        PendingPosition = target;
        session.InteractionDiagnostics.Accept(target);
        session.ViewModel.Error = null;
        session.Tick();
        try
        {
            if (rangeToResume is not null && !completeInteraction && !IsInteractive)
            {
                await controller.PlayTransportRangeAsync(rangeToResume, target,
                    session.ViewModel.Preview.IsLoopPlaybackEnabled, transportRangeOwner.Token);
            }
            else if (resumePlayback is { } resume)
            {
                if (IsInteractive)
                {
                    await controller.SeekInteractiveAsync(target);
                }
                else if (completeInteraction)
                {
                    await controller.CompleteInteractiveSeekAsync(target, resume);
                }
                else
                {
                    await controller.SeekForPlaybackAsync(target, resume);
                }
                if (rangeToResume is not null && requestRevision == revision)
                {
                    await controller.PlayTransportRangeAsync(rangeToResume, target,
                        session.ViewModel.Preview.IsLoopPlaybackEnabled, transportRangeOwner.Token);
                }
            }
            else
            {
                await controller.SeekAsync(target);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!session.IsClosing && requestRevision == revision)
            {
                session.ShowError(error);
            }
        }
        finally
        {
            if (requestRevision == revision)
            {
                transportResumePlayback = null;
                completingInteraction = false;
                PendingPosition = IsInteractive ? interaction.Target : queuedTarget;
                if (!session.IsClosing)
                {
                    if (IsInteractive)
                    {
                        refreshPending = true;
                    }
                    else
                    {
                        session.Tick();
                        session.RecordWorkspacePlaybackPosition();
                    }
                }
            }
        }
    }

    internal Task SeekRelativeAsync(long seconds)
    {
        var snapshot = controller.Snapshot;
        var start = snapshot.Start ?? MediaTime.Zero;
        var target = (PendingPosition ?? snapshot.Position) + new MediaTime(seconds);
        return SeekFromUserAsync(target < start ? start : target);
    }

    internal Task StepFrameAsync(bool forward)
    {
        if (HasPendingFrameStep)
        {
            frameStep = StepAfterAsync(frameStep, revision, forward);
        }
        else
        {
            var position = PendingPosition ?? controller.Snapshot.Position;
            session.ViewModel.Timeline.ResumePlaybackFollow();
            session.TryCommitDrafts(false);
            session.ViewModel.CancelGestures();
            session.ClearKeyframeSelection();
            frameStepRevision = revision;
            frameStep = controller.StepFrameAsync(position, forward);
        }
        return frameStep;
    }

    private async Task StepAfterAsync(Task previous, long requestRevision, bool forward)
    {
        await previous;
        if (requestRevision == revision)
        {
            await controller.StepFrameAsync(controller.Snapshot.Position, forward);
        }
    }

    internal Task SeekProjectTimeAsync(MediaTime time)
    {
        session.ViewModel.Timeline.ResumePlaybackFollow();
        var target = (controller.Snapshot.Start ?? MediaTime.Zero) + time;
        if (!IsInteractive)
        {
            return SeekFromUserAsync(target);
        }
        var qualityChanged = !UsesInteractiveQuality;
        interaction.Move(target);
        queuedTarget = PendingPosition = target;
        session.InteractionDiagnostics.Input(target);
        refreshPending = true;
        if (qualityChanged)
        {
            controller.InvalidatePreview();
            interactiveOperation = Task.CompletedTask;
        }
        session.RefreshPendingPlaybackPosition();
        return Task.CompletedTask;
    }
}

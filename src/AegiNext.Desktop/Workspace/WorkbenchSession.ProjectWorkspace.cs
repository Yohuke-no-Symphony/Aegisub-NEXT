using System.ComponentModel;
using System.Text.Json;
using AegiNext.Application.Workspace;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private readonly DispatcherTimer projectWorkspaceTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private ProjectWorkspaceStateStore? projectWorkspaceStore;
    private ProjectWorkspaceState? savedProjectWorkspace;
    private ProjectWorkspaceState? capturedProjectWorkspace;
    private ProjectWorkspaceState? lastWrittenProjectWorkspace;
    private Task projectWorkspaceWrite = Task.CompletedTask;
    private bool restoringProjectWorkspace;

    private void InitializeProjectWorkspaceTracking()
    {
        capturedProjectWorkspace = lastWrittenProjectWorkspace = CaptureProjectWorkspace();
        projectWorkspaceTimer.Tick += OnProjectWorkspaceTick;
        ViewModel.Timeline.PropertyChanged += OnProjectWorkspaceTimelineChanged;
        SelectionChanged += OnProjectWorkspaceSelectionChanged;
    }

    internal async Task<MediaTime> RestoreProjectWorkspaceAsync(string path, ProjectDocument document)
    {
        restoringProjectWorkspace = true;
        try
        {
            projectWorkspaceTimer.Stop();
            ViewModel.Timeline.PlaybackRange = null;
            projectWorkspaceStore = new(path, document.Id);
            ProjectWorkspaceState? state = null;
            try
            {
                state = await projectWorkspaceStore.ReadAsync();
                if (state is null && !TimelineViewStatesEqual(document.TimelineViewState, new()))
                {
                    state = await projectWorkspaceStore.UpdateAsync(existing =>
                        existing with { Timeline = NormalizeTimelineViewState(document.TimelineViewState) });
                }
            }
            catch (Exception error) when (IsWorkspaceStorageError(error))
            {
                LogWarning("Project workspace", error.Message, path);
            }

            savedProjectWorkspace = state;
            using (BeginWorkbenchUpdate())
            {
                ViewModel.Preview.IsLoopPlaybackEnabled = state?.LoopPlayback ?? false;
                ViewModel.Timeline.IsPlaybackFollowRequested = state?.FollowPlayback ?? true;
                ViewModel.Timeline.ResumePlaybackFollow();
                ApplyTimelineViewState(state?.Timeline ?? document.TimelineViewState);
                if (state?.TrackId is { } track && document.Tracks.Any(item => item.Id == track))
                {
                    currentTrackId = track;
                }

                if (state?.LayerId is { } layerId && ClipIndex.TryGetClip(layerId, out var clip))
                {
                    SelectedLayerId = layerId;
                    SelectedCueId = clip.SubtitleId;
                    ViewModel.Effects.SelectedIds = [layerId];
                }
                else if (state?.CueId is { } cueId && document.Subtitles.Any(item => item.Id == cueId))
                {
                    SynchronizeCueSelection(cueId);
                }

                RefreshDocument();
                var viewport = ViewModel.Timeline.Viewport;
                ViewModel.Timeline.Viewport = state?.Viewport is { } restored
                    ? viewport with { StartSeconds = restored.StartSeconds, PixelsPerSecond = restored.PixelsPerSecond, VerticalOffset = restored.VerticalOffset }
                    : new(Width: viewport.Width, Height: viewport.Height);
            }

            var position = state?.Position ?? MediaTime.Zero;
            capturedProjectWorkspace = lastWrittenProjectWorkspace =
                CaptureProjectWorkspace() with { Position = state?.Position };
            return position;
        }
        finally
        {
            restoringProjectWorkspace = false;
        }
    }

    internal async Task RelocateProjectWorkspaceAsync(string destination)
    {
        projectWorkspaceTimer.Stop();
        await projectWorkspaceWrite;
        var current = CaptureProjectWorkspace();
        projectWorkspaceStore = new(destination, editor.Snapshot.Id);
        savedProjectWorkspace = null;
        lastWrittenProjectWorkspace = null;
        capturedProjectWorkspace = current;
        projectWorkspaceWrite = SaveProjectWorkspaceAfterAsync(projectWorkspaceWrite, projectWorkspaceStore, null, current, true);
        await projectWorkspaceWrite;
    }

    internal Task FlushProjectWorkspaceAsync()
    {
        projectWorkspaceTimer.Stop();
        if (projectWorkspaceStore is null)
        {
            return projectWorkspaceWrite;
        }

        var current = CaptureProjectWorkspace();
        var previous = capturedProjectWorkspace;
        if (!ProjectWorkspaceStatesEqual(previous, current))
        {
            capturedProjectWorkspace = current;
            projectWorkspaceWrite = SaveProjectWorkspaceAfterAsync(projectWorkspaceWrite, projectWorkspaceStore,
                previous, current, false);
        }
        return projectWorkspaceWrite;
    }

    private async Task SaveProjectWorkspaceAfterAsync(Task previousWrite, ProjectWorkspaceStateStore store,
        ProjectWorkspaceState? before, ProjectWorkspaceState current, bool copyAll)
    {
        await previousWrite;
        try
        {
            var baseline = lastWrittenProjectWorkspace ?? before;
            var saved = await store.UpdateAsync(existing =>
                new ProjectWorkspaceState
                {
                    LoopPlayback = copyAll || baseline is null || baseline.LoopPlayback != current.LoopPlayback
                        ? current.LoopPlayback : existing.LoopPlayback,
                    FollowPlayback = copyAll || baseline is null || baseline.FollowPlayback != current.FollowPlayback
                        ? current.FollowPlayback : existing.FollowPlayback,
                    Position = copyAll || baseline is null || baseline.Position != current.Position
                        ? current.Position : existing.Position,
                    TrackId = copyAll || baseline is null || baseline.TrackId != current.TrackId
                        ? current.TrackId : existing.TrackId,
                    CueId = copyAll || baseline is null || baseline.CueId != current.CueId ? current.CueId : existing.CueId,
                    LayerId = copyAll || baseline is null || baseline.LayerId != current.LayerId ? current.LayerId : existing.LayerId,
                    Timeline = copyAll || baseline is null ? current.Timeline : existing.Timeline with
                    {
                        CollapsedTrackIds = baseline.Timeline.CollapsedTrackIds.SequenceEqual(current.Timeline.CollapsedTrackIds)
                            ? existing.Timeline.CollapsedTrackIds : current.Timeline.CollapsedTrackIds,
                        ExpandedAnimationClips = baseline.Timeline.ExpandedAnimationClips.SequenceEqual(current.Timeline.ExpandedAnimationClips)
                            ? existing.Timeline.ExpandedAnimationClips : current.Timeline.ExpandedAnimationClips
                    },
                    Viewport = copyAll || baseline is null || baseline.Viewport != current.Viewport
                        ? current.Viewport : existing.Viewport,
                    DisabledPreviewTrackIds = copyAll ? current.DisabledPreviewTrackIds : existing.DisabledPreviewTrackIds
                });
            if (ReferenceEquals(projectWorkspaceStore, store))
            {
                savedProjectWorkspace = saved;
                lastWrittenProjectWorkspace = current;
            }
        }
        catch (Exception error) when (IsWorkspaceStorageError(error))
        {
            if (ReferenceEquals(projectWorkspaceStore, store) && ReferenceEquals(capturedProjectWorkspace, current))
            {
                capturedProjectWorkspace = before;
            }
            LogWarning("Project workspace", error.Message, projectPath);
        }
    }

    private ProjectWorkspaceState CaptureProjectWorkspace()
    {
        var viewport = ViewModel.Timeline.Viewport;
        return new()
        {
            LoopPlayback = ViewModel.Preview.IsLoopPlaybackEnabled,
            FollowPlayback = ViewModel.Timeline.IsPlaybackFollowRequested,
            Position = controller.Snapshot.FilePath is null ? savedProjectWorkspace?.Position : ProjectPosition,
            TrackId = CurrentTrackId,
            CueId = SelectedCueId,
            LayerId = SelectedLayerId,
            Timeline = timelineViewState,
            DisabledPreviewTrackIds = savedProjectWorkspace?.DisabledPreviewTrackIds ?? [],
            Viewport = new(viewport.StartSeconds, viewport.PixelsPerSecond, viewport.VerticalOffset)
        };
    }

    private static bool ProjectWorkspaceStatesEqual(ProjectWorkspaceState? first, ProjectWorkspaceState second) =>
        first is not null && first.LoopPlayback == second.LoopPlayback && first.FollowPlayback == second.FollowPlayback &&
        first.Position == second.Position && first.TrackId == second.TrackId && first.CueId == second.CueId &&
        first.LayerId == second.LayerId && first.Viewport == second.Viewport && TimelineViewStatesEqual(first.Timeline, second.Timeline);

    internal void RecordWorkspacePlaybackPosition() => QueueProjectWorkspaceSave();

    private void QueueProjectWorkspaceSave(bool debounce = false)
    {
        if (projectWorkspaceStore is null || restoringProjectWorkspace || IsProjectBusy || closing)
        {
            return;
        }

        if (!debounce)
        {
            _ = FlushProjectWorkspaceAsync();
        }
        else if (!projectWorkspaceTimer.IsEnabled)
        {
            projectWorkspaceTimer.Start();
        }
    }

    private async void OnProjectWorkspaceTick(object? sender, EventArgs e) => await FlushProjectWorkspaceAsync();

    private void OnProjectWorkspaceSelectionChanged(object? sender, EventArgs e) => QueueProjectWorkspaceSave();

    private void OnProjectWorkspaceTimelineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.Timeline.Viewport))
        {
            QueueProjectWorkspaceSave(debounce: true);
        }
        else if (e.PropertyName == nameof(ViewModel.Timeline.IsPlaybackFollowRequested))
        {
            QueueProjectWorkspaceSave();
        }
    }

    private async Task StopProjectWorkspaceTrackingAsync()
    {
        ViewModel.Timeline.PropertyChanged -= OnProjectWorkspaceTimelineChanged;
        SelectionChanged -= OnProjectWorkspaceSelectionChanged;
        projectWorkspaceTimer.Tick -= OnProjectWorkspaceTick;
        await FlushProjectWorkspaceAsync();
    }

    private static bool IsWorkspaceStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException;
}

using AegiNext.Application;
using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Core.Editing;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private Shortcuts.TimingEnterResult? pendingTimingEntry;
    private MediaTime? pendingTimingEnd;
    private static MediaTime DefaultSubtitleDuration => new(2);

    internal async Task AddCueAsync()
    {
        if (CurrentTrackId is not { } trackId)
        {
            return;
        }
        await AddCueAsync(trackId, ProjectPosition);
    }

    private async Task AddCueAsync(Guid trackId, MediaTime time)
    {
        var start = time < MediaTime.Zero ? MediaTime.Zero : time;
        var end = start + DefaultSubtitleDuration;
        foreach (var clip in ClipIndex.GetTrackClips(trackId))
        {
            if (clip.End <= start)
            {
                continue;
            }
            if (clip.Start <= start)
            {
                throw new InvalidOperationException(Localization.Get("Workbench.TimelineClipCollision"));
            }
            if (clip.Start < end)
            {
                end = clip.Start;
            }
            break;
        }

        var presetId = ViewModel.Styles.Subtitle.SelectedPreset?.Id;
        var cue = new SubtitleLine { Start = start, End = end, Text = string.Empty };
        await CreateSubtitleClipsAsync([cue], trackId, presetId);

        SelectCue(cue.Id);
    }

    internal Task SetCueStartAsync() => SetCueStartAsync(ProjectPosition);

    private async Task SetCueStartAsync(MediaTime position)
    {
        if (CurrentTrackId is not { } trackId)
        {
            return;
        }
        var start = position < MediaTime.Zero ? MediaTime.Zero : position;
        await BeginTimingCueAsync(trackId, start);
    }

    internal async Task CreateSubtitleClipsAsync(IEnumerable<SubtitleLine> lines, Guid trackId, Guid? fallbackPresetId)
    {
        var imported = lines.ToArray();
        if (imported.Length == 0)
        {
            return;
        }
        var source = editor.Snapshot;
        var inputRevision = TaskInputRevision;
        if (AegiTaskExecutionContext.Current is { } parent)
        {
            await parent.RunStageAsync("Tasks.CreateSubtitleClips", context =>
                CreateSubtitleClipsCoreAsync(imported, trackId, fallbackPresetId, source, inputRevision, context),
                CreateSubtitleClipsTask.GetResources(this));
        }
        else
        {
            await applicationContext.Tasks.Submit(new CreateSubtitleClipsTask(this, imported, trackId, fallbackPresetId,
                source, inputRevision)).Completion;
        }
    }

    internal async Task CreateSubtitleClipsCoreAsync(IReadOnlyList<SubtitleLine> imported, Guid trackId,
        Guid? fallbackPresetId, ProjectDocument source, long inputRevision, AegiTaskExecutionContext context)
    {
        var prepared = await styles.PrepareCreationAsync(trackId, fallbackPresetId, source);
        using var editingLease = context.AcquireEditLease();
        context.EnterCommit(() => !closing && inputRevision == TaskInputRevision && !HasProjectDrafts &&
            ReferenceEquals(source, editor.Snapshot));
        editor.Apply("Create subtitle clips", _ => ProjectEditingOperations.CreateSubtitleClips(prepared.Project,
            imported.Select(line => line with { StyleName = prepared.StyleName, StylePresetId = prepared.StylePresetId }),
            trackId, prepared.Style));
    }

    internal void SetCueEnd()
    {
        SetCueEndAt(ProjectPosition);
    }

    private void SetCueEndAt(MediaTime end)
    {
        if (ViewModel.Timeline.TimingPreview is not { } preview || timingPreviewTrackId is not { } trackId ||
            timingSession.ActiveCueId is null)
        {
            return;
        }

        var finalEnd = ResolveTimingEnd(preview.CueId, trackId, preview.Start, end);
        var exited = timingSession.Exit(finalEnd)!;
        ClearTimingPreview();
        CommitTimingPreview(preview with { End = exited.End });
        SelectCue(exited.CueId);
        ViewModel.RefreshCommands();
    }


    private async Task SplitCueAsync()
    {
        if (SelectedCue is not { } cue)
        {
            return;
        }
        var playhead = ProjectPosition;
        var split = false;
        editor.Apply("Split subtitle", document =>
        {
            var result = ProjectEditingOperations.SplitSubtitleClip(document, cue.Id, playhead);
            split = !ReferenceEquals(result, document);
            return result;
        });
        if (split)
        {
            ResetTiming();
            return;
        }

        var message = Localization.Get("Workbench.SplitPlayhead");
        LogWarning("Split subtitle", message);
        await dialogs.ShowErrorAsync("Settings.SPLIT_SUBTITLE", message, ProjectOperationsToken);
    }

    internal void MergeCue()
    {
        MergeCue(MergeSubtitleTargets());
    }

    private void MergeCue(Guid[] targets)
    {
        if (targets.Length < 2)
        {
            return;
        }

        var prepared = ProjectEditingOperations.MergeSubtitles(editor.Snapshot, targets);
        var merged = prepared.Subtitles.First(line => targets.Contains(line.Id));
        editor.Apply("Merge subtitles", _ => prepared);
        SelectCue(merged.Id);
    }

}

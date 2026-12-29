using AegiNext.Application;
using AegiNext.Core.Media;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private readonly List<(SpeakerAnalysisPreview Preview, WeakReference<ProjectDocument> Project)> speakerUndo = [];
    private readonly List<(SpeakerAnalysisPreview Preview, WeakReference<ProjectDocument> Project)> speakerRedo = [];

    internal bool CanUndoSpeakerEdit => speakerUndo.Count > 0 && !IsSpeakerAnalysisRunning;
    internal bool CanRedoSpeakerEdit => speakerRedo.Count > 0 && !IsSpeakerAnalysisRunning;

    // The dedicated preview buttons always use their own history. For timeline shortcuts,
    // let intervening project transactions undo/redo before crossing their snapshot.
    internal bool CanNavigateSpeakerHistory(bool redo)
    {
        if (!(redo ? CanRedoSpeakerEdit : CanUndoSpeakerEdit))
        {
            return false;
        }
        var entry = (redo ? speakerRedo : speakerUndo)[^1];
        return !(redo ? editor.CanRedo : editor.CanUndo) ||
            entry.Project.TryGetTarget(out var project) && ReferenceEquals(project, DocumentSnapshot);
    }

    private void ResetSpeakerEdits()
    {
        speakerUndo.Clear();
        speakerRedo.Clear();
    }

    private void RememberSpeakerEdit(SpeakerAnalysisPreview previous)
    {
        speakerRedo.Clear();
        if (speakerUndo.Count == 64)
        {
            speakerUndo.RemoveAt(0);
        }
        speakerUndo.Add((previous, new(DocumentSnapshot)));
    }

    internal void EditSpeakerPreview(SpeakerAnalysisPreview source, SpeakerAnalysisPreview next)
    {
        if (IsSpeakerAnalysisRunning || !ReferenceEquals(GetSpeakerPreview(source.ResultId), source) ||
            source.ResultId != next.ResultId)
        {
            throw new InvalidOperationException(Localization.Get("Speaker.ResultUnavailable"));
        }
        if (source.Turns.SequenceEqual(next.Turns))
        {
            return;
        }
        RememberSpeakerEdit(source);
        PublishSpeakerEdit(next);
    }

    internal void RestoreSpeakerEdit(bool redo)
    {
        if (!(redo ? CanRedoSpeakerEdit : CanUndoSpeakerEdit))
        {
            return;
        }
        var history = redo ? speakerRedo : speakerUndo;
        var destination = redo ? speakerUndo : speakerRedo;
        var next = history[^1].Preview;
        destination.Add((GetSpeakerPreview(next.ResultId), new(DocumentSnapshot)));
        history.RemoveAt(history.Count - 1);
        PublishSpeakerEdit(next);
    }

    private void PublishSpeakerEdit(SpeakerAnalysisPreview next)
    {
        speakerAuditionCancellation?.Cancel();
        SpeakerPreview = next;
        SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    internal async Task<MediaTime?> AskSpeakerOffsetAsync()
    {
        using var lease = AcquireEditingLease();
        var ms = await dialogs.ShowIntegerInputAsync(new("Workbench.Move", "Workbench.MoveMilliseconds",
            "Workbench.MoveMillisecondsHint"), ProjectOperationsToken);
        return ms is null or 0 ? null : new MediaTime(ms.Value, 1000);
    }

    internal async Task<IReadOnlyDictionary<Guid, MediaTimeRange>> ProcessSpeakerTimingAsync(
        SpeakerAnalysisPreview source, IReadOnlySet<Guid> ids)
    {
        var options = preferences.TimingPostProcessor.Options;
        var token = ProjectOperationsToken;
        VideoTimingIndex? video = null;
        if (options.KeyframeSnapEnabled && controller.MediaInfo is { VideoStreamIndex: { } stream } media &&
            controller.Snapshot.FilePath is { } path)
        {
            video = await videoTimingProbe(path, stream, media.Start ?? MediaTime.Zero, token);
            token.ThrowIfCancellationRequested();
        }
        // Preview turns have no subtitle style yet. Use the current timing settings on temporary
        // speaker tracks, with the same overlap allocation as subtitle generation.
        var pending = new ProjectSpeaker { Name = Localization.Get("Workbench.SpeakerUnassigned") };
        var selected = source.Turns.Where(t => ids.Contains(t.Id)).Select(t => new SubtitleLine
        {
            Id = t.Id, SpeakerId = t.SpeakerId == Guid.Empty ? pending.Id : t.SpeakerId,
            Start = t.Start, End = t.End
        }).ToArray();
        var temp = ProjectEditingOperations.AddSpeakerSubtitles(new(), source.Speakers.Append(pending), selected);
        var result = AegiNext.Application.Timing.TimingPostProcessor.Process(temp,
            options with { KeyframeSnapEnabled = video is not null && !video.Keyframes.IsEmpty && options.KeyframeSnapEnabled },
            selected.Select(t => t.StyleName).ToHashSet(), ids, video);
        return result.Subtitles.ToDictionary(t => t.Id, t => new MediaTimeRange(t.Start, t.End));
    }
}

using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed partial class SpeakerReviewViewModel
{
    private readonly HashSet<Guid> editSelection = [];
    private SpeakerTurnPreview[] copiedTurns = [];
    private SpeakerTurnPreview? draftSource;
    private string draftStart = "", draftEnd = "", draftText = "";
    private string? previewError;
    internal IReadOnlySet<Guid> EditSelection => editSelection;
    internal bool HasCopies => copiedTurns.Length != 0;
    public bool CanEditPreview => SelectedPreviewTurn is not null && SelectedSavedLine is null && !IsRunning;
    public bool HasPreviewHistory => session.CanUndoSpeakerEdit || session.CanRedoSpeakerEdit;
    public string DraftStart { get => draftStart; set => SetProperty(ref draftStart, value); }
    public string DraftEnd { get => draftEnd; set => SetProperty(ref draftEnd, value); }
    public string DraftText { get => draftText; set => SetProperty(ref draftText, value); }
    public string? PreviewError { get => previewError; private set => SetProperty(ref previewError, value); }
    public RelayCommand SavePreviewCommand { get; }
    public RelayCommand SplitPreviewCommand { get; }
    public RelayCommand MergePreviewCommand { get; }
    public RelayCommand DeletePreviewCommand { get; }
    public AsyncRelayCommand MovePreviewCommand { get; }
    public AsyncRelayCommand ProcessPreviewCommand { get; }
    public RelayCommand UndoPreviewCommand { get; }
    public RelayCommand RedoPreviewCommand { get; }

    private void RefreshEditAvailability()
    {
        OnPropertyChanged(nameof(CanEditPreview));
        OnPropertyChanged(nameof(HasPreviewHistory));
        UndoPreviewCommand.NotifyCanExecuteChanged();
        RedoPreviewCommand.NotifyCanExecuteChanged();
    }

    private void RefreshPreviewFields()
    {
        var turn = SelectedSavedLine is null ? SelectedPreviewTurn : null;
        if (turn is null || !editSelection.Contains(turn.Id))
        {
            editSelection.Clear();
            if (turn is not null)
            {
                editSelection.Add(turn.Id);
            }
        }
        editSelection.RemoveWhere(id => !resultIndexes.ContainsKey(id) || snapshot.Saved.ContainsKey(id));
        if (!ReferenceEquals(turn, draftSource))
        {
            draftSource = turn;
            DraftStart = turn is null ? "" : TimelineTimeText.Format(turn.Start);
            DraftEnd = turn is null ? "" : TimelineTimeText.Format(turn.End);
            DraftText = turn?.Text ?? "";
            PreviewError = null;
        }
        OnPropertyChanged(nameof(EditSelection));
        RefreshEditAvailability();
    }

    internal void SelectPreview(Guid primary, IReadOnlyList<Guid> selection)
    {
        editSelection.Clear();
        editSelection.UnionWith(selection);
        SelectTurn(primary);
    }

    private void Edit(Func<SpeakerAnalysisPreview, SpeakerAnalysisPreview> change, string error = "SpeechAnalysis.InvalidRange")
    {
        if (snapshot.Analysis is not { } preview || IsRunning)
        {
            return;
        }
        try
        {
            PreviewError = null;
            session.EditSpeakerPreview(preview, change(preview));
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidDataException or OverflowException)
        {
            PreviewError = Localization.Get(e is FormatException ? "Workbench.TimelineTimeInvalidSeconds" : error);
        }
    }

    private bool CommitPreviewDraft()
    {
        if (CanEditPreview && draftSource is { } turn &&
            (DraftText != turn.Text || DraftStart != TimelineTimeText.Format(turn.Start) || DraftEnd != TimelineTimeText.Format(turn.End)))
        {
            SavePreview();
            return PreviewError is null;
        }
        return true;
    }

    private void SavePreview()
    {
        if (CanEditPreview && draftSource is { } turn)
        {
            Edit(preview => SpeakerPreviewEditing.Retiming(preview,
                new Dictionary<Guid, MediaTimeRange> { [turn.Id] = new(
                    DraftStart == TimelineTimeText.Format(turn.Start) ? turn.Start : TimelineTimeText.Parse(DraftStart),
                    DraftEnd == TimelineTimeText.Format(turn.End) ? turn.End : TimelineTimeText.Parse(DraftEnd)) }, DraftText));
        }
    }

    internal void RetimePreview(IReadOnlyDictionary<Guid, MediaTimeRange> changes)
    {
        if (CanEditPreview && changes.Keys.All(editSelection.Contains))
        {
            Edit(preview => SpeakerPreviewEditing.Retiming(preview, changes));
        }
    }

    internal void SplitPreview(MediaTime time)
    {
        if (CanEditPreview && SelectedPreviewTurn is { } turn)
        {
            Edit(preview => SpeakerPreviewEditing.Split(preview, turn.Id, time), "Workbench.SplitPlayhead");
        }
    }

    internal void MergePreview()
    {
        if (CanEditPreview && SelectedPreviewTurn is { } turn)
        {
            var ids = editSelection.ToHashSet();
            if (ids.Count == 1 && Rows.Single(row => row.Id == turn.SpeakerId).Turns
                .FirstOrDefault(t => t.Start >= turn.End) is { } next && !snapshot.Saved.ContainsKey(next.Id))
            {
                ids.Add(next.Id);
            }
            var remaining = Results.First(row => ids.Contains(row.Id)).Id;
            Edit(preview => SpeakerPreviewEditing.Merge(preview, ids), "SpeechAnalysis.CannotMerge");
            if (PreviewError is null)
            {
                SelectTurn(remaining);
            }
        }
    }

    internal void DeletePreview()
    {
        if (CanEditPreview)
        {
            Edit(preview => preview with { Turns = preview.Turns.Where(t => !editSelection.Contains(t.Id)).ToArray() });
        }
    }

    internal void CopyPreview()
    {
        if (CanEditPreview)
        {
            copiedTurns = snapshot.Analysis!.Turns.Where(t => editSelection.Contains(t.Id)).ToArray();
        }
    }

    internal void PastePreview(MediaTime at)
    {
        if (HasCopies && snapshot.Analysis is { } original)
        {
            var ids = original.Turns.Select(t => t.Id).ToHashSet();
            Edit(preview => SpeakerPreviewEditing.Paste(preview, copiedTurns, at));
            if (PreviewError is null && session.SpeakerPreview is { } updated)
            {
                var added = updated.Turns.Where(t => !ids.Contains(t.Id)).Select(t => t.Id).ToArray();
                if (added.Length > 0)
                {
                    SelectPreview(added[0], added);
                }
            }
        }
    }

    private Task MovePreviewAsync() => RunAsync(async () =>
    {
        if (!CanEditPreview || snapshot.Analysis is not { } source)
        {
            return;
        }
        var ids = editSelection.ToHashSet();
        if (await session.AskSpeakerOffsetAsync() is { } offset && ReferenceEquals(snapshot.Analysis, source) &&
            editSelection.SetEquals(ids))
        {
            RetimePreview(source.Turns.Where(t => ids.Contains(t.Id)).ToDictionary(t => t.Id,
                t => new MediaTimeRange(t.Start + offset, t.End + offset)));
        }
    });

    private Task ProcessPreviewAsync() => RunAsync(async () =>
    {
        if (CanEditPreview && snapshot.Analysis is { } source)
        {
            var ids = editSelection.ToHashSet();
            var changes = await session.ProcessSpeakerTimingAsync(source, ids);
            if (ReferenceEquals(snapshot.Analysis, source) && editSelection.SetEquals(ids))
            {
                RetimePreview(changes);
            }
        }
    });
}

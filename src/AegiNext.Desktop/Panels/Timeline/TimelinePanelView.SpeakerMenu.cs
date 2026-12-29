using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed partial class TimelinePanelView
{
    private readonly MenuItem changeSpeaker = new() { Name = "ChangeSubtitleSpeaker" };
    internal ContextMenu SpeakerMenu { get; } = new();

    private void ShowSpeakerMenu(Guid? id, MediaTime time)
    {
        ClipMenu.Close();
        TrackMenu.Close();
        AnimationMenu.Close();
        SpeakerMenu.Close();
        SpeakerMenu.Items.Clear();
        var review = viewModel.SpeakerReview;
        var preview = id.HasValue && review.SelectedTurnId == id && review.CanEditPreview;
        if (id.HasValue && (preview || session.DocumentSnapshot.Subtitles.Any(line => line.Id == id)))
        {
            var roles = new MenuItem { Name = "ChangeTurnSpeaker" };
            SubtitleSpeakerMenu.Populate(session, roles, id, preview);
            SpeakerMenu.Items.Add(roles);
        }
        if (preview)
        {
            Add("Workbench.SpeakerPlayMix", review.PlayMixCommand);
            Add("SpeechAnalysis.SplitHere", new RelayCommand(() => review.SplitPreview(time)));
            Add("Workbench.Merge", review.MergePreviewCommand);
            Add("Workbench.Move", review.MovePreviewCommand);
            Add("Menus.Copy", new RelayCommand(review.CopyPreview));
            Add("Workbench.Delete", review.DeletePreviewCommand);
            Add("Settings.TimingPostProcessor", review.ProcessPreviewCommand);
        }
        if (review.HasCopies && !review.IsRunning)
        {
            Add("SpeechAnalysis.PasteHere", new RelayCommand(() => review.PastePreview(time)));
        }
        if (review.HasPreviewHistory)
        {
            Add("SpeechAnalysis.UndoEdit", review.UndoPreviewCommand);
            Add("SpeechAnalysis.RedoEdit", review.RedoPreviewCommand);
        }
        if (SpeakerMenu.Items.Count > 0)
        {
            SpeakerMenu.Open(timeline);
        }

        void Add(string key, System.Windows.Input.ICommand command) =>
            SpeakerMenu.Items.Add(new MenuItem { Header = Localization.Get(key), Command = command });
    }

    private bool HandlesSpeakerShortcut(WorkbenchCommand command)
    {
        if (!timeline.SpeakerEditFocus)
        {
            return false;
        }
        var review = viewModel.SpeakerReview;
        return command switch
        {
            WorkbenchCommand.UNDO => session.CanNavigateSpeakerHistory(redo: false),
            WorkbenchCommand.REDO => session.CanNavigateSpeakerHistory(redo: true),
            WorkbenchCommand.PASTE_CLIPS => review.CanEditPreview || review.HasCopies,
            WorkbenchCommand.SPLIT_SUBTITLE or WorkbenchCommand.MERGE_SUBTITLE or WorkbenchCommand.DELETE_SUBTITLE or
                WorkbenchCommand.COPY_CLIPS or WorkbenchCommand.AUDITION_SUBTITLE or
                WorkbenchCommand.APPLY_TIMING_POST_PROCESSOR => review.CanEditPreview,
            _ => false
        };
    }

    private void RunSpeakerShortcut(WorkbenchCommand command)
    {
        if (timeline.HasActiveDrag)
        {
            CancelGestures();
            return;
        }
        var review = viewModel.SpeakerReview;
        switch (command)
        {
            case WorkbenchCommand.UNDO: session.RestoreSpeakerEdit(false); break;
            case WorkbenchCommand.REDO: session.RestoreSpeakerEdit(true); break;
            case WorkbenchCommand.SPLIT_SUBTITLE: review.SplitPreview(session.ProjectPosition); break;
            case WorkbenchCommand.MERGE_SUBTITLE: review.MergePreview(); break;
            case WorkbenchCommand.DELETE_SUBTITLE: review.DeletePreview(); break;
            case WorkbenchCommand.COPY_CLIPS: review.CopyPreview(); break;
            case WorkbenchCommand.PASTE_CLIPS: review.PastePreview(session.ProjectPosition); break;
            case WorkbenchCommand.AUDITION_SUBTITLE: review.PlayMixCommand.Execute(null); break;
            case WorkbenchCommand.APPLY_TIMING_POST_PROCESSOR: review.ProcessPreviewCommand.Execute(null); break;
        }
    }
}

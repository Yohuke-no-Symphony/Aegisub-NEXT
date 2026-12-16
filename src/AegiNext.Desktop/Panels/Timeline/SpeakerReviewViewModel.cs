using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed class SpeakerReviewViewModel : ObservableObject
{
    private readonly WorkbenchSession session;
    private readonly TimelinePanelViewModel timeline;
    private SpeakerTimelineSnapshot snapshot = new(new(), null);
    private IReadOnlyList<SpeakerResultRow> allResults = [];
    private Dictionary<Guid, int> resultIndexes = [];
    private Guid? selectedTurnId;
    private SpeakerChoice? filter;
    private SpeakerChoice? assignment;
    private SpeakerChoice? profile;
    private bool refreshing;
    private bool areSpeakerRowsVisible;
    private int generatableCount;
    private int selectedIndex = -1;

    internal SpeakerReviewViewModel(WorkbenchSession session, TimelinePanelViewModel timeline)
    {
        this.session = session;
        this.timeline = timeline;
        AnalyzeCommand = new(AnalyzeAsync, () => session.CanAnalyzeSpeakers && !IsRunning);
        CancelCommand = new(CancelAnalysis, () => IsRunning && !IsCancelling && session.SpeakerAnalysisStatus?.CanCancel != false);
        ClearCommand = new(session.ClearSpeakerAnalysis, () => session.SpeakerPreview is not null || IsRunning && !IsCancelling);
        OpenLibraryCommand = new(() => session.RequestEffectLibraryAsync(EffectLibraryPage.VOICES));
        PreviousCommand = new(() => MoveSelection(-1), () => selectedIndex > 0);
        NextCommand = new(() => MoveSelection(1), () => selectedIndex < Results.Count - 1);
        AssignCommand = new(() => RunAsync(AssignAsync), () => selectedTurnId.HasValue && Assignment?.Id is not null);
        AssignGroupCommand = new(() => RunAsync(AssignGroupAsync), () => CanReviewGroup &&
            Assignment?.Id is { } role && SelectedPreviewTurn?.CanAssignGroup(role) == true);
        PlayMixCommand = new(() => PlayAsync(false), () => SelectedSavedLine is not null
            ? session.SelectedCueId == selectedTurnId && session.CanAuditionSubtitle : SelectedPreviewTurn is not null);
        PlayTargetCommand = new(() => PlayAsync(true), () => OriginalAudioTurn?.HasTargetAudio == true);
        ApplyCommand = new(ApplyAsync, () => generatableCount > 0);
    }

    internal IReadOnlyList<TimelineSpeakerRow> Rows => snapshot.Rows;
    internal Guid? SelectedTurnId => selectedTurnId;
    internal Guid? SelectedIndependentTurnId => OriginalAudioTurn is { IsOverlap: false } turn ? turn.Id : null;

    public IReadOnlyList<SpeakerChoice> Filters { get; private set; } = [];
    public IReadOnlyList<SpeakerChoice> Assignments { get; private set; } = [];
    public IReadOnlyList<SpeakerChoice> Profiles { get; private set; } = [];
    public IReadOnlyList<SpeakerResultRow> Results { get; private set; } = [];
    public bool IsRunning => session.IsSpeakerAnalysisRunning;
    public bool IsCancelling => session.IsSpeakerAnalysisCancelling;
    public bool HasSpeakerRows => Rows.Count > 0;
    public bool AreSpeakerRowsVisible
    {
        get => areSpeakerRowsVisible;
        set => SetProperty(ref areSpeakerRowsVisible, value);
    }
    public string? AnalysisStage => session.SpeakerAnalysisStatus?.Progress.Stage;
    public double? AnalysisFraction => session.SpeakerAnalysisStatus?.Progress.Fraction;
    public string ScopeText => timeline.PlaybackRange is { } range
        ? $"{TimelineTimeText.Format(range.Start)} – {TimelineTimeText.Format(range.End)}"
        : Localization.Get("SpeechAnalysis.WholeAudio");
    public string EmptyText => Localization.Get(session.CanAnalyzeSpeakers
        ? "SpeechAnalysis.EmptySpeakers" : "SpeechAnalysis.NoMedia");
    public bool HasNoResults => Results.Count == 0;
    public bool ShowEmptyState => HasNoResults && !IsRunning;
    public string GenerationSummary => Localization.Format("SpeechAnalysis.GeneratedCount", generatableCount);
    public string? TimingFallbackText
    {
        get
        {
            if (snapshot.Analysis?.IncompatibleModels is not { Count: > 0 } skipped)
            {
                return TimingWarning;
            }
            var roles = string.Join(", ", skipped.Select(item => $"{item.Name} ({item.RequiredModelId})"));
            var warning = Localization.Format("SpeechAnalysis.IncompatibleModels", roles);
            return TimingWarning is { } timing ? timing + Environment.NewLine + warning : warning;
        }
    }

    private string? TimingWarning => snapshot.Analysis?.TimingFallbackReason switch
    {
        "koumori_unavailable" => Localization.Get("SpeechAnalysis.TimingFallbackUnavailable"),
        "koumori_failed" => Localization.Get("SpeechAnalysis.TimingFallbackFailed"),
        _ => null
    };

    public SpeakerChoice? Filter
    {
        get => filter;
        set
        {
            if (!refreshing && value is not null && SetProperty(ref filter, value))
            {
                RefreshResults();
            }
        }
    }

    public SpeakerChoice? Assignment
    {
        get => assignment;
        set
        {
            if (!refreshing && SetProperty(ref assignment, value))
            {
                AssignCommand.NotifyCanExecuteChanged();
                AssignGroupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public SpeakerChoice? Profile
    {
        get => profile;
        set
        {
            if (!refreshing && value is not null)
            {
                SetProperty(ref profile, value);
            }
        }
    }

    public SpeakerResultRow? SelectedResult
    {
        get => selectedIndex >= 0 && selectedIndex < Results.Count ? Results[selectedIndex] : null;
        set
        {
            if (!refreshing && value is not null && value.Id != selectedTurnId)
            {
                SelectTurn(value.Id, locate: true);
            }
        }
    }

    internal Func<string, CancellationToken, Task>? PresentError { get; set; }

    public bool HasSelection => selectedTurnId.HasValue;
    public bool CanReviewGroup => SelectedSavedLine is null && SelectedPreviewTurn is { GroupId: not null, CanReviewTogether: true };
    public string? SuggestionText => SuggestedSpeaker is { } choice
        ? Localization.Format("SpeechAnalysis.SuggestedSpeaker", choice.Name) : null;
    public string SelectionLabel
    {
        get
        {
            var overlap = OriginalAudioTurn?.IsOverlap == true ? Localization.Get("Workbench.SpeakerOverlap") : null;
            if (SelectedResult?.NeedsReview != true)
            {
                return overlap ?? string.Empty;
            }
            var review = SelectedPreviewTurn?.IsTooShort == true
                ? Localization.Get("SpeechAnalysis.FragmentTooShort")
                : Localization.Get("SpeechAnalysis.NeedsReview");
            return overlap is null ? review : $"{overlap} · {review}";
        }
    }
    public IRelayCommand AnalysisCommand => IsRunning ? CancelCommand : AnalyzeCommand;
    public AsyncRelayCommand AnalyzeCommand { get; }
    public AsyncRelayCommand OpenLibraryCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    public AsyncRelayCommand PlayMixCommand { get; }
    public AsyncRelayCommand PlayTargetCommand { get; }
    public AsyncRelayCommand AssignCommand { get; }
    public AsyncRelayCommand AssignGroupCommand { get; }
    public AsyncRelayCommand ApplyCommand { get; }

    private SpeakerTurnPreview? SelectedPreviewTurn => selectedTurnId is { } id ? snapshot.Turns.GetValueOrDefault(id) : null;
    private SubtitleLine? SelectedSavedLine => selectedTurnId is { } id ? snapshot.Saved.GetValueOrDefault(id) : null;
    private SpeakerChoice? SuggestedSpeaker => SelectedSavedLine is null &&
        SelectedPreviewTurn is { NeedsReview: true, IsIndividuallyReviewed: false, SuggestedSpeakerId: { } id }
            ? Assignments.FirstOrDefault(choice => choice.Id == id) : null;
    private SpeakerTurnPreview? OriginalAudioTurn => SelectedPreviewTurn is { } turn && snapshot.MatchesOriginalAudio(turn) ? turn : null;

    internal void Refresh() => Refresh(timeline.Document, session.SpeakerPreview);

    internal void Refresh(ProjectDocument document, SpeakerAnalysisPreview? analysis)
    {
        var next = new SpeakerTimelineSnapshot(document, analysis);
        var resultChanged = snapshot.Analysis?.ResultId != analysis?.ResultId;
        var preservedAssignment = !resultChanged && selectedTurnId is { } id &&
            snapshot.Saved.GetValueOrDefault(id) == next.Saved.GetValueOrDefault(id) &&
            snapshot.Turns.GetValueOrDefault(id) == next.Turns.GetValueOrDefault(id) ? assignment?.Id : null;
        snapshot = next;
        allResults = Rows.SelectMany(row => row.Turns.Where(turn => next.Turns.ContainsKey(turn.Id))
                .Select(turn => new SpeakerResultRow(row, turn)))
            .OrderBy(row => row.Turn.Start).ThenBy(row => row.Turn.End).ToArray();
        var resultSpeakers = allResults.Select(row => row.SpeakerId).ToHashSet();
        refreshing = true;
        try
        {
            var all = new SpeakerChoice(null, Localization.Get("Workbench.SpeakerAll"));
            var library = session.SpeakerProfiles;
            Filters = [all, .. Rows.Where(row => resultSpeakers.Contains(row.Id)).Select(row => new SpeakerChoice(row.Id, row.Name))];
            var libraryIds = library.Select(speaker => speaker.Id).ToHashSet();
            var projectRoles = snapshot.Speakers.ToDictionary(speaker => speaker.Id);
            Assignments = snapshot.Speakers.Where(speaker => !libraryIds.Contains(speaker.Id))
                .Concat(library.Select(speaker => projectRoles.GetValueOrDefault(speaker.Id, speaker)))
                .Where(speaker => speaker.Id != Guid.Empty).Select(ToChoice).ToArray();
            Profiles = [all, .. session.SpeakerAnalysisProfiles.Select(ToChoice)];
            filter = Filters.FirstOrDefault(item => item.Id == filter?.Id) ?? all;
            profile = Profiles.FirstOrDefault(item => item.Id == profile?.Id) ?? all;
            OnPropertyChanged(nameof(Filters));
            OnPropertyChanged(nameof(Filter));
            OnPropertyChanged(nameof(Assignments));
            OnPropertyChanged(nameof(Profiles));
            OnPropertyChanged(nameof(Profile));
            RefreshResults(preservedAssignment);
        }
        finally
        {
            refreshing = false;
        }
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasSpeakerRows));
        OnPropertyChanged(nameof(TimingFallbackText));
        if (resultChanged)
        {
            AreSpeakerRowsVisible = allResults.Count > 0;
        }
        RefreshAvailability();
    }

    internal void RefreshAvailability()
    {
        RefreshAnalysisStatus();
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(EmptyText));
        PlayMixCommand.NotifyCanExecuteChanged();
    }

    internal void RefreshAnalysisStatus()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(IsCancelling));
        OnPropertyChanged(nameof(AnalysisCommand));
        OnPropertyChanged(nameof(AnalysisStage));
        OnPropertyChanged(nameof(AnalysisFraction));
        AnalyzeCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
    }

    private void CancelAnalysis()
    {
        if (CancelCommand.CanExecute(null))
        {
            session.CancelSpeakerAnalysis();
        }
    }

    private void RefreshResults(Guid? preservedAssignment = null)
    {
        var results = filter?.Id is { } speakerId ? allResults.Where(row => row.SpeakerId == speakerId).ToArray() : allResults;
        resultIndexes = results.Select((row, index) => (row.Id, index)).ToDictionary(entry => entry.Id, entry => entry.index);
        Results = results;
        generatableCount = results.Count(row => snapshot.CanGenerate(row.Turn));
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(GenerationSummary));
        UpdateSelection(selectedTurnId is { } id ? resultIndexes.GetValueOrDefault(id, -1) : -1, preservedAssignment);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    internal void SelectTurn(Guid id, bool locate = false)
    {
        if (!resultIndexes.ContainsKey(id) && filter?.Id is not null &&
            allResults.Any(row => row.Id == id))
        {
            Filter = Filters[0];
        }

        if (!resultIndexes.TryGetValue(id, out var index))
        {
            if (snapshot.Saved.ContainsKey(id))
            {
                timeline.SelectCue(id);
            }
            return;
        }

        if (snapshot.Saved.ContainsKey(id))
        {
            timeline.SelectCue(id);
        }
        UpdateSelection(index);
        if (locate && session.ViewModel.Preview.CanSeek)
        {
            var start = Results[index].Turn.Start;
            var position = WorkbenchSession.ToSeconds(start);
            if (position < timeline.ViewStart || position >= timeline.ViewStart + timeline.VisibleDuration)
            {
                timeline.ViewStart = Math.Max(0, position - timeline.VisibleDuration / 2);
            }
            _ = RunAsync(() => timeline.SeekAsync(start));
        }
    }

    private void MoveSelection(int delta)
    {
        var index = selectedIndex + delta;
        if (index >= 0 && index < Results.Count)
        {
            SelectTurn(Results[index].Id, locate: true);
        }
    }

    private void UpdateSelection(int index, Guid? preservedAssignment = null)
    {
        selectedIndex = index;
        selectedTurnId = SelectedResult?.Id;
        var speakerId = SelectedSavedLine is { } line ? line.SpeakerId : SelectedPreviewTurn?.SpeakerId;
        assignment = Assignments.FirstOrDefault(item => item.Id == preservedAssignment) ??
            SuggestedSpeaker ?? Assignments.FirstOrDefault(item => item.Id == speakerId);
        OnPropertyChanged(nameof(SelectedResult));
        OnPropertyChanged(nameof(Assignment));
        OnPropertyChanged(nameof(SelectedTurnId));
        OnPropertyChanged(nameof(SelectedIndependentTurnId));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(CanReviewGroup));
        OnPropertyChanged(nameof(SuggestionText));
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        PlayMixCommand.NotifyCanExecuteChanged();
        PlayTargetCommand.NotifyCanExecuteChanged();
        AssignCommand.NotifyCanExecuteChanged();
        AssignGroupCommand.NotifyCanExecuteChanged();
    }

    private Task AnalyzeAsync()
    {
        var targetIds = Profile?.Id is { } id ? new[] { id } : null;
        return RunAsync(() => session.RunSpeakerAnalysisAsync(timeline.PlaybackRange, targetRoleIds: targetIds));
    }

    private Task AssignAsync()
    {
        if (selectedTurnId is { } id && assignment?.Id is { } speakerId)
        {
            if (snapshot.Analysis is { } current && SelectedPreviewTurn is not null)
            {
                session.AssignSpeakerTurn(current.ResultId, id, speakerId);
            }
            else
            {
                session.AssignSubtitleSpeaker(id, speakerId);
            }
        }
        return Task.CompletedTask;
    }

    private Task AssignGroupAsync()
    {
        if (CanReviewGroup && snapshot.Analysis is { } current && SelectedPreviewTurn?.GroupId is { } groupId &&
            assignment?.Id is { } speakerId)
        {
            session.AssignSpeakerGroup(current.ResultId, groupId, speakerId);
        }
        return Task.CompletedTask;
    }

    private Task PlayAsync(bool target)
    {
        if (!target && SelectedSavedLine is not null)
        {
            return session.SelectedCueId == selectedTurnId
                ? RunAsync(() => session.PlaySubtitleAuditionAsync(WorkbenchCommand.AUDITION_SUBTITLE)) : Task.CompletedTask;
        }
        return snapshot.Analysis is { } current && OriginalAudioTurn is { } turn
            ? RunAsync(() => session.PlaySpeakerTurnAsync(current.ResultId, turn.Id, target)) : Task.CompletedTask;
    }

    private Task ApplyAsync()
    {
        if (snapshot.Analysis is not { } current)
        {
            return Task.CompletedTask;
        }

        var ids = Results.Select(row => row.Turn).Where(snapshot.CanGenerate).Select(turn => turn.Id).ToArray();
        return RunAsync(() => session.ApplySpeakerAnalysisAsync(current.ResultId, ids));
    }

    private Task RunAsync(Func<Task> operation)
    {
        var token = session.ProjectOperationsToken;
        return session.RunCommandAsync(operation, presentFailure: entry =>
            token.IsCancellationRequested || PresentError is not { } present
                ? Task.CompletedTask : present(entry.Message, token));
    }

    private static SpeakerChoice ToChoice(ProjectSpeaker speaker) => new(speaker.Id, speaker.Name);
}

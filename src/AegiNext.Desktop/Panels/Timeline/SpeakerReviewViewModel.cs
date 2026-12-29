using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed partial class SpeakerReviewViewModel : ObservableObject
{
    private readonly WorkbenchSession session;
    private readonly TimelinePanelViewModel timeline;
    private SpeakerTimelineSnapshot snapshot = new(new(), null);
    private IReadOnlyList<SpeakerResultRow> allResults = [];
    private Dictionary<Guid, int> resultIndexes = [];
    private Guid? selectedTurnId;
    private SpeakerChoice? filter;
    private SpeakerChoice? assignment;
    private bool refreshing;
    private bool areSpeakerRowsVisible;
    private string speakerCountText = string.Empty;
    private int generatableCount;
    private int selectedIndex = -1;

    internal SpeakerReviewViewModel(WorkbenchSession session, TimelinePanelViewModel timeline)
    {
        this.session = session;
        this.timeline = timeline;
        AnalyzeCommand = new(AnalyzeAsync, () => session.CanAnalyzeSpeakers && !IsRunning && !InvalidSpeakerCount);
        CancelCommand = new(CancelAnalysis, () => IsRunning && !IsCancelling && session.SpeakerAnalysisStatus?.CanCancel != false);
        ClearCommand = new(session.ClearSpeakerAnalysis, () => session.SpeakerPreview is not null || IsRunning && !IsCancelling);
        OpenLibraryCommand = new(() => session.RequestEffectLibraryAsync(EffectLibraryPage.VOICES));
        PreviousCommand = new(() => MoveSelection(-1), () => selectedIndex > 0);
        NextCommand = new(() => MoveSelection(1), () => selectedIndex < Results.Count - 1);
        AssignCommand = new(() => RunAsync(AssignAsync), () => selectedTurnId.HasValue && Assignment?.Id is not null);
        CreateAnonymousCommand = new(() => RunAsync(CreateAnonymousAsync), () => CanCreateAnonymous);
        AssignGroupCommand = new(() => RunAsync(AssignGroupAsync), () => CanReviewGroup &&
            Assignment?.Id is { } role && SelectedPreviewTurn?.CanAssignGroup(role) == true);
        PlayMixCommand = new(() => PlayAsync(false), () => SelectedSavedLine is not null
            ? session.SelectedCueId == selectedTurnId && session.CanAuditionSubtitle : SelectedPreviewTurn is not null);
        PlayTargetCommand = new(() => PlayAsync(true), () => OriginalAudioTurn?.HasTargetAudio == true);
        ApplyCommand = new(ApplyAsync, () => generatableCount > 0);
        SavePreviewCommand = new(SavePreview);
        SplitPreviewCommand = new(() => SplitPreview(session.ProjectPosition));
        MergePreviewCommand = new(MergePreview);
        DeletePreviewCommand = new(DeletePreview);
        MovePreviewCommand = new(MovePreviewAsync);
        ProcessPreviewCommand = new(ProcessPreviewAsync);
        UndoPreviewCommand = new(() => session.RestoreSpeakerEdit(false), () => session.CanUndoSpeakerEdit);
        RedoPreviewCommand = new(() => session.RestoreSpeakerEdit(true), () => session.CanRedoSpeakerEdit);
    }

    internal IReadOnlyList<TimelineSpeakerRow> Rows => snapshot.Rows;
    internal Guid? SelectedTurnId => selectedTurnId;
    internal Guid? SelectedIndependentTurnId => OriginalAudioTurn is { IsOverlap: false } turn ? turn.Id : null;

    public IReadOnlyList<SpeakerChoice> Filters { get; private set; } = [];
    public IReadOnlyList<SpeakerChoice> Assignments { get; private set; } = [];
    public IReadOnlyList<SpeakerResultRow> Results { get; private set; } = [];
    public bool IsRunning => session.IsSpeakerAnalysisRunning;
    public bool IsCancelling => session.IsSpeakerAnalysisCancelling;
    public bool ShowRoster => Roster.Count > 0;
    public string SpeakerCountText
    {
        get => speakerCountText;
        set
        {
            if (SetProperty(ref speakerCountText, value))
            {
                RefreshSpeakerCount();
            }
        }
    }

    internal int? ExpectedSpeakerCount =>
        int.TryParse(SpeakerCountText.Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var count) && count > 0 ? count : null;
    public bool InvalidSpeakerCount => !string.IsNullOrWhiteSpace(SpeakerCountText) &&
        !ExpectedSpeakerCount.HasValue;

    private void RefreshSpeakerCount()
    {
        OnPropertyChanged(nameof(InvalidSpeakerCount));
        AnalyzeCommand.NotifyCanExecuteChanged();
    }

    public IReadOnlyList<SpeakerRosterChoice> Roster { get; private set; } = [];
    public string? JointDetails
    {
        get
        {
            if (snapshot.Analysis is not { TimingMode: "koumori_joint" } analysis || OriginalAudioTurn is not { TimingEdited: false } turn)
            {
                return null;
            }
            var lines = new List<string>();
            foreach (var index in turn.CandidateIndices)
            {
                var source = analysis.JointCandidates[index];
                lines.Add(Localization.Format("SpeechAnalysis.JointSource", index + 1, source.Slot + 1, source.Score));
            }
            var reason = turn.TimingReason switch
            {
                "nemotron_gap" => "SpeechAnalysis.NemotronGap",
                "joint_extra" => "SpeechAnalysis.JointExtra",
                "joint_split" => "SpeechAnalysis.JointSplit",
                _ => null
            };
            if (reason is not null)
            {
                lines.Add(Localization.Get(reason));
            }
            lines.Add(Localization.Format("SpeechAnalysis.JointClean",
                turn.EvidenceSamples / (double)SpeakerWaveFile.SAMPLE_RATE));
            lines.AddRange(turn.LocalCandidates.Select(candidate => $"{candidate.Name}  {candidate.Score:F2}"));
            foreach (var item in turn.OverlapEvidence)
            {
                var message = item.Activity < .5 ? "SpeechAnalysis.SondTimingOnly" :
                    item.Contextual ? "SpeechAnalysis.SondContext" :
                    item.UniqueTarget ? "SpeechAnalysis.SondTarget" : "SpeechAnalysis.SondMix";
                lines.Add(Localization.Format(message, (item.End - item.Start) / (double)SpeakerWaveFile.SAMPLE_RATE,
                    item.Known));
                foreach (var candidate in item.Candidates)
                {
                    var id = candidate.Role;
                    if (candidate.Group is { } group && analysis.FindGroup(group) is { } groupId)
                    {
                        id = analysis.Turns.FirstOrDefault(t => t.GroupId == groupId && !t.IsIndividuallyReviewed)?.SpeakerId;
                    }
                    var name = Assignments.FirstOrDefault(p => p.Id == id)?.Name ??
                        analysis.Speakers.FirstOrDefault(p => p.Id == id)?.Name;
                    if (name is not null)
                    {
                        lines.Add(Localization.Format("SpeechAnalysis.SondScores", name, candidate.Sond, candidate.Cam));
                    }
                }
                if (item.Candidates.Length == 1 && item.Known == 0)
                {
                    lines.Add(Localization.Get("SpeechAnalysis.SondSingle"));
                }
            }
            if (turn.VideoEvidence.FirstOrDefault() is { } reference)
            {
                lines.Add(Localization.Format("SpeechAnalysis.JointReference", reference.SupportingClips, reference.Score));
            }
            if (turn.IdentitySource == "unassigned" && turn.ReviewReason == "speaker_identity_conflict")
            {
                lines.Add(Localization.Get("SpeechAnalysis.JointConflict"));
            }
            return string.Join(Environment.NewLine, lines);
        }
    }
    public string? OverlapWarning => snapshot.Analysis?.OverlapWarning is { } key ? Localization.Get(key) : null;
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
    public bool CanCreateAnonymous => snapshot.Analysis?.TimingMode == "koumori_joint" && SelectedSavedLine is null &&
        SelectedPreviewTurn?.SpeakerId == Guid.Empty;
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
    public AsyncRelayCommand CreateAnonymousCommand { get; }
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
        if (resultChanged)
        {
            copiedTurns = [];
            editSelection.Clear();
            PreviewError = null;
        }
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
            if (!Roster.Select(x => (x.Id, x.Name)).SequenceEqual(library.Select(x => (x.Id, x.Name))))
            {
                var selected = Roster.Where(x => x.Selected).Select(x => x.Id).ToHashSet();
                Roster = library.Select(x => new SpeakerRosterChoice(x.Id, x.Name, selected.Contains(x.Id))).ToArray();
                OnPropertyChanged(nameof(Roster));
                OnPropertyChanged(nameof(ShowRoster));
            }
            filter = Filters.FirstOrDefault(item => item.Id == filter?.Id) ?? all;
            OnPropertyChanged(nameof(Filters));
            OnPropertyChanged(nameof(Filter));
            OnPropertyChanged(nameof(Assignments));
            RefreshResults(preservedAssignment);
        }
        finally
        {
            refreshing = false;
        }
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasSpeakerRows));
        OnPropertyChanged(nameof(TimingFallbackText));
        OnPropertyChanged(nameof(OverlapWarning));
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
        RefreshEditAvailability();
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
        RefreshPreviewFields();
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
        OnPropertyChanged(nameof(CanCreateAnonymous));
        OnPropertyChanged(nameof(SuggestionText));
        OnPropertyChanged(nameof(JointDetails));
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        PlayMixCommand.NotifyCanExecuteChanged();
        PlayTargetCommand.NotifyCanExecuteChanged();
        AssignCommand.NotifyCanExecuteChanged();
        CreateAnonymousCommand.NotifyCanExecuteChanged();
        AssignGroupCommand.NotifyCanExecuteChanged();
    }

    private Task AnalyzeAsync() =>
        RunAsync(() => session.RunSpeakerAnalysisAsync(timeline.PlaybackRange,
            roster: ShowRoster ? Roster.Where(item => item.Selected).Select(item => item.Id).ToHashSet() : null,
            expectedSpeakerCount: ExpectedSpeakerCount));

    private Task AssignAsync()
    {
        if (selectedTurnId is { } id && assignment?.Id is { } speakerId && CommitPreviewDraft())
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

    private Task CreateAnonymousAsync()
    {
        if (CanCreateAnonymous && snapshot.Analysis is { } current && selectedTurnId is { } id)
        {
            session.CreateAnonymousSpeaker(current.ResultId, id);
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
        if (!CommitPreviewDraft() || snapshot.Analysis is not { } current)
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

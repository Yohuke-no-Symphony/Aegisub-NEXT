using System.Collections.Immutable;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AegiNext.Desktop.Workspace;
using AegiNext.Desktop.Editing;
using AegiNext.Core.Projects;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Panels.Subtitles;

internal sealed class SubtitlesPanelViewModel : ObservableObject
{
    private readonly WorkbenchSession session;
    private SubtitleRow[] rows = [];
    private SubtitleRow[] visibleRows = [];
    private SubtitleRow? selectedRow;
    private string? validationError;
    private Guid? invalidRowId;
    private ImmutableArray<ProjectTrack> tracks = [];
    private ProjectTrack? selectedTrack;
    private ProjectDocument? moveContextDocument;
    private Guid[] moveContextIds = [];
    private SubtitleColorTagFilter colorTagFilter = SubtitleColorTagFilter.All;
    private SubtitleColorTagFilterChoice[] colorTagFilters = [];
    private Guid filterProjectId;
    private bool hideTimes;
    private bool hideDuration;

    internal SubtitlesPanelViewModel(WorkbenchSession session)
    {
        this.session = session;
        MoveCommand = new(() => session.MoveSubtitleSelectionAsync(moveContextIds, moveContextDocument),
            () => moveContextIds.Length > 0 && ReferenceEquals(moveContextDocument, session.DocumentSnapshot) &&
                !session.IsClosing && !session.IsProjectBusy && !session.IsUpdating);
        MergeCueCommand = new(session.MergeVisibleSubtitleSelectionAsync, () => session.CanMergeVisibleSubtitleSelection);
    }

    public SubtitleRow[] Rows
    {
        get => rows;
        set
        {
            if (SetProperty(ref rows, value))
            {
                RefreshVisibleRows();
            }
        }
    }

    public SubtitleRow? SelectedRow
    {
        get => selectedRow;
        set => SetProperty(ref selectedRow, value);
    }

    public IReadOnlyList<Guid> SelectedIds => session.SelectedSubtitleIds;

    public bool HideTimes
    {
        get => hideTimes;
        set => SetProperty(ref hideTimes, value);
    }

    public bool HideDuration
    {
        get => hideDuration;
        set => SetProperty(ref hideDuration, value);
    }

    public AsyncRelayCommand MoveCommand { get; }

    internal void SetMoveContext()
    {
        moveContextDocument = session.DocumentSnapshot;
        moveContextIds = SelectedIds.ToArray();
        RefreshMoveCommand();
    }

    internal void RefreshMoveCommand() => MoveCommand.NotifyCanExecuteChanged();

    internal void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedIds));
        MergeCueCommand.NotifyCanExecuteChanged();
    }

    public SubtitleRow[] VisibleRows => visibleRows;
    public ImmutableArray<ProjectTrack> Tracks => tracks;
    public ProjectTrack? SelectedTrack => selectedTrack;
    public SubtitleColorTagFilterChoice[] ColorTagFilters => colorTagFilters;
    public SubtitleColorTagFilterChoice? SelectedColorTagFilter => colorTagFilters.FirstOrDefault(choice => choice.Value == colorTagFilter);
    public bool IsColorTagFilterActive => !colorTagFilter.IsAll;
    public string ColorTagFilterHint => Localization.Get("Workbench.ColorTag.Filter") + " · " + SelectedColorTagFilter?.Name;
    internal SubtitleColorTagFilter ColorTagFilter => colorTagFilter;

    internal void RefreshColorTags()
    {
        var document = session.DocumentSnapshot;
        if (filterProjectId != document.Id || colorTagFilter.TagId is { } tagId && !document.ColorTags.Any(tag => tag.Id == tagId))
        {
            colorTagFilter = SubtitleColorTagFilter.All;
        }
        filterProjectId = document.Id;
        SubtitleColorTagFilterChoice[] choices =
        [
            new(SubtitleColorTagFilter.All, Localization.Get("Workbench.ColorTag.All")),
            new(SubtitleColorTagFilter.Untagged, Localization.Get("Workbench.ColorTag.None")),
            .. document.ColorTags.Select(tag => new SubtitleColorTagFilterChoice(new(false, tag.Id), tag.Name, tag.ColorHex))
        ];
        if (!colorTagFilters.SequenceEqual(choices))
        {
            colorTagFilters = choices;
            OnPropertyChanged(nameof(ColorTagFilters));
        }
        OnPropertyChanged(nameof(SelectedColorTagFilter));
        OnPropertyChanged(nameof(IsColorTagFilterActive));
        OnPropertyChanged(nameof(ColorTagFilterHint));
        RefreshVisibleRows();
    }

    internal void AcceptColorTagFilter(SubtitleColorTagFilter value)
    {
        colorTagFilter = value;
        OnPropertyChanged(nameof(SelectedColorTagFilter));
        OnPropertyChanged(nameof(IsColorTagFilterActive));
        OnPropertyChanged(nameof(ColorTagFilterHint));
        RefreshVisibleRows();
    }

    internal bool IsRowVisible(Guid id) => visibleRows.Any(row => row.Id == id);

    /// <summary>Switch between list tags for filtering within the unified draft boundary.</summary>
    public bool SelectColorTagFilter(SubtitleColorTagFilterChoice choice)
    {
        var accepted = session.TrySelectSubtitleColorTagFilter(choice.Value);
        OnPropertyChanged(nameof(SelectedColorTagFilter));
        return accepted;
    }

    internal void UpdateTracks(ImmutableArray<ProjectTrack> values, Guid? currentId)
    {
        if (!tracks.SequenceEqual(values))
        {
            tracks = values;
            OnPropertyChanged(nameof(Tracks));
        }

        var track = currentId is { } id ? values.Single(value => value.Id == id) : null;
        if (selectedTrack != track)
        {
            selectedTrack = track;
            OnPropertyChanged(nameof(SelectedTrack));
        }

        RefreshVisibleRows();
    }

    private void RefreshVisibleRows()
    {
        var indexed = Rows.ToDictionary(row => row.Id);
        var values = SelectedTrack is { } track
            ? session.ClipIndex.GetTrackSubtitles(track.Id).Where(colorTagFilter.Matches)
                .Where(line => indexed.ContainsKey(line.Id)).Select(line => indexed[line.Id]).ToArray() : [];
        for (var index = 0; index < values.Length; index++)
        {
            values[index].DisplayNumber = index + 1;
        }
        if (!visibleRows.SequenceEqual(values))
        {
            visibleRows = values;
            OnPropertyChanged(nameof(VisibleRows));
        }
        MergeCueCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Switch to the current subtitle track, retaining the unified commit boundary for all drafts.</summary>
    public void SelectTrack(Guid id) => session.SelectTrack(id);

    public string? ValidationError
    {
        get => validationError;
        set => SetProperty(ref validationError, value);
    }

    public Guid? InvalidRowId
    {
        get => invalidRowId;
        set => SetProperty(ref invalidRowId, value);
    }

    public ICommand DetailsCommand => session.ViewModel.GetCommand(AegiNext.Desktop.Shortcuts.WorkbenchCommand.OPEN_SUBTITLE_DETAILS);

    public ICommand AddCueCommand => session.ViewModel.GetCommand(AegiNext.Desktop.Shortcuts.WorkbenchCommand.ADD_SUBTITLE);

    public ICommand DeleteCueCommand => session.ViewModel.GetCommand(AegiNext.Desktop.Shortcuts.WorkbenchCommand.DELETE_SUBTITLE);

    public ICommand SplitCueCommand => session.ViewModel.GetCommand(AegiNext.Desktop.Shortcuts.WorkbenchCommand.SPLIT_SUBTITLE);

    public AsyncRelayCommand MergeCueCommand { get; }
    /// <summary>Select the subtitle, and verify the draft before committing it.</summary>
    public void SelectCue(Guid id) => session.SelectCue(id);
    /// <summary>Synchronize the main items of the subtitle list with the complete selected set. Verify the draft before switching.</summary>
    public bool SelectRows(Guid? primaryId, IEnumerable<Guid> ids) => session.SelectSubtitleRows(primaryId, ids);
    /// <summary>Activate the inline editing feature for this row, retaining the multiple selection set that includes this row.</summary>
    public void FocusRow(Guid id) => session.FocusSubtitleRow(id);
    /// <summary>The focus commit uses a unified atomic draft boundary.</summary>
    public void CommitRow(SubtitleRow row) => session.CommitRow(row);

    internal void RestoreInvalidTime(SubtitleRow row, bool start)
    {
        if (!row.HasValidTimes(session.ClipIndex))
        {
            row.RestoreTime(start);
        }
    }

    /// <summary>Commit the draft to activate the next line, or create subtitles from the end of the current line until the playback progress.</summary>
    public Task<Guid?> AdvanceRowAsync(Guid id) => session.AdvanceSubtitleRowAsync(id);
}

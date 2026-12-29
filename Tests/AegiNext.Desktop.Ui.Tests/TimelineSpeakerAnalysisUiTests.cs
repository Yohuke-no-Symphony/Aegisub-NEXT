using System.Reflection;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Panels.SpeechAnalysis;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Workspace;
using AegiNext.Koumori;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Audio;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelineSpeakerAnalysisUiTests
{
    [AvaloniaFact]
    public async Task NemotronKeepsJointAnalysisAndRosterWithoutVoxLockOrModeSwitches()
    {
        await using var context = new MainWindowTestContext();
        var application = context.Session.ApplicationContext;
        await application.Initialization;
        var window = await OpenSpeakersAsync(context);
        var review = context.ViewModel.Timeline.SpeakerReview;
        var panel = Assert.Single(window.GetVisualDescendants().OfType<SpeakerReviewView>());
        Assert.Null(panel.FindControl<CheckBox>("NemotronAnalysis"));
        Assert.Null(panel.FindControl<CheckBox>("NemotronVoxLock"));
        var count = UiTestActions.Find<NumericDraftInput>(window, "SpeakerCountInput");
        Assert.True(UiTestActions.Find<Grid>(window, "SpeakerCountRow").IsVisible);
        Assert.Null(review.ExpectedSpeakerCount);
        Assert.Null(panel.FindControl<ComboBox>("SpeakerProfile"));
        Assert.True(UiTestActions.Find<ComboBox>(window, "SpeakerFilter").IsEffectivelyEnabled);
        Assert.Null(panel.FindControl<CheckBox>("JointAnalysis"));
        count.RawText = "2.5";
        Assert.True(review.InvalidSpeakerCount);
        Assert.False(review.AnalyzeCommand.CanExecute(null));
        count.RawText = "0";
        Assert.True(review.InvalidSpeakerCount);
        count.RawText = "4";
        Assert.False(review.InvalidSpeakerCount);
        Assert.Equal(4, review.ExpectedSpeakerCount);
        var language = Localization.SelectedLanguageID;
        try
        {
            foreach (var id in new[] { "zh-CN", "ja-JP", "en-US" })
            {
                Localization.SetLanguage(id);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Localization.Get("SpeechAnalysis.ExpectedSpeakers"), AutomationProperties.GetName(count));
                Assert.Equal(Localization.Get("SpeechAnalysis.ExpectedSpeakersHint"), ToolTip.GetTip(count));
                Assert.Equal(4, review.ExpectedSpeakerCount);
            }
        }
        finally
        {
            Localization.SetLanguage(language);
        }
        var sample = Path.Combine(context.Session.PreferencesStore.DirectoryPath, "roster-sample.wav");
        SpeakerWaveFile.Write(sample, new float[3 * SpeakerWaveFile.SAMPLE_RATE]);
        var person = new ProjectSpeaker { Name = "角色 A" };
        await application.RunEffectLibraryOperationAsync(() => application.EffectLibrary.RegisterVoiceSampleAsync(
            person, sample, cancellationToken: TestContext.Current.CancellationToken), reportError: false);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var entry = Assert.Single(review.Roster, item => item.Id == person.Id);
        Assert.False(entry.Selected);
        Assert.True(review.ShowRoster);
        var checkbox = Assert.Single(window.GetVisualDescendants().OfType<CheckBox>(),
            box => ReferenceEquals(box.DataContext, entry));
        UiTestActions.Click(window, checkbox);
        Assert.True(entry.Selected);
        review.Refresh();
        Assert.Equal(4, review.ExpectedSpeakerCount);
        count.RawText = "";
        Assert.Null(review.ExpectedSpeakerCount);
        Assert.False(review.InvalidSpeakerCount);
        Assert.True(review.ShowRoster);
        Assert.True(Assert.Single(review.Roster, item => item.Id == person.Id).Selected);
    }

    [AvaloniaFact]
    public async Task NemotronEvidenceAndOverlapWarningUpdateWithLanguageWithoutAssigningRoles()
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        var window = await OpenSpeakersAsync(context);
        var review = context.ViewModel.Timeline.SpeakerReview;
        var a = new ProjectSpeaker { Name = "A" };
        var b = new ProjectSpeaker { Name = "B" };
        var turn = new SpeakerTurnPreview(Guid.NewGuid(), Guid.Empty, new(1), new(2), "", false,
            "speaker_identity_uncertain", false, 0);
        var language = Localization.SelectedLanguageID;
        try
        {
            InstallSpeakerPreview(context.Session, new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(5), [a, b], [turn])
            {
                OverlapWarning = "SpeechAnalysis.SondFailed",
                TimingMode = "koumori_joint",
                JointCandidates = [new(16000, 32000, 0.89f, 1)],
                Turns = [turn with
                {
                    CandidateIndices = [0], TimingReason = "joint", EvidenceSamples = 16000,
                    OverlapEvidence = [new(16000, 19200, 1, 1, true, [new(b.Id, null, .85, .68)])],
                    VideoEvidence = [new(1, a.Id, .79, 3)]
                }]
            });
            review.Refresh();
            review.SelectTurn(turn.Id);
            Assert.Contains(Localization.Format("SpeechAnalysis.JointSource", 1, 2, 0.89f),
                UiTestActions.Find<TextBlock>(window, "JointDetails").Text);
            Assert.Contains(Localization.Format("SpeechAnalysis.JointReference", 3, .79),
                UiTestActions.Find<TextBlock>(window, "JointDetails").Text);
            foreach (var id in new[] { "zh-CN", "ja-JP", "en-US" })
            {
                Localization.SetLanguage(id);
                Dispatcher.UIThread.RunJobs();
                var text = UiTestActions.Find<TextBlock>(window, "JointDetails").Text;
                Assert.Equal(Localization.Get("SpeechAnalysis.SondFailed"),
                    UiTestActions.Find<TextBlock>(window, "OverlapWarning").Text);
                Assert.Null(review.Assignment);
                Assert.Contains(Localization.Format("SpeechAnalysis.SondTarget", .2, 1), text);
                Assert.Contains(Localization.Format("SpeechAnalysis.SondScores", "B", .85, .68), text);
                Assert.False(review.ApplyCommand.CanExecute(null));
            }
        }
        finally
        {
            Localization.SetLanguage(language);
        }
    }

    [AvaloniaFact]
    public void OverlappingTurnsHaveIndependentHitTargetsAndClearingDataReclaimsRows()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl { IsClassicTimingEnabled = true };
        var window = new Window { Width = 640, Height = 340, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            var a = new TimelineSpeakerTurn(Guid.NewGuid(), new(1), new(3), false);
            var b = new TimelineSpeakerTurn(Guid.NewGuid(), new(2), new(4), true);
            var first = new TimelineSpeakerRow(Guid.NewGuid(), "甲", "#648ACB", [a]);
            var second = new TimelineSpeakerRow(Guid.NewGuid(), "乙", "#DEB45A", [b]);
            TimelineSpeakerRow[] rows = [first, second];
            var selected = new List<Guid>();
            timeline.SpeakerTurnSelected += (_, args) => selected.Add(args.Id);
            var baselineHeight = timeline.ContentHeight;
            timeline.SetSpeakerRows(rows, null, true);
            var rowHeight = (timeline.ContentHeight - baselineHeight) / 2;
            Assert.True(rowHeight > 0);
            Click(window, new(timeline.HeaderWidth + 2.5 * timeline.PixelsPerSecond, timeline.RulerHeight + rowHeight * 0.5));
            Click(window, new(timeline.HeaderWidth + 2.5 * timeline.PixelsPerSecond, timeline.RulerHeight + rowHeight * 1.5));
            Assert.Equal(new[] { a.Id, b.Id }, selected);
            timeline.SetSpeakerRows(rows, b.Id, true);
            Assert.Equal(baselineHeight + 2 * rowHeight, timeline.ContentHeight);
            Click(window, new(timeline.HeaderWidth + 4 * timeline.PixelsPerSecond, timeline.RulerHeight + rowHeight * 1.5));
            Assert.Equal(new[] { a.Id, b.Id }, selected);
            timeline.SetSpeakerRows(rows, b.Id, false);
            Assert.Equal(baselineHeight, timeline.ContentHeight);
            Click(window, new(timeline.HeaderWidth + 2.5 * timeline.PixelsPerSecond, timeline.RulerHeight + rowHeight * 0.5));
            Assert.Equal(new[] { a.Id, b.Id }, selected);
            timeline.SetSpeakerRows(rows, b.Id, true);
            Assert.Equal(baselineHeight + 2 * rowHeight, timeline.ContentHeight);
            timeline.SetSpeakerRows([], null, true);
            Assert.Equal(baselineHeight, timeline.ContentHeight);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AssignedCueSnapsToTrustedBoundariesOnlyOfItsSpeaker()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl
        {
            IsClassicTimingEnabled = true, IsKoumoriAvailable = true, IsKoumoriSnapEnabled = true, IsSnapEnabled = true
        };
        var window = new Window { Width = 720, Height = 300, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            var a = new ProjectSpeaker { Name = "甲" };
            var b = new ProjectSpeaker { Name = "乙" };
            var line = new SubtitleLine { Start = new(1), End = new(3), SpeakerId = a.Id, Text = "test" };
            var secondTrack = new ProjectTrack { Name = "乙" };
            var near = new MediaTime(199, 100);
            var secondLine = new SubtitleLine { Start = near, End = new(4), SpeakerId = b.Id, Text = "乙" };
            var document = ProjectEditingOperations.CreateSubtitleClips(
                new() { Speakers = [a, b], Tracks = [ProjectTrack.Default, secondTrack] }, [line], ProjectTrack.DEFAULT_TRACK_ID);
            document = ProjectEditingOperations.CreateSubtitleClips(document, [secondLine], secondTrack.Id);
            var layer = document.Layers.Single(item => item.SubtitleId == line.Id);
            timeline.SetDocument(document, line.Id, layer);
            timeline.KoumoriBoundaries = [new(KoumoriAnalyzer.SAMPLE_RATE, KoumoriBoundaryKind.Start, 1, 0)];
            var correct = new MediaTime(202, 100);
            var trusted = new TimelineSpeakerTurn(Guid.NewGuid(), correct, new(4), false);
            var uncertain = new TimelineSpeakerTurn(Guid.NewGuid(), near, new(3), true);
            var other = uncertain with { Id = Guid.NewGuid(), NeedsReview = false };
            timeline.SetSpeakerRows([new(a.Id, a.Name, a.Color, [trusted, uncertain]), new(b.Id, b.Name, b.Color, [other])],
                null, false);
            MediaTime? snapped = null;
            timeline.ClassicTimingRequested += (_, args) => snapped = args.Time;
            Click(window, new(timeline.HeaderWidth + 1.99 * timeline.PixelsPerSecond, timeline.Bounds.Height - 30));
            Assert.Equal(correct, snapped);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SpeakerRowsPersistAfterHidingTheDockAndSelectingAnExcludedTurnClearsTheFilter()
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        await context.Session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        var a = new ProjectSpeaker { Name = "甲" };
        var b = new ProjectSpeaker { Name = "乙" };
        var first = new SubtitleLine { Start = new(1), End = new(2), SpeakerId = a.Id, Text = "你好" };
        var second = new SubtitleLine { Start = new(3), End = new(4), SpeakerId = b.Id, Text = "你好，乙" };
        var document = ProjectEditingOperations.CreateSubtitleClips(
            context.Session.DocumentSnapshot with { Speakers = [a, b] }, [first, second], ProjectTrack.DEFAULT_TRACK_ID);
        context.ViewModel.Timeline.IsWaveformVisible = false;
        context.ViewModel.Timeline.IsSpectrumVisible = false;
        context.Session.Editor.Reset(document);
        Dispatcher.UIThread.RunJobs();
        var timeline = UiTestActions.Find<SubtitleTimelineControl>(context.Window, "Timeline");
        var hiddenHeight = timeline.ContentHeight;
        var toggle = UiTestActions.Find<ToolbarToggleButton>(context.Window, "TimelineSpeakersButton");
        Assert.False(toggle.IsChecked);
        var window = await OpenSpeakersAsync(context);
        var review = context.ViewModel.Timeline.SpeakerReview;
        Assert.Equal(2, review.Rows.Count);
        Assert.Empty(review.Results);
        Assert.False(UiTestActions.Find<Button>(window, "SpeakerClear").IsEffectivelyEnabled);
        var timingStatus = UiTestActions.Find<TextBlock>(window, "SpeakerTimingFallback");
        Assert.False(timingStatus.IsVisible);
        var pending = new SpeakerTurnPreview(Guid.NewGuid(), a.Id, new(5), new(6), string.Empty, false, null, false, 2);
        var analysis = new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(6), [a, b],
            [new(first.Id, a.Id, first.Start, first.End, first.Text, false, null, false, 0),
             new(second.Id, b.Id, second.Start, second.End, second.Text, false, null, false, 1), pending])
        {
            TimingMode = "activity_only",
            TimingFallbackReason = "koumori_unavailable"
        };
        InstallSpeakerPreview(context.Session, analysis);
        review.Refresh();
        Assert.True(timingStatus.IsVisible);
        Assert.Equal(Localization.Get("SpeechAnalysis.TimingFallbackUnavailable"), timingStatus.Text);
        Assert.True(toggle.IsChecked);
        var timelineHeight = timeline.ContentHeight;
        Assert.True(timelineHeight > hiddenHeight);
        Assert.Equal(3, review.Results.Count);
        UiTestActions.Click(context.Window, toggle);
        Assert.False(toggle.IsChecked);
        Assert.Equal(hiddenHeight, timeline.ContentHeight);
        review.Refresh();
        Assert.False(toggle.IsChecked);
        Assert.Equal(3, review.Results.Count);
        analysis = analysis with { ResultId = Guid.NewGuid(), TimingFallbackReason = "koumori_failed" };
        InstallSpeakerPreview(context.Session, analysis);
        review.Refresh();
        Assert.Equal(Localization.Get("SpeechAnalysis.TimingFallbackFailed"), timingStatus.Text);
        var originalLanguage = Localization.SelectedLanguageID;
        try
        {
            Localization.SetLanguage("ja-JP");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Koumori の時間解析に失敗したため、発話区間を使用しました。", timingStatus.Text);
        }
        finally
        {
            Localization.SetLanguage(originalLanguage);
        }
        Assert.True(toggle.IsChecked);
        Assert.Equal(timelineHeight, timeline.ContentHeight);
        var filter = UiTestActions.Find<ComboBox>(window, "SpeakerFilter");
        filter.SelectedItem = review.Filters.Single(choice => choice.Id == a.Id);
        Assert.Equal(new[] { first.Id, pending.Id }, review.Results.Select(row => row.Id));
        Assert.Equal(timelineHeight, timeline.ContentHeight);

        var results = UiTestActions.Find<ListBox>(window, "SpeakerResults");
        results.SelectedItem = review.Results[0];
        Assert.Equal(first.Id, context.Session.SelectedCueId);
        Assert.Equal(first.Id, review.SelectedTurnId);
        Assert.Equal("00:00:01.000 – 00:00:02.000", review.SelectedResult?.RangeText);
        Assert.False(review.PlayTargetCommand.CanExecute(null));
        Assert.Same(document, context.Session.DocumentSnapshot);
        Assert.False(context.Session.Editor.CanUndo);

        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(context.Window.Layouts.IsVisible(WorkbenchPanelIds.SPEECH_ANALYSIS));
        Assert.Equal(timelineHeight, timeline.ContentHeight);
        review.SelectTurn(second.Id);
        Assert.Null(review.Filter?.Id);
        Assert.Equal(second.Id, review.SelectedTurnId);

        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.AUTO_TIMING);
        var reopened = Assert.Single(context.Window.Layouts.FloatingWindows);
        Dispatcher.UIThread.RunJobs();
        reopened.UpdateLayout();
        Assert.Equal(0, UiTestActions.Find<TabControl>(reopened, "SpeechAnalysisTabs").SelectedIndex);
        Assert.Same(review.SelectedResult, UiTestActions.Find<ListBox>(reopened, "SpeakerResults").SelectedItem);
        var chooser = UiTestActions.Find<ComboBox>(reopened, "SpeakerAssignment");
        chooser.SelectedItem = review.Assignments.Single(choice => choice.Id == a.Id);
        Assert.True(UiTestActions.Find<Button>(reopened, "SpeakerConfirm").IsEnabled);
        await review.AssignCommand.ExecuteAsync(null);
        Assert.Equal(a.Id, context.Session.DocumentSnapshot.Subtitles.Single(line => line.Id == second.Id).SpeakerId);
        Assert.Equal(second.Text, context.Session.DocumentSnapshot.Subtitles.Single(line => line.Id == second.Id).Text);
        Assert.True(context.Session.Editor.Undo());
        Assert.Equal(b.Id, context.Session.DocumentSnapshot.Subtitles.Single(line => line.Id == second.Id).SpeakerId);
        review.SelectTurn(pending.Id);
        var saved = context.Session.DocumentSnapshot;
        var clear = UiTestActions.Find<Button>(reopened, "SpeakerClear");
        Assert.True(clear.IsEffectivelyEnabled);
        Assert.Equal(analysis.ResultId, context.Session.GetSpeakerPreview().ResultId);
        UiTestActions.Click(reopened, clear);
        Assert.Empty(review.Results);
        Assert.Null(review.SelectedTurnId);
        Assert.False(clear.IsEffectivelyEnabled);
        Assert.False(UiTestActions.Find<TextBlock>(reopened, "SpeakerTimingFallback").IsVisible);
        Assert.False(toggle.IsChecked);
        Assert.Equal(hiddenHeight, timeline.ContentHeight);
        Assert.Same(saved, context.Session.DocumentSnapshot);
        Assert.Equal("speaker_result_unavailable", Assert.Throws<McpOperationException>(() =>
            context.Session.GetSpeakerPreview(analysis.ResultId)).Code);
    }

    [AvaloniaFact]
    public async Task SavedCorrectionsOverridePreviewAndUndoRestoresOriginalTargetAudition()
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        var a = new ProjectSpeaker { Name = "A" };
        var b = new ProjectSpeaker { Name = "B" };
        var line = new SubtitleLine { Start = new(1), End = new(3), SpeakerId = a.Id, Text = "已校对" };
        var previous = new SubtitleLine { Start = new(6), End = new(8), SpeakerId = b.Id, Text = "以前生成" };
        var original = ProjectEditingOperations.CreateSubtitleClips(new() { Speakers = [a, b] }, [line, previous], ProjectTrack.DEFAULT_TRACK_ID);
        context.Session.Editor.Reset(original);
        var recognized = new SpeakerTurnPreview(line.Id, a.Id, new(1), new(3), "初稿", true, null, true, 0);
        var pending = new SpeakerTurnPreview(Guid.NewGuid(), a.Id, new(4), new(5), "还没生成", false, null, false, 1);
        var unassigned = new SpeakerTurnPreview(Guid.NewGuid(), Guid.Empty, new(4), new(5), "尚未分配", false, null, false, 2);
        var analysis = new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(5), [a], [recognized, pending, unassigned]);
        var review = context.ViewModel.Timeline.SpeakerReview;
        review.Refresh(original, analysis);
        review.SelectTurn(line.Id);
        Assert.True(review.PlayTargetCommand.CanExecute(null));
        Assert.Equal(4, review.Rows.Sum(row => row.Turns.Count));
        Assert.DoesNotContain(review.Results, row => row.Id == previous.Id);
        var all = review.Filters.Single(choice => choice.Id is null);
        review.Filter = review.Filters.Single(choice => choice.Id == Guid.Empty);
        Assert.Equal(unassigned.Id, Assert.Single(review.Results).Id);
        Assert.False(review.ApplyCommand.CanExecute(null));
        Assert.Contains(review.Assignments, choice => choice.Id == a.Id);
        Assert.DoesNotContain(review.Assignments, choice => choice.Id == Guid.Empty);
        review.Filter = all;
        review.SelectTurn(line.Id);
        var changed = line with { SpeakerId = b.Id, Start = new(2), Text = "手工修正" };
        review.Refresh(original with { Subtitles = [changed, previous] }, analysis);
        Assert.Equal("00:00:02.000 – 00:00:03.000", review.SelectedResult?.RangeText);
        Assert.Equal(b.Id, review.Assignment?.Id);
        Assert.False(review.PlayTargetCommand.CanExecute(null));
        var row = review.Rows.Single(item => item.Id == b.Id);
        Assert.Equal(new MediaTime(2), row.Turns.Single(turn => turn.Id == line.Id).Start);
        Assert.Single(review.Rows.SelectMany(item => item.Turns), turn => turn.Id == line.Id);
        review.Refresh(original, analysis);
        Assert.Equal(a.Id, review.Assignment?.Id);
        Assert.True(review.PlayTargetCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task SuggestionsStayProvisionalAndGroupReviewCreatesFilteredBlankLinesWithoutOverwritingCorrections()
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        await context.Session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        var libraryRole = new ProjectSpeaker { Name = "甲" };
        var other = new ProjectSpeaker { Name = "乙" };
        var provisional = new ProjectSpeaker { Name = "S1" };
        var group = Guid.NewGuid();
        var weak = new SpeakerTurnPreview(Guid.NewGuid(), provisional.Id, new(1), new(2), string.Empty, false,
            "speaker_identity_uncertain", false, 0) { GroupId = group, SuggestedSpeakerId = libraryRole.Id };
        var individual = weak with { Id = Guid.NewGuid(), Start = new(3), End = new(4), SourceIndex = 1 };
        var unrelated = weak with { Id = Guid.NewGuid(), Start = new(5), End = new(6), SourceIndex = 2, GroupId = Guid.NewGuid() };
        var conflict = weak with
        {
            Id = Guid.NewGuid(), Start = new(4), End = new(5), SourceIndex = 3, ReviewReason = "speaker_identity_conflict"
        };
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(6), [libraryRole, other, provisional],
            [weak, individual, unrelated, conflict]);
        var window = await OpenSpeakersAsync(context);
        try
        {
            InstallSpeakerPreview(context.Session, preview);
            var review = context.ViewModel.Timeline.SpeakerReview;
            review.Refresh();
            review.SelectTurn(individual.Id);
            window.UpdateLayout();
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), control => control.Name == "SpeakerTranscript");
            Assert.Equal(libraryRole.Id, review.Assignment?.Id);
            Assert.Contains(libraryRole.Name, UiTestActions.Find<TextBlock>(window, "SpeakerSuggestion").Text);
            Assert.True(review.SelectedResult?.NeedsReview);
            Assert.False(review.ApplyCommand.CanExecute(null));
            Assert.Equal(provisional.Id, context.Session.GetSpeakerPreview().Turns[1].SpeakerId);
            review.Assignment = review.Assignments.Single(choice => choice.Id == other.Id);
            await review.AssignCommand.ExecuteAsync(null);
            Assert.False(review.AssignGroupCommand.CanExecute(null));
            review.SelectTurn(weak.Id);
            Assert.True(UiTestActions.Find<Button>(window, "SpeakerConfirmGroup").IsEffectivelyEnabled);
            await review.AssignGroupCommand.ExecuteAsync(null);
            var turns = context.Session.GetSpeakerPreview().Turns;
            Assert.Equal(libraryRole.Id, turns[0].SpeakerId);
            Assert.Equal(other.Id, turns[1].SpeakerId);
            Assert.True(turns[2].NeedsReview);
            Assert.Equal(provisional.Id, turns[2].SpeakerId);
            Assert.Equal(conflict, turns[3]);
            review.SelectTurn(conflict.Id);
            Assert.False(review.AssignGroupCommand.CanExecute(null));
            Assert.True(review.AssignCommand.CanExecute(null));
            review.SelectTurn(weak.Id);
            review.Filter = review.Filters.Single(choice => choice.Id == libraryRole.Id);
            Assert.True(review.ApplyCommand.CanExecute(null));
            var original = context.Session.DocumentSnapshot;
            await review.ApplyCommand.ExecuteAsync(null);
            var generated = Assert.Single(context.Session.DocumentSnapshot.Subtitles, line => line.Id == weak.Id);
            Assert.Equal(libraryRole.Id, generated.SpeakerId);
            Assert.Equal(string.Empty, generated.Text);
            Assert.Equal(weak.Start, generated.Start);
            Assert.Equal(weak.End, generated.End);
            Assert.Equal(original.Subtitles.Length + 1, context.Session.DocumentSnapshot.Subtitles.Length);
            Assert.False(review.ApplyCommand.CanExecute(null));
            Assert.False(review.AssignGroupCommand.CanExecute(null));
            Assert.True(context.Session.Editor.Undo());
            Assert.Equal(original.Subtitles, context.Session.DocumentSnapshot.Subtitles);
            Assert.True(review.ApplyCommand.CanExecute(null));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("zh-CN", "人声识别", "自动打轴")]
    [InlineData("en-US", "Speaker recognition", "Automatic timing")]
    [InlineData("ja-JP", "話者認識", "自動タイミング")]
    public async Task SpeechAnalysisActionsStayAlignedAcrossTabsAndNarrowWidths(string language, string speakers, string timingTitle)
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        await context.Session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        context.ViewModel.Timeline.PlaybackRange = new(new(2), new(6));
        Localization.SetLanguage(language);
        var window = await OpenSpeakersAsync(context);
        try
        {
            var tabs = UiTestActions.Find<TabControl>(window, "SpeechAnalysisTabs");
            Assert.Equal(speakers, Assert.IsType<TabItem>(tabs.Items[0]).Header);
            Assert.Equal(timingTitle, Assert.IsType<TabItem>(tabs.Items[1]).Header);
            var scope = UiTestActions.Find<Grid>(window, "SpeakerScope");
            var scopeValue = UiTestActions.Find<TextBlock>(window, "SpeakerScopeValue");
            var filter = UiTestActions.Find<ComboBox>(window, "SpeakerFilter");
            var analyze = UiTestActions.Find<SpeechAnalysisRunButton>(window, "SpeakerAnalyze");
            var library = UiTestActions.Find<Button>(window, "SpeakerLibrary");
            var libraryIcon = Assert.IsType<IconText>(library.Content);
            var libraryName = Localization.Get("Workbench.SpeakerLibrary");
            foreach (var width in new[] { 680, 320, 960 })
            {
                tabs.SelectedIndex = 0;
                window.Width = width;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var analyzeBounds = BoundsInWindow(analyze);
                var libraryBounds = BoundsInWindow(library);
                var scopeBounds = BoundsInWindow(scope);
                var filterBounds = BoundsInWindow(filter);
                Assert.Equal(analyzeBounds.Top, libraryBounds.Top, 1);
                Assert.Equal(analyzeBounds.Center.Y, scopeBounds.Center.Y, 1);
                Assert.Equal(32, analyzeBounds.Height, 1);
                Assert.Equal(analyzeBounds.Height, libraryBounds.Height, 1);
                Assert.True(libraryBounds.Left >= scopeBounds.Right);
                Assert.InRange(analyzeBounds.Left, libraryBounds.Right, window.ClientSize.Width - analyzeBounds.Width);
                Assert.Equal(analyzeBounds.Bottom + 8, filterBounds.Top, 1);
                Assert.True(filterBounds.Right <= window.ClientSize.Width);
                Assert.Equal("00:00:02.000 – 00:00:06.000", ToolTip.GetTip(scopeValue));
                Assert.Equal(libraryName, ToolTip.GetTip(library));
                Assert.Equal(libraryName, AutomationProperties.GetName(library));
                Assert.Equal("OPEN_VOICE_LIBRARY", libraryIcon.IconKey);
                Assert.Equal(width == 320 ? string.Empty : libraryName, libraryIcon.Text);
                if (width == 320)
                {
                    Assert.Equal(32, libraryBounds.Width, 1);
                }
                else
                {
                    Assert.True(libraryBounds.Width > 32);
                }

                tabs.SelectedIndex = 1;
                var timing = UiTestActions.Find<SpeechAnalysisRunButton>(window, "AnalyzeButton");
                var timingDuration = UiTestActions.Find<TextBlock>(window, "TimingScopeDuration");
                var timingBounds = BoundsInWindow(timing);
                Assert.Equal(analyzeBounds.Top, timingBounds.Top, 1);
                Assert.Equal(analyzeBounds.Right, timingBounds.Right, 1);
                Assert.Equal(analyzeBounds.Height, timingBounds.Height, 1);
                Assert.Equal(analyzeBounds.Width, timingBounds.Width, 1);
                Assert.True(BoundsInWindow(timingDuration).Right <= timingBounds.Left);
                Assert.Equal("00:00:20.000", ToolTip.GetTip(timingDuration));
            }
        }
        finally
        {
            window.Close();
        }

        Rect BoundsInWindow(Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);
    }

    [AvaloniaFact]
    public async Task MissingSpeakerModelsShowOneErrorInTheFloatingPanelAfterClickingAnalyze()
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        Localization.SetLanguage("zh-CN");
        await context.Session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        var window = await OpenSpeakersAsync(context);
        try
        {
            Assert.Empty(window.OwnedWindows);
            UiTestActions.Click(window, "SpeakerAnalyze");
            var review = context.ViewModel.Timeline.SpeakerReview;
            var analysis = Assert.IsAssignableFrom<Task>(review.AnalyzeCommand.ExecutionTask);
            var error = await UiTestActions.WaitForMessageBoxAsync(window, analysis);
            Assert.Equal(Localization.Get("Layout.speechAnalysis"), error.Title);
            var detail = UiTestActions.Find<SelectableTextBlock>(error, "MessageBoxDetail").Text;
            var store = new SpeakerModelStore(context.Session.PreferencesStore.DirectoryPath);
            var missing = new[] { SpeakerModelCatalog.Nemotron, SpeakerModelCatalog.Sond }
                .FirstOrDefault(package => !store.IsInstalled(package));
            var message = missing is null ? Localization.Get("SpeechAnalysis.JointNeedsCam")
                : Localization.Format(missing == SpeakerModelCatalog.Nemotron
                    ? "SpeechAnalysis.NemotronMissing" : "SpeechAnalysis.SondMissing",
                    string.Join(", ", missing.Files.Where(file =>
                    {
                        var path = Path.Combine(store.ApplicationModelsDirectory, missing.Id, file.Name);
                        return !File.Exists(path) || new FileInfo(path).Length != file.Length;
                    }).Select(file => file.Name)));
            Assert.Contains(message, detail);
            Assert.Contains(missing is null ? "CAM++" : "设置 → 语音分析", detail);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == message);
            UiTestActions.Click(error, "MessageBoxOkButton");
            await analysis.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Empty(window.OwnedWindows);
            Assert.False(review.IsRunning);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpeakerAnalysisKeepsRosterAcrossTabsAndCanCancelTheSelectedRange(bool clear)
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        await context.Session.ApplicationContext.Initialization;
        var review = context.ViewModel.Timeline.SpeakerReview;
        var window = await OpenSpeakersAsync(context);
        var analyze = UiTestActions.Find<Button>(window, "SpeakerAnalyze");
        Assert.False(analyze.IsEffectivelyEnabled);
        var path = Path.Combine(context.Session.PreferencesStore.DirectoryPath, "voice-ui.wav");
        SpeakerWaveFile.Write(path, new float[3 * SpeakerWaveFile.SAMPLE_RATE]);
        var person = new ProjectSpeaker { Name = "角色 A" };
        var application = context.Session.ApplicationContext;
        await application.RunEffectLibraryOperationAsync(() => application.EffectLibrary.RegisterVoiceSampleAsync(
            person, path, cancellationToken: TestContext.Current.CancellationToken), reportError: false);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(review.Roster, item => item.Id == person.Id).Selected = true;
        var tabs = UiTestActions.Find<TabControl>(window, "SpeechAnalysisTabs");
        tabs.SelectedIndex = 1;
        tabs.SelectedIndex = 0;
        Assert.Null(review.Filter?.Id);
        Assert.False(analyze.IsEffectivelyEnabled);
        await context.OpenMediaAsync();
        context.ViewModel.Timeline.PlaybackRange = new(new(2), new(6));
        Dispatcher.UIThread.RunJobs();
        Assert.True(Assert.Single(review.Roster, item => item.Id == person.Id).Selected);
        Assert.Null(review.Filter?.Id);
        Assert.True(context.Session.CanAnalyzeSpeakers, context.DescribeTaskState());
        Assert.True(review.AnalyzeCommand.CanExecute(null));
        Assert.True(analyze.IsEffectivelyEnabled);
        Assert.Equal("00:00:02.000 – 00:00:06.000", review.ScopeText);
        var tasks = context.Session.ApplicationContext.Tasks;
        tasks.MaximumConcurrentTasks = 1;
        var gate = new TaskCenterTestTask("Hold speaker analysis");
        var pending = tasks.Submit(gate);
        try
        {
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            UiTestActions.Click(window, "SpeakerAnalyze");
            var analysis = Assert.IsAssignableFrom<Task>(review.AnalyzeCommand.ExecutionTask);
            Assert.True(review.IsRunning);
            Assert.True(review.CancelCommand.CanExecute(null));
            Assert.Same(review.CancelCommand, analyze.Command);
            Assert.True(analyze.IsEffectivelyEnabled);
            UiTestActions.Click(window, clear ? "SpeakerClear" : "SpeakerAnalyze");
            Assert.False(review.CancelCommand.CanExecute(null));
            gate.Finish.TrySetResult();
            gate.Cleanup.TrySetResult();
            await analysis.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.False(review.IsRunning);
            Assert.Null(context.Session.LastError);
            Assert.Null(context.Session.SpeakerPreview);
        }
        finally
        {
            gate.Finish.TrySetResult();
            gate.Cleanup.TrySetResult();
            await pending.Completion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
    }

    [AvaloniaFact]
    public async Task PreviewTimingEditsAreUndoableBeforeGenerationAndCorrectionMovesTheSavedClip()
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        var session = context.Session;
        await session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        var window = await OpenSpeakersAsync(context);
        var first = new ProjectSpeaker { Name = "First" };
        var other = new ProjectSpeaker { Name = "Other" };
        var line = new SpeakerTurnPreview(Guid.NewGuid(), first.Id, new(1), new(4), "", false, null, true, 0);
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(10), [first, other], [line]);
        InstallSpeakerPreview(session, preview);
        var review = context.ViewModel.Timeline.SpeakerReview;
        review.Refresh();
        review.SelectTurn(line.Id);
        var original = session.DocumentSnapshot;
        var start = UiTestActions.Find<TextBox>(window, "SpeakerPreviewStart");
        start.Text = "00:00:05.000";
        review.SavePreviewCommand.Execute(null);
        Assert.NotNull(review.PreviewError);
        Assert.Same(preview, session.SpeakerPreview);
        start.Text = "00:00:01.250";
        review.DraftText = "test";
        review.SavePreviewCommand.Execute(null);
        Assert.Null(review.PreviewError);
        var edited = Assert.Single(session.GetSpeakerPreview().Turns);
        Assert.Equal(new MediaTime(5, 4), edited.Start);
        Assert.False(edited.HasTargetAudio);
        Assert.True(edited.TimingEdited);
        review.SplitPreview(new(2));
        Assert.Equal(2, session.GetSpeakerPreview().Turns.Count);
        review.UndoPreviewCommand.Execute(null);
        Assert.Equal(edited, Assert.Single(session.GetSpeakerPreview().Turns));
        review.RedoPreviewCommand.Execute(null);
        Assert.Equal(2, session.GetSpeakerPreview().Turns.Count);
        review.MergePreview();
        Assert.Single(session.GetSpeakerPreview().Turns);
        review.CopyPreview();
        review.PastePreview(new(6));
        Assert.Equal(2, session.GetSpeakerPreview().Turns.Count);
        review.DeletePreview();
        Assert.Equal(line.Id, Assert.Single(session.GetSpeakerPreview().Turns).Id);
        Assert.Same(original, session.DocumentSnapshot);
        review.SelectTurn(line.Id);
        await review.ApplyCommand.ExecuteAsync(null);
        var saved = session.DocumentSnapshot.Subtitles.Single(s => s.Id == line.Id);
        Assert.Equal(edited.Start, saved.Start);
        Assert.Equal("test\ntest", saved.Text);
        Assert.False(review.CanEditPreview);
        var before = session.DocumentSnapshot;
        review.Assignment = review.Assignments.Single(item => item.Id == other.Id);
        await review.AssignCommand.ExecuteAsync(null);
        Assert.Equal(other.Id, session.DocumentSnapshot.Subtitles.Single(s => s.Id == line.Id).SpeakerId);
        var track = session.ClipIndex.GetSubtitleTrackId(line.Id);
        Assert.Equal(other.Id, session.DocumentSnapshot.Tracks.Single(t => t.Id == track).SpeakerId);
        Assert.True(session.Editor.Undo());
        Assert.Same(before, session.DocumentSnapshot);
    }

    [AvaloniaFact]
    public async Task PreviewAndCreatedClipsRouteUndoAndRedoFromTheKeyboard()
    {
        await using var context = new MainWindowTestContext();
        var session = context.Session;
        await session.ApplicationContext.Initialization;
        await context.OpenMediaAsync();
        var vm = context.ViewModel.Timeline;
        vm.IsWaveformVisible = false;
        vm.IsSpectrumVisible = false;
        vm.IsSnapEnabled = false;
        vm.IsStepEnabled = false;
        vm.PixelsPerSecond = 60;
        vm.ViewStart = 0;
        var role = new ProjectSpeaker { Name = "Speaker" };
        var created = new SpeakerTurnPreview(Guid.NewGuid(), role.Id, new(1), new(3), "saved", false, null, false, 0);
        var pending = new SpeakerTurnPreview(Guid.NewGuid(), role.Id, new(4), new(6), "preview", false, null, false, 1);
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(10), [role], [created, pending]);
        InstallSpeakerPreview(session, preview);
        vm.SpeakerReview.Refresh();
        var original = session.DocumentSnapshot;
        await session.ApplySpeakerAnalysisAsync(preview.ResultId, [created.Id]);
        var generated = session.DocumentSnapshot;
        Assert.Equal(created.Id, Assert.Single(generated.Subtitles).Id);
        var timeline = UiTestActions.Find<SubtitleTimelineControl>(context.Window, "Timeline");
        void Flush()
        {
            Dispatcher.UIThread.RunJobs();
            context.Window.UpdateLayout();
        }
        Flush();
        Point WindowPoint(Point local) => timeline.TranslatePoint(local, context.Window)!.Value;
        Point PreviewAt(double time) => WindowPoint(new(timeline.HeaderWidth +
            (time - timeline.ViewStart) * timeline.PixelsPerSecond, timeline.RulerHeight + 12));
        void Drag(Point from, Point to)
        {
            context.Window.MouseMove(from);
            context.Window.MouseDown(from, MouseButton.Left);
            context.Window.MouseMove(to);
            context.Window.MouseUp(to, MouseButton.Left);
            Flush();
        }
        void History(bool redo = false)
        {
            var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            Assert.True(timeline.IsFocused);
            UiTestActions.Press(context.Window, Key.Z, redo ? command | RawInputModifiers.Shift : command);
            Flush();
        }
        Drag(PreviewAt(4), PreviewAt(4.5));
        Assert.Equal(new MediaTime(9, 2), session.GetSpeakerPreview().Turns.Single(t => t.Id == pending.Id).Start);
        Assert.Same(generated, session.DocumentSnapshot);
        History();
        Assert.Same(preview, session.SpeakerPreview);
        History();
        Assert.Same(original, session.DocumentSnapshot);
        History(redo: true);
        Assert.Same(generated, session.DocumentSnapshot);
        Assert.Same(preview, session.SpeakerPreview);
        History(redo: true);
        var edited = session.SpeakerPreview;
        Assert.NotSame(preview, edited);
        var layer = generated.Layers.Single(l => l.SubtitleId == created.Id);
        var clip = timeline.GetClipRectangle(layer.Id)!.Value;
        var handle = WindowPoint(new(clip.Right - 3, clip.Center.Y));
        Drag(handle, handle - new Vector(24, 0));
        var trimmed = session.DocumentSnapshot;
        Assert.True(Assert.Single(trimmed.Subtitles).End < created.End);
        History();
        Assert.Same(generated, session.DocumentSnapshot);
        Assert.Same(edited, session.SpeakerPreview);
        History(redo: true);
        Assert.Same(trimmed, session.DocumentSnapshot);
        Assert.Same(edited, session.SpeakerPreview);
    }

    [AvaloniaFact]
    public void PreviewResizeCursorAndBothGripsMatchTheVisibleEdges()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl { IsSnapEnabled = false, IsClassicTimingEnabled = true };
        var window = new Window { Width = 960, Height = 350, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            timeline.PixelsPerSecond = 100;
            var a = new TimelineSpeakerTurn(Guid.NewGuid(), new(1), new(2), false, true);
            var b = new TimelineSpeakerTurn(Guid.NewGuid(), new(2), new(3), false, true);
            TimelineSpeakerRow[] rows = [new(Guid.NewGuid(), "A", "#648ACB", [a, b])];
            var changes = new List<IReadOnlyDictionary<Guid, MediaTimeRange>>();
            timeline.SpeakerTimingRequested += changes.Add;
            timeline.SpeakerTurnSelected += (_, args) => timeline.SetSpeakerRows(rows, args.Id, true, args.SelectedIds.ToHashSet());
            timeline.SetSpeakerRows(rows, a.Id, true, new HashSet<Guid> { a.Id });
            Point At(double pixels) => new(timeline.HeaderWidth + pixels, timeline.RulerHeight + 12);
            void Drag(double from, double to)
            {
                window.MouseMove(At(from));
                window.MouseDown(At(from), MouseButton.Left);
                window.MouseMove(At(to));
                window.MouseUp(At(to), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            window.MouseMove(At(100));
            var resize = timeline.Cursor;
            Assert.NotNull(resize);
            window.MouseMove(At(150));
            Assert.NotSame(resize, timeline.Cursor);
            window.MouseMove(At(200));
            Assert.Same(resize, timeline.Cursor);
            Drag(97, 112);
            Assert.Equal(new MediaTimeRange(new(23, 20), a.End), Assert.Single(changes)[a.Id]);
            Drag(200, 180);
            Assert.Equal(new MediaTimeRange(a.Start, new(9, 5)), changes[1][a.Id]);
            Drag(303, 313);
            Assert.Equal(new MediaTimeRange(b.Start, new(31, 10)), changes[2][b.Id]);
            Drag(108, 118);
            Assert.Equal(new MediaTimeRange(new(11, 10), a.End), changes[3][a.Id]);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PreviewGesturesTrimMoveRollAndCancelWithoutEditingProjectClips()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl { IsSnapEnabled = false };
        var window = new Window { Width = 960, Height = 350, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            timeline.PixelsPerSecond = 100;
            var a = new TimelineSpeakerTurn(Guid.NewGuid(), new(1), new(3), false, true);
            var b = new TimelineSpeakerTurn(Guid.NewGuid(), new(3), new(4), false, true);
            TimelineSpeakerRow[] rows = [new(Guid.NewGuid(), "A", "#648ACB", [a, b])];
            var changes = new List<IReadOnlyDictionary<Guid, MediaTimeRange>>();
            timeline.SpeakerTimingRequested += changes.Add;
            timeline.SpeakerTurnSelected += (_, args) => timeline.SetSpeakerRows(rows, args.Id, true, args.SelectedIds.ToHashSet());
            timeline.SetSpeakerRows(rows, null, true);
            Point At(double time) => new(timeline.HeaderWidth + time * timeline.PixelsPerSecond, timeline.RulerHeight + 12);
            void Drag(double from, double to)
            {
                window.MouseDown(At(from), MouseButton.Left);
                window.MouseMove(At(to));
                window.MouseUp(At(to), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            Drag(1.01, 1.26);
            Assert.Equal(new MediaTimeRange(new(5, 4), new(3)), Assert.Single(changes)[a.Id]);
            Drag(2, 2.5);
            Assert.Equal(new MediaTimeRange(new(3, 2), new(7, 2)), changes[1][a.Id]);
            timeline.SetSpeakerRows(rows, a.Id, true, new HashSet<Guid> { a.Id, b.Id });
            Drag(3, 3.25);
            Assert.Equal(new MediaTime(13, 4), changes[2][a.Id].End);
            Assert.Equal(changes[2][a.Id].End, changes[2][b.Id].Start);
            Drag(2, 2.5);
            Assert.Equal(2, changes[3].Count);
            window.MouseDown(At(2), MouseButton.Left);
            window.MouseMove(At(2.5));
            timeline.SetSpeakerRows(rows, null, false);
            window.MouseUp(At(2.5), MouseButton.Left);
            Assert.Equal(4, changes.Count);
        }
        finally
        {
            window.Close();
        }
    }

    private static void InstallSpeakerPreview(WorkbenchSession session, SpeakerAnalysisPreview preview)
    {
        const BindingFlags INSTANCE_MEMBERS = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(WorkbenchSession).GetField("speakerSource", INSTANCE_MEMBERS)!
            .SetValue(session, session.CaptureMcpMediaSource());
        typeof(WorkbenchSession).GetProperty(nameof(WorkbenchSession.SpeakerPreview), INSTANCE_MEMBERS)!
            .SetValue(session, preview);
    }

    private static async Task<Window> OpenSpeakersAsync(MainWindowTestContext context)
    {
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.AUTO_TIMING);
        var window = Assert.Single(context.Window.Layouts.FloatingWindows);
        Dispatcher.UIThread.RunJobs();
        var tabs = UiTestActions.Find<TabControl>(window, "SpeechAnalysisTabs");
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.IsType<SpeakerReviewView>(tabs.SelectedContent);
        window.UpdateLayout();
        return window;
    }

    private static void Click(Window window, Point position)
    {
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}

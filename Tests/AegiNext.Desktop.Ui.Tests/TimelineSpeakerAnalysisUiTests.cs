using System.Reflection;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Panels.SpeechAnalysis;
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
        Assert.Equal(1, UiTestActions.Find<TabControl>(reopened, "SpeechAnalysisTabs").SelectedIndex);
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
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task SpeechAnalysisActionsStayAlignedAcrossTabsAndNarrowWidths(string language)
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
            var scope = UiTestActions.Find<Grid>(window, "SpeakerScope");
            var scopeValue = UiTestActions.Find<TextBlock>(window, "SpeakerScopeValue");
            var selector = UiTestActions.Find<ComboBox>(window, "SpeakerProfile");
            var filter = UiTestActions.Find<ComboBox>(window, "SpeakerFilter");
            var analyze = UiTestActions.Find<SpeechAnalysisRunButton>(window, "SpeakerAnalyze");
            var library = UiTestActions.Find<Button>(window, "SpeakerLibrary");
            var libraryIcon = Assert.IsType<IconText>(library.Content);
            var libraryName = Localization.Get("Workbench.SpeakerLibrary");
            foreach (var width in new[] { 680, 320, 960 })
            {
                tabs.SelectedIndex = 1;
                window.Width = width;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var analyzeBounds = BoundsInWindow(analyze);
                var libraryBounds = BoundsInWindow(library);
                var scopeBounds = BoundsInWindow(scope);
                var selectorBounds = BoundsInWindow(selector);
                var filterBounds = BoundsInWindow(filter);
                Assert.Equal(analyzeBounds.Top, libraryBounds.Top, 1);
                Assert.Equal(analyzeBounds.Center.Y, scopeBounds.Center.Y, 1);
                Assert.Equal(32, analyzeBounds.Height, 1);
                Assert.Equal(analyzeBounds.Height, libraryBounds.Height, 1);
                Assert.True(libraryBounds.Left >= scopeBounds.Right);
                Assert.InRange(analyzeBounds.Left, libraryBounds.Right, window.ClientSize.Width - analyzeBounds.Width);
                Assert.True(selectorBounds.Top >= analyzeBounds.Bottom);
                Assert.True(filterBounds.Top >= selectorBounds.Bottom);
                Assert.Equal(selectorBounds.Left, filterBounds.Left, 1);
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

                tabs.SelectedIndex = 0;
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
            Assert.Contains(Localization.Get("Speaker.InstallModels"), detail);
            Assert.Contains("设置 → 语音分析", detail);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), item =>
                item.Text == Localization.Get("Speaker.InstallModels"));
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
    public async Task ExplicitExtractionRequiresRegisteredVoiceAndAudioAndCanCancelTheSelectedRange(bool clear)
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
        var selector = UiTestActions.Find<ComboBox>(window, "SpeakerProfile");
        selector.SelectedItem = review.Profiles.Single(item => item.Id == person.Id);
        var tabs = UiTestActions.Find<TabControl>(window, "SpeechAnalysisTabs");
        tabs.SelectedIndex = 0;
        tabs.SelectedIndex = 1;
        Assert.Equal(person.Id, review.Profile?.Id);
        Assert.False(analyze.IsEffectivelyEnabled);
        await context.OpenMediaAsync();
        context.ViewModel.Timeline.PlaybackRange = new(new(2), new(6));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(person.Id, review.Profile?.Id);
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
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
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

using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Panels.Timeline;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelineAudioTrackHeightUiTests
{
    [AvaloniaFact]
    public void ModifierWheelChangesOnlyTheHitTrackAndKeepsBodyZoom()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl { ShowAudioOnSeparateTracks = true };
        var window = new Window { Width = 600, Height = 400, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            var zoom = timeline.PixelsPerSecond;
            var waveform = timeline.GetAudioTrackHeaderRectangle(TimelineAudioTrack.WAVEFORM)!.Value;
            window.MouseWheel(waveform.Center, new(0, 0.5), RawInputModifiers.Control);
            Assert.Equal(46, Height(timeline, TimelineAudioTrack.WAVEFORM));
            Assert.Equal(68, Height(timeline, TimelineAudioTrack.SPECTROGRAM));

            var spectrum = timeline.GetAudioTrackHeaderRectangle(TimelineAudioTrack.SPECTROGRAM)!.Value;
            window.MouseWheel(spectrum.Center, new(0, 500), RawInputModifiers.Meta);
            waveform = timeline.GetAudioTrackHeaderRectangle(TimelineAudioTrack.WAVEFORM)!.Value;
            window.MouseWheel(waveform.Center, new(0, -500), RawInputModifiers.Control);
            Assert.Equal(240, Height(timeline, TimelineAudioTrack.SPECTROGRAM));
            Assert.Equal(32, Height(timeline, TimelineAudioTrack.WAVEFORM));
            Assert.Equal(zoom, timeline.PixelsPerSecond);

            window.MouseWheel(new(timeline.HeaderWidth + 25, timeline.RulerHeight + 20), new(0, 1), RawInputModifiers.Meta);
            Assert.True(timeline.PixelsPerSecond > zoom);
            Assert.Equal(240, Height(timeline, TimelineAudioTrack.SPECTROGRAM));
            timeline.IsSpectrumVisible = false;
            Assert.Null(timeline.GetAudioTrackHeaderRectangle(TimelineAudioTrack.SPECTROGRAM));
            timeline.IsSpectrumVisible = true;
            Assert.Equal(240, Height(timeline, TimelineAudioTrack.SPECTROGRAM));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TouchGripPreviewsAndCommitsOnceWhileEscapeReverts()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl { ShowAudioOnSeparateTracks = true };
        var window = new Window { Width = 600, Height = 400, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            var changes = new List<double>();
            timeline.AudioTrackHeightChanged += (_, args) => changes.Add(args.Height);
            var grip = Grip(timeline, TimelineAudioTrack.WAVEFORM);
            var destination = grip + new Vector(15, 26);
            using (var touch = window.TouchBegin(grip))
            {
                window.TouchMove(touch, destination);
                Assert.Equal(70, Height(timeline, TimelineAudioTrack.WAVEFORM));
                Assert.Empty(changes);
                UiTestActions.Press(window, Key.Escape);
                Assert.Equal(44, Height(timeline, TimelineAudioTrack.WAVEFORM));
                window.TouchEnd(touch, destination);
                Assert.Empty(changes);
            }

            using (var touch = window.TouchBegin(grip))
            {
                window.TouchMove(touch, destination);
                Assert.Equal(70, Height(timeline, TimelineAudioTrack.WAVEFORM));
                Assert.Empty(changes);
                window.TouchEnd(touch, destination);
                Assert.Equal(70, Assert.Single(changes));
            }
            Assert.Equal(68, Height(timeline, TimelineAudioTrack.SPECTROGRAM));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SettingsAndOtherWindowsShareTheCommittedHeight()
    {
        await using var context = new MainWindowTestContext();
        var application = context.Session.ApplicationContext;
        await application.Initialization;
        application.UpdatePreferences(preferences => preferences with
        {
            AudioAnalysis = preferences.AudioAnalysis with { ShowAudioOnSeparateTracks = true }
        });
        var timeline = UiTestActions.Find<SubtitleTimelineControl>(context.Window, "Timeline");
        await using var secondSession = new WorkbenchSession(new StartupTestDialogService(), applicationContext: application);
        using var panel = new TimelinePanelView(secondSession.ViewModel.Timeline, secondSession);
        var peer = new Window { Width = 600, Height = 400, Content = panel };
        try
        {
            peer.Show();
            var secondTimeline = UiTestActions.Find<SubtitleTimelineControl>(peer, "Timeline");
            var wavePoint = timeline.GetAudioTrackHeaderRectangle(TimelineAudioTrack.WAVEFORM)!.Value.Center;
            context.Window.MouseWheel(timeline.TranslatePoint(wavePoint, context.Window)!.Value, new(0, 3), RawInputModifiers.Control);
            Assert.Equal(56, Height(timeline, TimelineAudioTrack.WAVEFORM));
            Assert.Equal(56, Height(secondTimeline, TimelineAudioTrack.WAVEFORM));

            context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
            var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
            try
            {
                settings.SelectPage(SettingsPage.AUDIO_ANALYSIS);
                var waveInput = UiTestActions.Find<NumericDraftInput>(settings, "WaveformTrackHeightInput");
                Assert.Equal("56", waveInput.RawText);
                var spectrumInput = UiTestActions.Find<NumericDraftInput>(settings, "SpectrogramTrackHeightInput");
                Assert.True(spectrumInput.FocusInput());
                settings.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Single(spectrumInput.GetVisualDescendants().OfType<TextBox>()).SelectAll();
                settings.KeyTextInput("102");
                UiTestActions.Press(settings, Key.Enter);
                Assert.Equal(102, Height(timeline, TimelineAudioTrack.SPECTROGRAM));
                Assert.Equal(102, Height(secondTimeline, TimelineAudioTrack.SPECTROGRAM));
                Assert.Equal(56, application.AudioTrackHeights.Current.Waveform);
            }
            finally
            {
                settings.Close();
            }
        }
        finally
        {
            peer.Close();
        }
    }

    private static double Height(SubtitleTimelineControl timeline, TimelineAudioTrack track) =>
        timeline.GetAudioTrackHeaderRectangle(track)!.Value.Height;

    private static Point Grip(SubtitleTimelineControl timeline, TimelineAudioTrack track)
    {
        var rectangle = timeline.GetAudioTrackHeaderRectangle(track)!.Value;
        return new(rectangle.Center.X, rectangle.Bottom - 4);
    }
}

using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Workspace;
using AegiNext.Media.Playback;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class PreviewTransportUiTests
{
    [AvaloniaFact]
    public async Task FrameButtonsPauseAndVisitAdjacentSourceFramesInClickOrder()
    {
        var start = new MediaTime(3);
        await using var context = new MainWindowTestContext(
            videoSourceFactory: () => new(1, 3000, 3033, 3117, 3134, 3200), mediaStart: start);
        Assert.False(UiTestActions.Find<Button>(context.Window, "PreviousFrameButton").IsEffectivelyEnabled);
        Assert.False(UiTestActions.Find<Button>(context.Window, "NextFrameButton").IsEffectivelyEnabled);
        await context.OpenMediaAsync();
        await context.Session.WaitForProjectIdleAsync();
        var previous = UiTestActions.Find<Button>(context.Window, "PreviousFrameButton");
        var next = UiTestActions.Find<Button>(context.Window, "NextFrameButton");
        await DrainAsync(() => previous.IsAttachedToVisualTree() && next.IsAttachedToVisualTree() &&
            previous.IsEffectivelyEnabled && next.IsEffectivelyEnabled);
        Assert.Same(context.ViewModel.GetCommand(WorkbenchCommand.PREVIOUS_FRAME), previous.Command);
        Assert.Same(context.ViewModel.GetCommand(WorkbenchCommand.NEXT_FRAME), next.Command);

        await ClickAndCheckAsync(previous, 0);
        await context.Session.SeekProjectTimeAsync(new(70, 1000));
        UiTestActions.Click(context.Window, "PlayButton");
        await DrainAsync(() => context.ViewModel.Preview.IsPlaying);
        await ClickAndCheckAsync(next, 117);
        await ClickAndCheckAsync(previous, 33);

        UiTestActions.Click(context.Window, next);
        UiTestActions.Click(context.Window, next);
        await ClickAndCheckAsync(next, 200);
        await ClickAndCheckAsync(next, 200);
        await ClickAndCheckAsync(previous, 134);

        async Task ClickAndCheckAsync(Button button, long expectedMilliseconds)
        {
            UiTestActions.Click(context.Window, button);
            var execution = Assert.IsAssignableFrom<IAsyncRelayCommand>(button.Command).ExecutionTask;
            Assert.NotNull(execution);
            await execution;
            var relative = new MediaTime(expectedMilliseconds, 1000);
            var absolute = start + relative;
            await DrainAsync(() => context.Controller.Snapshot.PresentedFrameTime == absolute);
            Assert.Equal(VideoPlaybackState.PAUSED, context.Controller.Snapshot.State);
            Assert.Equal(absolute, context.Controller.Snapshot.Position);
            Assert.Equal(relative, context.ViewModel.Timeline.Position);
            Assert.Null(context.Session.LastError);
        }
    }

    [AvaloniaFact]
    public async Task ArrowKeysStepByOneFrameAndOuterButtonsSeekFiveSeconds()
    {
        await using var context = new MainWindowTestContext(
            videoSourceFactory: () => new(1, 0, 33, 117, 5000, 5033, 5117, 20000));
        await context.OpenMediaAsync();
        Assert.True(UiTestActions.Find<Button>(context.Window, "PlayButton").Focus());

        UiTestActions.Press(context.Window, Key.Right);
        await CheckPositionAsync(new(33, 1000));
        UiTestActions.Click(context.Window, "SeekForwardButton");
        await CheckPositionAsync(new(5033, 1000));
        UiTestActions.Press(context.Window, Key.Left);
        await CheckPositionAsync(new(5));
        UiTestActions.Click(context.Window, "SeekBackwardButton");
        await CheckPositionAsync(MediaTime.Zero);

        async Task CheckPositionAsync(MediaTime expected)
        {
            await DrainAsync(() => context.Controller.Snapshot.PresentedFrameTime == expected &&
                context.ViewModel.Timeline.Position == expected);
            Assert.Equal(expected, context.Controller.Snapshot.Position);
            Assert.Null(context.Session.LastError);
        }
    }

    [AvaloniaFact]
    public async Task ActualPlaybackAndMuteButtonsAreSquareAndRetainVolume()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var play = UiTestActions.Find<Button>(context.Window, "PlayButton");
        Assert.Equal(32, play.Bounds.Width);
        Assert.Equal(32, play.Bounds.Height);
        Assert.IsType<MaterialIcon>(play.Content);
        Assert.Equal(context.ViewModel.Preview.PlayLabel, AutomationProperties.GetName(play));
        var initialPlayKind = Assert.IsType<MaterialIcon>(play.Content).Kind;
        UiTestActions.Click(context.Window, "PlayButton");
        await DrainAsync(() => context.ViewModel.Preview.IsPlaying);
        Assert.NotEqual(initialPlayKind, Assert.IsType<MaterialIcon>(play.Content).Kind);
        Assert.Equal(context.ViewModel.Preview.PlayLabel, AutomationProperties.GetName(play));
        UiTestActions.Click(context.Window, "PlayButton");
        await DrainAsync(() => !context.ViewModel.Preview.IsPlaying);
        Assert.Equal(initialPlayKind, Assert.IsType<MaterialIcon>(play.Content).Kind);
        var volume = UiTestActions.Find<Slider>(context.Window, "VolumeSlider");
        volume.Value = 0.37;
        var mute = UiTestActions.Find<ToolbarToggleButton>(context.Window, "MuteButton");
        Assert.Equal(32, mute.Bounds.Width);
        Assert.Equal(32, mute.Bounds.Height);
        var volumeIcon = Assert.IsType<MaterialIcon>(mute.Content);
        var presenter = mute.GetVisualDescendants().OfType<ContentPresenter>().Single(item => item.Name == "PART_ContentPresenter");
        void AssertMuteAppearance()
        {
            Assert.Equal(new Thickness(0), presenter.BorderThickness);
            Assert.Equal(0, Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color.A);
        }
        AssertMuteAppearance();
        var soundKind = volumeIcon.Kind;
        volume.Value = 0;
        Assert.Equal(MaterialIconKind.VolumeOff, volumeIcon.Kind);
        Assert.False(context.ViewModel.Preview.IsMuted);
        volume.Value = 0.37;
        Assert.Equal(soundKind, volumeIcon.Kind);
        var muteCenter = mute.TranslatePoint(new Rect(mute.Bounds.Size).Center, context.Window)!.Value;
        context.Window.MouseMove(muteCenter);
        AssertMuteAppearance();
        context.Window.MouseDown(muteCenter, MouseButton.Left);
        AssertMuteAppearance();
        context.Window.MouseUp(muteCenter, MouseButton.Left);
        AssertMuteAppearance();
        Assert.True(context.ViewModel.Preview.IsMuted);
        Assert.True(mute.IsChecked);
        Assert.Equal(MaterialIconKind.VolumeOff, volumeIcon.Kind);
        volume.Value = 0;
        volume.Value = 0.37;
        Assert.Equal(MaterialIconKind.VolumeOff, volumeIcon.Kind);
        Assert.Equal(0.37, context.ViewModel.Preview.Volume, 6);
        UiTestActions.Press(context.Window, Key.Space);
        await DrainAsync(() => context.ViewModel.Preview.IsPlaying);
        Assert.True(context.ViewModel.Preview.IsMuted);
        UiTestActions.Press(context.Window, Key.Space);
        await DrainAsync(() => !context.ViewModel.Preview.IsPlaying);
        UiTestActions.Click(context.Window, "MuteButton");
        Assert.False(context.ViewModel.Preview.IsMuted);
        Assert.Equal(soundKind, Assert.IsType<MaterialIcon>(mute.Content).Kind);
        Assert.Equal(0.37, context.ViewModel.Preview.Volume, 6);
    }

    [AvaloniaFact]
    public async Task LoopToggleUsesTheSameTransparentAppearanceAsMute()
    {
        await using var context = new MainWindowTestContext();
        var mute = UiTestActions.Find<ToolbarToggleButton>(context.Window, "MuteButton");
        var loop = UiTestActions.Find<ToolbarToggleButton>(context.Window, "LoopPlaybackButton");
        var muteIcon = Assert.IsType<MaterialIcon>(mute.Content);
        var loopIcon = Assert.IsType<MaterialIcon>(loop.Content);
        Assert.Equal(muteIcon.Width, loopIcon.Width);
        var presenter = loop.GetVisualDescendants().OfType<ContentPresenter>()
            .Single(item => item.Name == "PART_ContentPresenter");
        void AssertTransparent()
        {
            Assert.Equal(new Thickness(0), presenter.BorderThickness);
            Assert.Equal(0, Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color.A);
        }

        Assert.False(loop.IsChecked);
        Assert.Equal(MaterialIconKind.RepeatOff, loopIcon.Kind);
        AssertTransparent();
        var center = loop.TranslatePoint(new Rect(loop.Bounds.Size).Center, context.Window)!.Value;
        context.Window.MouseMove(center);
        AssertTransparent();
        context.Window.MouseDown(center, MouseButton.Left);
        AssertTransparent();
        context.Window.MouseUp(center, MouseButton.Left);
        Assert.True(context.ViewModel.Preview.IsLoopPlaybackEnabled);
        Assert.True(loop.IsChecked);
        Assert.Equal(MaterialIconKind.Repeat, loopIcon.Kind);
        AssertTransparent();
        UiTestActions.Click(context.Window, "LoopPlaybackButton");
        Assert.False(loop.IsChecked);
        Assert.Equal(MaterialIconKind.RepeatOff, loopIcon.Kind);
    }

    [AvaloniaFact]
    public async Task ClickingVolumeTrackEndsAlignsTheThumbCenterWithZeroAndFullVolume()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var volume = UiTestActions.Find<Slider>(context.Window, "VolumeSlider");
        volume.Value = 0.5;
        context.Window.UpdateLayout();
        var track = volume.GetVisualDescendants().OfType<Track>().Single();
        var filled = track.DecreaseButton!.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "TrackBackground");
        var empty = track.IncreaseButton!.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "TrackBackground");
        var thumb = track.Thumb!;
        var start = filled.TranslatePoint(new(0, filled.Bounds.Height / 2), context.Window)!.Value;
        var end = empty.TranslatePoint(new(empty.Bounds.Width, empty.Bounds.Height / 2), context.Window)!.Value;
        Assert.True(end.X > start.X);

        context.Window.MouseDown(start, MouseButton.Left);
        context.Window.MouseUp(start, MouseButton.Left);
        context.Window.UpdateLayout();
        Assert.Equal(0, context.ViewModel.Preview.Volume);
        Assert.Equal(0, filled.Bounds.Width);
        Assert.Equal(start.X, thumb.TranslatePoint(new Rect(thumb.Bounds.Size).Center, context.Window)!.Value.X, 5);

        context.Window.MouseDown(end, MouseButton.Left);
        context.Window.MouseUp(end, MouseButton.Left);
        context.Window.UpdateLayout();
        Assert.Equal(1, context.ViewModel.Preview.Volume);
        Assert.Equal(0, empty.Bounds.Width);
        Assert.Equal(end.X, thumb.TranslatePoint(new Rect(thumb.Bounds.Size).Center, context.Window)!.Value.X, 5);
    }

    [AvaloniaTheory]
    [InlineData(260, true, "00:00")]
    [InlineData(360, true, "00:00")]
    [InlineData(460, true, "00:00:00.000")]
    [InlineData(720, false, "00:00:00.000")]
    public async Task TransportIsCenteredCompactAndVolumeFollowsMuteInNarrowAndWideHosts(double width, bool dark, string expectedTime)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        context.Session.UpdatePreferences(context.Session.Preferences with { Theme = dark ? WorkbenchTheme.DARK : WorkbenchTheme.LIGHT });
        context.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        context.Window.UpdateLayout();
        context.Window.Layouts.Float(WorkbenchPanelIds.PREVIEW);
        Dispatcher.UIThread.RunJobs();
        var floating = Assert.Single(context.Window.Layouts.FloatingWindows);
        floating.Width = width;
        floating.Height = 450;
        try
        {
            floating.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            floating.UpdateLayout();
            var panel = context.Window.Panels[WorkbenchPanelIds.PREVIEW];
            Assert.Null(panel.FindControl<TextBlock>("FileTitle"));
            var surface = panel.FindControl<Grid>("VideoSurface")!;
            var badge = panel.FindControl<Border>("ModeBadge")!;
            Assert.Equal(context.ViewModel.Preview.FileTitle, ToolTip.GetTip(surface));
            var options = panel.FindControl<Grid>("PreviewOptions")!;
            Assert.Same(options, badge.Parent);
            Assert.Equal(HorizontalAlignment.Right, options.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Top, options.VerticalAlignment);
            var quality = panel.FindControl<ComboBox>("QualityCombo")!;
            Assert.Equal(quality.Bounds.Height, badge.Bounds.Height);
            Assert.Equal(32, badge.Bounds.Height);
            Assert.Equal(quality.TranslatePoint(default, surface)!.Value.Y, badge.TranslatePoint(default, surface)!.Value.Y);
            Assert.False(badge.IsHitTestVisible);
            var badgeOrigin = badge.TranslatePoint(default, surface)!.Value;
            Assert.InRange(surface.Bounds.Width - badgeOrigin.X - badge.Bounds.Width, 7, 9);
            Assert.InRange(badgeOrigin.Y, 7, 9);
            Assert.Equal("SDR", panel.FindControl<TextBlock>("ModeLabel")!.Text);
            var row = panel.FindControl<Grid>("TransportRow")!;
            var time = panel.FindControl<TextBlock>("TimeLabel")!;
            Assert.Equal(expectedTime, time.Text);
            Assert.Equal("00:00:00.000 / 00:00:20.000", ToolTip.GetTip(time));
            var mute = panel.FindControl<ToggleButton>("MuteButton")!;
            var volume = panel.FindControl<Slider>("VolumeSlider")!;
            var position = panel.FindControl<Slider>("PositionSlider")!;
            var remaining = panel.FindControl<TextBlock>("RemainingTimeLabel")!;
            var backward = panel.FindControl<Button>("SeekBackwardButton")!;
            var forward = panel.FindControl<Button>("SeekForwardButton")!;
            var play = panel.FindControl<Button>("PlayButton")!;
            var loop = panel.FindControl<ToggleButton>("LoopPlaybackButton")!;
            var previousFrame = panel.FindControl<Button>("PreviousFrameButton")!;
            var nextFrame = panel.FindControl<Button>("NextFrameButton")!;
            Rect BoundsInRow(Control control) => new(control.TranslatePoint(default, row)!.Value,
                control.TranslatePoint(new(control.Bounds.Width, control.Bounds.Height), row)!.Value);

            var playBounds = BoundsInRow(play);
            Assert.InRange(BoundsInRow(mute).Left, -1, 1);
            Assert.Equal(4, BoundsInRow(volume).Left - BoundsInRow(mute).Right, 5);
            Assert.True(volume.Bounds.Width >= 44);
            Assert.InRange(playBounds.Center.X, row.Bounds.Width / 2 - 1, row.Bounds.Width / 2 + 1);
            Assert.True(BoundsInRow(backward).Right <= playBounds.Left);
            Assert.True(BoundsInRow(forward).Left >= playBounds.Right);
            Assert.True(BoundsInRow(loop).Right <= BoundsInRow(previousFrame).Left);
            Assert.Equal(BoundsInRow(loop).Center.Y, BoundsInRow(previousFrame).Center.Y);
            Assert.True(BoundsInRow(previousFrame).Right <= BoundsInRow(nextFrame).Left);
            Assert.InRange(BoundsInRow(nextFrame).Right, row.Bounds.Width - 1, row.Bounds.Width + 1);
            Assert.Equal(BoundsInRow(mute).Center.Y, BoundsInRow(previousFrame).Center.Y);
            if (width == 260)
            {
                Assert.True(playBounds.Top >= BoundsInRow(mute).Bottom);
                Assert.True(BoundsInRow(volume).Right <= BoundsInRow(previousFrame).Left);
            }
            else
            {
                Assert.Equal(BoundsInRow(mute).Center.Y, playBounds.Center.Y);
                Assert.True(BoundsInRow(volume).Right <= BoundsInRow(backward).Left);
                Assert.True(BoundsInRow(forward).Right <= BoundsInRow(previousFrame).Left);
            }
            var progressBounds = BoundsInRow(position);
            Assert.True(progressBounds.Top >= playBounds.Bottom);
            Assert.True(BoundsInRow(time).Right <= progressBounds.Left);
            Assert.True(BoundsInRow(remaining).Left >= progressBounds.Right);
            Assert.Equal(progressBounds.Center.Y, BoundsInRow(time).Center.Y);
            Assert.Equal(progressBounds.Center.Y, BoundsInRow(remaining).Center.Y);
            Assert.Equal("-00:20", remaining.Text);
            Assert.Equal(24, position.Bounds.Height);
            foreach (var slider in new[] { position, volume })
            {
                var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
                var thumbOrigin = thumb.TranslatePoint(default, slider)!.Value;
                Assert.Equal(20, thumb.Bounds.Height);
                Assert.Equal(20, thumb.Bounds.Width);
                Assert.InRange(thumbOrigin.Y, 0, slider.Bounds.Height - thumb.Bounds.Height);
                Assert.Equal(slider.Bounds.Height / 2, thumbOrigin.Y + thumb.Bounds.Height / 2, 5);
                var glyph = thumb.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "TransportThumbGlyph");
                Assert.Equal(slider == position ? new Size(4, 16) : new Size(16, 10), glyph.Bounds.Size);
            }
            await context.Session.SeekProjectTimeAsync(new(5));
            await DrainAsync(() => remaining.Text == "-00:15");
            Assert.Equal(width <= 360 ? "00:05" : "00:00:05.000", time.Text);
            floating.UpdateLayout();
            var track = position.GetVisualDescendants().OfType<Track>().Single();
            var marker = BoundsInRow(track.Thumb!).Center.X;
            var played = track.DecreaseButton!.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "TrackBackground");
            var unplayed = track.IncreaseButton!.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "TrackBackground");
            Assert.InRange(BoundsInRow(played).Right, marker - 1, marker + 1);
            Assert.InRange(BoundsInRow(unplayed).Left, marker - 1, marker + 1);
            UiTestActions.Click(floating, mute);
            Capture(floating, $"preview-transport-{width}.png");
            if (width == 260)
            {
                floating.Width = 720;
                floating.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                floating.UpdateLayout();
                Assert.Equal(32, row.Bounds.Height);
                Assert.InRange(BoundsInRow(mute).Center.Y, BoundsInRow(play).Center.Y - 0.5, BoundsInRow(play).Center.Y + 0.5);
                Assert.Equal("00:00:05.000", time.Text);
            }
            context.ViewModel.Preview.Time = new(new(5), new(7200));
            floating.UpdateLayout();
            var stableProgress = BoundsInRow(position);
            foreach (var milliseconds in new[] { 111, 888, 59_999, 60_000, 3_599_999, 3_600_000 })
            {
                context.ViewModel.Preview.Time = new(new(milliseconds, 1000), new(7200));
                floating.UpdateLayout();
                Assert.Equal(stableProgress, BoundsInRow(position));
            }
        }
        finally
        {
            floating.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RegisteredUnsavedDialogFitsItsContentsAndPreservesTheChosenResult(int expected)
    {
        await using var context = new MainWindowTestContext();
        var service = new WindowWorkbenchDialogService(context.Window, registerWindow: context.WindowRegistry.RegisterAuxiliary);
        var answer = service.ConfirmUnsavedAsync();
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            dialog.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.CanResize);
            Assert.InRange(dialog.ClientSize.Height, 100, 300);
            var save = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "MessageBoxOkButton");
            var bottom = save.TranslatePoint(new Point(0, save.Bounds.Height), dialog)!.Value.Y;
            Assert.InRange(bottom, 1, dialog.ClientSize.Height);
            Capture(dialog, "unsaved-dialog-auto-height.png");
            var name = expected switch { 0 => "MessageBoxCancelButton", 1 => "MessageBoxOkButton", _ => "MessageBoxThirdButton" };
            var button = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), dialog)!.Value;
            dialog.MouseDown(point, MouseButton.Left);
            dialog.MouseUp(point, MouseButton.Left);
            Assert.Equal(expected, await answer);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static async Task DrainAsync(Func<bool> complete)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!complete())
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(DateTime.UtcNow < deadline);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("AEGINEXT_UI_CAPTURE_DIRECTORY");
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }
        Directory.CreateDirectory(directory);
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
    }
}

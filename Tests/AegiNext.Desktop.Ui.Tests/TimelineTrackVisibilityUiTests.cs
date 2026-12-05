using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelineTrackVisibilityUiTests
{
    [AvaloniaFact]
    public async Task EyeTogglesOutputOfClickedTrackAndPreservesTimelineSelection()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var editor = context.Session.Editor;
        var current = editor.Snapshot.Tracks[0].Id;
        var other = editor.AddTrack("日本語");
        var first = editor.AddSubtitle(new(0), new(2), "中文", current);
        var second = editor.AddSubtitle(new(0), new(2), "日本語", other);
        context.Session.SelectCue(first);
        var timeline = UiTestActions.Find<SubtitleTimelineControl>(context.Window, "Timeline");
        context.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var eye = Assert.IsType<Rect>(timeline.GetTrackVisibilityToggleRectangle(other));
        var solo = Assert.IsType<Rect>(timeline.GetTrackSoloToggleRectangle(other));
        Assert.True(eye.Right < solo.Left);
        Assert.Equal(solo.Center.Y, eye.Center.Y);
        var point = timeline.TranslatePoint(eye.Center, context.Window)!.Value;
        context.Window.MouseMove(point);
        Assert.Equal(Localization.Get("Workbench.HideTrack"), ToolTip.GetTip(timeline));

        Click(context.Window, point);
        Assert.True(editor.Snapshot.Tracks.Single(track => track.Id == other).IsHidden);
        Assert.False(editor.Snapshot.Tracks.Single(track => track.Id == current).IsHidden);
        Assert.Equal(first, context.Session.SelectedCueId);
        Assert.NotNull(timeline.GetClipRectangle(second));
        Assert.Null(timeline.SoloTrackId);
        Assert.Equal(Localization.Get("Workbench.ShowTrack"), ToolTip.GetTip(timeline));

        Click(context.Window, point);
        Assert.False(editor.Snapshot.Tracks.Single(track => track.Id == other).IsHidden);
        Assert.True(editor.Undo());
        Dispatcher.UIThread.RunJobs();
        Assert.True(editor.Snapshot.Tracks.Single(track => track.Id == other).IsHidden);
        Assert.Equal(Localization.Get("Workbench.ShowTrack"), ToolTip.GetTip(timeline));
    }

    private static void Click(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}

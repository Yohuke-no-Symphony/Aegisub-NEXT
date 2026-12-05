using AegiNext.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelineHeaderWidthUiTests
{
    [AvaloniaFact]
    public async Task DragResizesTimeViewportLiveAndCommitsOnlyOnRelease()
    {
        await using var context = new MainWindowTestContext();
        var window = context.Window;
        window.Height = 1040;
        var timeline = UiTestActions.Find<SubtitleTimelineControl>(window, "Timeline");
        var original = timeline.HeaderWidth;
        var start = timeline.TranslatePoint(new(original - 2, timeline.RulerHeight + 12), window)!.Value;
        var end = start + new Vector(48, 0);
        var document = context.Session.DocumentSnapshot;
        var position = timeline.Position;
        var viewport = timeline.Viewport;
        var changes = 0;
        context.Session.ApplicationContext.PreferencesChanged += (_, _) => changes++;

        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end);
        Assert.Equal(original + 48, timeline.HeaderWidth, 6);
        Assert.Equal(viewport.Width - 48, context.ViewModel.Timeline.Viewport.Width, 6);
        Assert.Equal(viewport.PixelsPerSecond, timeline.PixelsPerSecond);
        Assert.Equal(original, context.Session.Preferences.TimelineHeaderWidth);
        Assert.Equal(0, changes);
        window.MouseUp(end, MouseButton.Left);
        Assert.Equal(original + 48, context.Session.Preferences.TimelineHeaderWidth, 6);
        Assert.Equal(1, changes);
        Assert.Same(document, context.Session.DocumentSnapshot);
        Assert.Equal(position, timeline.Position);
        Assert.False(context.Session.Editor.CanUndo);
    }

    [AvaloniaFact]
    public void EscapeAndNarrowLayoutPreservePreferredWidth()
    {
        using var timeline = new SubtitleTimelineControl { PreferredHeaderWidth = 260 };
        var window = new Window { Width = 640, Height = 200, Content = timeline };
        try
        {
            window.Show();
            window.UpdateLayout();
            var grip = new Point(timeline.HeaderWidth - 1, 60);
            var drag = grip - new Vector(60, 0);
            window.MouseDown(grip, MouseButton.Left);
            window.MouseMove(drag);
            Assert.Equal(200, timeline.HeaderWidth);
            UiTestActions.Press(window, Key.Escape);
            window.MouseUp(drag, MouseButton.Left);
            Assert.Equal(260, timeline.HeaderWidth);
            timeline.Width = 240;
            window.UpdateLayout();
            Assert.True(timeline.HeaderWidth < 260);
            Assert.Equal(timeline.Bounds.Width - timeline.HeaderWidth, timeline.Viewport.Width);
            Assert.Equal(260, timeline.PreferredHeaderWidth);
            timeline.Width = 500;
            window.UpdateLayout();
            Assert.Equal(260, timeline.HeaderWidth);
        }
        finally
        {
            window.Close();
        }
    }
}

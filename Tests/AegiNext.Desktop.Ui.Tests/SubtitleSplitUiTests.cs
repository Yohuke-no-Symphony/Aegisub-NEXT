using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class SubtitleSplitUiTests
{
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task ToolbarExplainsOutOfRangePlayheadWithoutEditingTheSubtitle(int seconds)
    {
        await using var context = new MainWindowTestContext();
        var line = await PrepareAsync(context, "甲乙");
        await context.Session.SeekProjectTimeAsync(new(seconds));
        Assert.Equal(new MediaTime(seconds), context.ViewModel.Timeline.Position);
        var document = context.Session.DocumentSnapshot;
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(context.Window.GetCommand(WorkbenchCommand.SPLIT_SUBTITLE));

        UiTestActions.Click(context.Window, "SplitCueButton");

        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            Assert.Equal(Localization.Get("Settings.SPLIT_SUBTITLE"), dialog.Title);
            Assert.Equal(Localization.Get("Workbench.SplitPlayhead"), UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxDetail").Text);
            UiTestActions.Click(dialog, "MessageBoxOkButton");
            await command.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(document, context.Session.DocumentSnapshot);
            Assert.Equal(line.Id, context.Session.SelectedCueId);
            Assert.False(context.Session.Editor.CanUndo);
            Assert.Null(context.Session.LastError);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("甲👩‍💻乙", true)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    public async Task SplitAtTimelinePlayheadKeepsTheFullTextInBothClips(string text, bool shortcut)
    {
        await using var context = new MainWindowTestContext();
        var line = await PrepareAsync(context, text);
        var cut = new MediaTime(17, 4);
        await SetTimelinePlayheadAsync(context, cut);
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(context.Window.GetCommand(WorkbenchCommand.SPLIT_SUBTITLE));
        if (shortcut)
        {
            var modifiers = RawInputModifiers.Shift | (OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
            UiTestActions.Press(context.Window, Key.D, modifiers);
        }
        else
        {
            UiTestActions.Click(context.Window, "SplitCueButton");
        }
        await command.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));

        var document = context.Session.DocumentSnapshot;
        var split = document.Subtitles;
        Assert.Equal(2, split.Length);
        Assert.Equal(line with { End = cut }, split[0]);
        Assert.Equal(line with { Id = split[1].Id, Start = cut }, split[1]);
        Assert.NotEqual(line.Id, split[1].Id);
        Assert.Equal(split.Select(clip => ((Guid?)clip.Id, clip.Start, clip.End)),
            document.Layers.Select(layer => (layer.SubtitleId, layer.Start, layer.End)));
        Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        Assert.True(context.Session.Editor.CanUndo);
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.UNDO);
        Assert.Equal(line, Assert.Single(context.Session.DocumentSnapshot.Subtitles));
        Assert.False(context.Session.Editor.CanUndo);
    }

    private static async Task<SubtitleLine> PrepareAsync(MainWindowTestContext context, string text)
    {
        await context.OpenMediaAsync();
        var line = new SubtitleLine { Text = text, Start = new(2), End = new(6) };
        context.Session.Editor.Reset(context.Session.DocumentSnapshot with
        {
            Subtitles = [line],
            Layers = [new() { Id = line.Id, Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
        });
        context.Session.SelectCue(line.Id);
        return line;
    }

    private static async Task SetTimelinePlayheadAsync(MainWindowTestContext context, MediaTime playhead)
    {
        var timeline = UiTestActions.Find<SubtitleTimelineControl>(context.Window, "Timeline");
        context.ViewModel.Timeline.IsSnapEnabled = false;
        context.ViewModel.Timeline.IsStepEnabled = false;
        timeline.PixelsPerSecond = 60;
        timeline.ViewStart = 0;
        context.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        context.Window.UpdateLayout();
        var seconds = (double)playhead.Numerator / playhead.Denominator;
        var ruler = new Point(timeline.HeaderWidth + (seconds - timeline.ViewStart) * timeline.PixelsPerSecond, timeline.RulerHeight / 2);
        var point = timeline.TranslatePoint(ruler, context.Window)!.Value;
        Assert.Same(timeline, context.Window.InputHitTest(point));
        context.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.Alt);
        context.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.Alt);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (context.ViewModel.Timeline.Position != playhead || context.Controller.Snapshot.Position != playhead)
        {
            Assert.True(DateTime.UtcNow < deadline,
                $"Expected {playhead}. Timeline: {context.ViewModel.Timeline.Position}, playback: {context.Controller.Snapshot.Position}.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}

using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelineTrimAltUiTests
{
    [AvaloniaTheory]
    [InlineData(false, Key.LeftAlt, false, false, false)]
    [InlineData(true, Key.RightAlt, false, false, false)]
    [InlineData(false, Key.RightAlt, true, false, false)]
    [InlineData(true, Key.LeftAlt, true, false, false)]
    [InlineData(false, Key.LeftAlt, false, true, false)]
    [InlineData(true, Key.RightAlt, false, true, false)]
    [InlineData(false, Key.RightAlt, true, true, false)]
    [InlineData(true, Key.LeftAlt, true, true, false)]
    [InlineData(false, Key.LeftAlt, false, false, true)]
    [InlineData(true, Key.RightAlt, false, false, true)]
    [InlineData(false, Key.RightAlt, true, false, true)]
    [InlineData(true, Key.LeftAlt, true, false, true)]
    public void AltUsedToBypassStepIsConsumedAfterTrimming(
        bool rightEdge, Key altKey, bool altBeforeDrag, bool altReleasedBeforeMouse, bool cancel)
    {
        var cue = new SubtitleLine { Start = new(1, 10), End = new(2, 5), Text = "Step" };
        var layer = new ProjectLayer
        {
            Id = cue.Id, Kind = LayerKind.SUBTITLE, SubtitleId = cue.Id, Start = cue.Start, End = cue.End
        };
        using var timeline = new SubtitleTimelineControl
        {
            PixelsPerSecond = 2000, IsSnapEnabled = false, IsStepEnabled = true
        };
        timeline.SetDocument(new() { Subtitles = [cue], Layers = [layer] }, cue.Id, layer);
        TimelineTimingEventArgs? committed = null;
        timeline.TimingChanged += (_, args) => committed = args;
        var menu = new Menu { ItemsSource = new[] { new MenuItem { Header = "_File" } } };
        var content = new DockPanel();
        DockPanel.SetDock(menu, Avalonia.Controls.Dock.Top);
        content.Children.Add(menu);
        content.Children.Add(timeline);
        var window = new Window { Width = 1100, Height = 280, Content = content };
        window.Show();
        window.UpdateLayout();
        try
        {
            timeline.Focus();
            timeline.ViewStart = 0.1;
            var clip = timeline.GetClipRectangle(layer.Id)!.Value;
            var origin = timeline.TranslatePoint(new(rightEdge ? clip.Right - 1 : clip.Left + 1, clip.Center.Y), window)!.Value;
            var destination = origin + new Vector(54, 0);
            if (altBeforeDrag)
            {
                window.KeyPress(altKey, RawInputModifiers.Alt, PhysicalKey.None, null);
            }
            window.MouseDown(origin, MouseButton.Left, altBeforeDrag ? RawInputModifiers.Alt : RawInputModifiers.None);
            if (!altBeforeDrag)
            {
                window.KeyPress(altKey, RawInputModifiers.Alt, PhysicalKey.None, null);
            }
            window.MouseMove(destination, RawInputModifiers.Alt);
            if (cancel)
            {
                timeline.CancelGesture();
            }
            if (altReleasedBeforeMouse)
            {
                window.KeyRelease(altKey, RawInputModifiers.None, PhysicalKey.None, null);
            }
            window.MouseUp(destination, MouseButton.Left, altReleasedBeforeMouse ? RawInputModifiers.None : RawInputModifiers.Alt);
            if (!altReleasedBeforeMouse)
            {
                window.KeyRelease(altKey, RawInputModifiers.None, PhysicalKey.None, null);
            }

            if (cancel)
            {
                Assert.Null(committed);
            }
            else
            {
                Assert.NotNull(committed);
                Assert.Equal(new MediaTime(rightEdge ? 427 : 127, 1000), rightEdge ? committed.End : committed.Start);
            }
            Assert.Null(menu.SelectedItem);
            Assert.Same(timeline, window.FocusManager!.GetFocusedElement());
            Assert.True(timeline.IsStepEnabled);

            window.KeyPress(altKey, RawInputModifiers.Alt, PhysicalKey.None, null);
            window.KeyRelease(altKey, RawInputModifiers.None, PhysicalKey.None, null);

            Assert.NotNull(menu.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }
}

using AegiNext.Desktop.Controls.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class SegmentedProgressBarTests
{
    [AvaloniaFact]
    public void SegmentWidthsFollowWeightsAndPreserveEmptyIndicesAfterResize()
    {
        using var environment = new UiTestEnvironment();
        var bar = new SegmentedProgressBar
        {
            Segments = [new(0, Brushes.Green), new(1, Brushes.Red), new(3, Brushes.Blue)]
        };
        var window = new Window { Width = 400, Height = 100, Content = bar };
        try
        {
            window.Show();
            foreach (var width in new[] { 400, 521 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(0, bar.Children[0].Bounds.Width);
                Assert.InRange(Math.Abs(bar.Children[1].Bounds.Width - bar.Bounds.Width / 4), 0, 1);
                Assert.Equal(bar.Children[1].Bounds.Right, bar.Children[2].Bounds.Left);
                Assert.Equal(bar.Bounds.Width, bar.Children[2].Bounds.Right);
            }

            bar.Segments = [new(long.MaxValue, Brushes.Blue), new(1, Brushes.Red)];
            window.UpdateLayout();
            Assert.InRange(bar.Children[0].Bounds.Width, bar.Bounds.Width - 1, bar.Bounds.Width);

            bar.Segments = [new(0, Brushes.Red), new(0, Brushes.Blue)];
            window.UpdateLayout();
            Assert.All(bar.Children, segment => Assert.Equal(0, segment.Bounds.Width));

            bar.Segments = [new(12, Brushes.Green)];
            window.UpdateLayout();
            Assert.Equal(bar.Bounds.Width, Assert.Single(bar.Children).Bounds.Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PointerAndLegendHighlightsAreClearedOnExitAndReplacement()
    {
        using var environment = new UiTestEnvironment();
        var bar = new SegmentedProgressBar
        {
            Height = 18,
            Segments = [new(3, Brushes.Blue), new(0, Brushes.Green), new(1, Brushes.Red)]
        };
        var window = new Window { Width = 400, Height = 100, Content = bar };
        try
        {
            window.Show();
            window.UpdateLayout();
            var origin = bar.TranslatePoint(new Point(0, 9), window)!.Value;
            window.MouseMove(origin + new Vector(bar.Bounds.Width * 0.9, 0));
            Assert.Equal(2, bar.HighlightedIndex);
            Assert.True(bar.Children[0].Opacity < bar.Children[2].Opacity);
            window.MouseMove(origin + new Vector(bar.Bounds.Width * 0.1, 0));
            Assert.Equal(0, bar.HighlightedIndex);
            window.MouseMove(new(2, 2));
            Assert.Equal(-1, bar.HighlightedIndex);
            Assert.All(bar.Children, segment => Assert.Equal(1, segment.Opacity));

            bar.HighlightedIndex = 0;
            Assert.True(bar.Children[2].Opacity < bar.Children[0].Opacity);
            bar.Segments = [];
            Assert.Equal(-1, bar.HighlightedIndex);
            Assert.Empty(bar.Children);
        }
        finally
        {
            window.Close();
        }
    }
}

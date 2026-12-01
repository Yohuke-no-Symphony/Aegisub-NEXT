using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using SkiaSharp;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class WindowsCaptionSurfaceUiTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void CaptionButtonsShareTheEntireTitleBarSurface(bool dark)
    {
        var titleBar = new WindowTitleBar();
        var body = new Border { Background = Brushes.DarkSlateGray };
        Grid.SetRow(body, 1);
        var window = new Window
        {
            Width = 400,
            Height = 240,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            Content = new Grid { RowDefinitions = new("Auto,*"), Children = { titleBar, body } }
        };
        var originalTransparency = window.TransparencyLevelHint;
        var normalDecorationsTheme = window.WindowDecorationsTheme;
        try
        {
            using (var chrome = new WindowsWindowChrome(window, titleBar))
            {
                window.Show();
                FlushLayout(window);
                Assert.True(window.ExtendClientAreaToDecorationsHint);
                Assert.Equal(titleBar.Height, window.ExtendClientAreaTitleBarHeightHint);
                Assert.NotNull(window.WindowDecorationsTheme);
                Assert.NotSame(normalDecorationsTheme, window.WindowDecorationsTheme);
                Assert.Equal(138, titleBar.CaptionInsets.Right);
                Assert.Null(window.Clip);
                Assert.Same(originalTransparency, window.TransparencyLevelHint);

                using var pixels = Render(window);
                var titleColor = pixels.GetPixel(20, 20);
                Assert.Equal(255, titleColor.Alpha);
                Assert.Equal(titleColor, pixels.GetPixel(pixels.Width - 20, 20));
                Assert.NotEqual(titleColor, pixels.GetPixel(pixels.Width - 20, 80));

                window.CanMinimize = false;
                window.CanMaximize = false;
                FlushLayout(window);
                Assert.Equal(46, titleBar.CaptionInsets.Right);
                window.WindowState = WindowState.FullScreen;
                FlushLayout(window);
                Assert.Equal(default, titleBar.CaptionInsets);
                window.WindowState = WindowState.Normal;
                FlushLayout(window);
                Assert.Equal(46, titleBar.CaptionInsets.Right);
            }

            Assert.Same(normalDecorationsTheme, window.WindowDecorationsTheme);
        }
        finally
        {
            window.Close();
        }
    }

    private static void FlushLayout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static SKBitmap Render(Window window)
    {
        using var target = new RenderTargetBitmap(new((int)Math.Ceiling(window.ClientSize.Width),
            (int)Math.Ceiling(window.ClientSize.Height)), new(96, 96));
        target.Render(window);
        using var stream = new MemoryStream();
        target.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }
}

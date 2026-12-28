using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerBadgeUiTests
{
    [AvaloniaTheory]
    [InlineData(true, "zh-CN")]
    [InlineData(false, "en-US")]
    public async Task ComponentBadgesHaveDistinctFillsWithinOneInput(bool dark, string language)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        Localization.SetLanguage(language);
        var window = new EffectDesignerWindow(application, null, name: dark ? "逐字上移与放大" : "Rise and scale")
        {
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            Width = 1250,
            Height = 980
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            UiTestActions.Click(window, "Add_rise");
            UiTestActions.Click(window, "Add_scale");
            var canvas = window.Editor.FindControl<BlockCanvas>("Blocks")!;
            var endpoints = window.Session.Document.Nodes.Walk().Where(n =>
                n.Kind == "at" && n.Text.StartsWith("at 1 ", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, endpoints.Length);
            using var target = new RenderTargetBitmap(new PixelSize((int)canvas.Bounds.Width * 2, (int)canvas.Bounds.Height * 2), new(192, 192));
            target.Render(canvas);
            using var stream = new MemoryStream();
            target.Save(stream, PngBitmapEncoderOptions.Default);
            stream.Position = 0;
            using var pixels = SKBitmap.Decode(stream);
            var folder = Environment.GetEnvironmentVariable("AEGINEXT_UI_CAPTURE_DIRECTORY");
            if (folder is { Length: > 0 })
            {
                Assert.True(Path.IsPathFullyQualified(folder));
                Directory.CreateDirectory(folder);
                target.Save(Path.Combine(folder, $"effect-canvas-{language}.png"), PngBitmapEncoderOptions.Default);
            }

            foreach (var node in endpoints)
            {
                var x = canvas.FieldBounds(node.Id, "x")!.Value;
                var y = canvas.FieldBounds(node.Id, "y")!.Value;
                Assert.True(x.Right < y.Left);
                var xBadge = Sample(x, 4);
                var yBadge = Sample(y, 4);
                Assert.True(xBadge.Red > xBadge.Green && xBadge.Green > xBadge.Blue);
                Assert.True(yBadge.Green > yBadge.Blue && yBadge.Blue > yBadge.Red);
                Assert.NotEqual(xBadge, Sample(x, x.Width - 4));
                Assert.NotEqual(yBadge, Sample(y, y.Width - 4));
            }

            if (!dark)
            {
                canvas.Zoom(0.8);
            }
            var field = canvas.FieldBounds(endpoints[0].Id, "x")!.Value;
            var point = canvas.TranslatePoint(field.Center, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var input = Assert.IsType<TextBox>(Assert.Single(window.Editor.FindControl<Canvas>("FieldLayer")!.Children));
            Assert.True(input.IsFocused);
            var badge = Assert.IsType<Border>(input.InnerLeftContent);
            var origin = badge.TranslatePoint(default, canvas)!.Value;
            Assert.True(field.Contains(origin + new Vector(4, 4)));
            var edge = input.TranslatePoint(new Point(input.Bounds.Width, 0), canvas)!.Value;
            Assert.InRange(edge.X, field.Right - 2, field.Right + 2);
            Assert.True(edge.X < canvas.FieldBounds(endpoints[0].Id, "y")!.Value.Left);
            if (folder is { Length: > 0 })
            {
                target.Render(Assert.IsType<Grid>(canvas.Parent));
                target.Save(Path.Combine(folder, $"effect-edit-{language}.png"), PngBitmapEncoderOptions.Default);
            }

            SKColor Sample(Rect box, double offset) => pixels.GetPixel((int)((box.X + offset) * 2), (int)(box.Center.Y * 2));
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}

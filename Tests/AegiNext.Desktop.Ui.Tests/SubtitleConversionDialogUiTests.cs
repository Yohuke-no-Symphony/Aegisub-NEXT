using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Workspace;
using AegiNext.SubtitleFormats;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class SubtitleConversionDialogUiTests
{
    [AvaloniaTheory]
    [InlineData("en-US", WorkbenchTheme.LIGHT, true)]
    [InlineData("zh-CN", WorkbenchTheme.DARK, false)]
    public async Task RegisteredDialogShowsReadableNotesAndReturnsTheClickedDecision(string language, WorkbenchTheme theme, bool proceed)
    {
        await using var context = new MainWindowTestContext();
        context.Session.UpdatePreferences(value => value with { Theme = theme });
        Localization.SetLanguage(language);
        var line = new SubtitleLine { Start = new(1), End = new(2), Text = "Subtitle 中文 ABC 123" };
        var review = new SubtitleConversionReview(
            Enumerable.Range(0, 200).Select(index => new SubtitleFormatDiagnostic(
                "Ass.Note" + index, "Conversion note " + index, SubtitleId: line.Id)).ToImmutableArray(), [line]);
        var service = new WindowWorkbenchDialogService(context.Window, registerWindow: context.WindowRegistry.RegisterAuxiliary);
        var answer = service.ConfirmSubtitleConversionAsync(review);
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            UiTestCapture.CaptureExportPanel(dialog, $"subtitle-conversion-{theme.ToString().ToLowerInvariant()}-{language}");
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            Assert.Contains("business-surface", dialog.Classes);
            Assert.Equal(Localization.Get("Workbench.SubtitleConversionTitle"), dialog.Title);
            Assert.Contains(review.FormatSummary(), UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage").Text);
            var details = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxDetail");
            Assert.Contains("Subtitle 中文 ABC 123", details.Text);
            Assert.Contains("00:00:01.000 → 00:00:02.000", details.Text);
            Assert.Contains("Conversion note 199", details.Text);
            Assert.DoesNotContain(line.Id.ToString(), details.Text);
            Assert.True(details.Bounds.Height > 30);
            var scroller = UiTestActions.Find<ScrollViewer>(dialog, "MessageBoxScroll");
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
            scroller.Offset = new(0, scroller.Extent.Height);
            dialog.UpdateLayout();
            Assert.True(scroller.Offset.Y > 0);
            var button = UiTestActions.Find<Button>(dialog, "MessageBoxOkButton");
            var bottom = button.TranslatePoint(new(0, button.Bounds.Height), dialog)!.Value.Y;
            Assert.InRange(bottom, 1, dialog.ClientSize.Height);

            UiTestActions.Click(dialog, proceed ? "MessageBoxOkButton" : "MessageBoxCancelButton");

            Assert.Equal(proceed, await answer);
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task LanguageChangesRefreshVisiblePositionAndSummaryAndReleaseOnClose()
    {
        using var environment = new UiTestEnvironment();
        var line = new SubtitleLine { Start = new(1), End = new(2), Text = "Business 中文" };
        var review = new SubtitleConversionReview([new("Ass.Note", "Business diagnostic", SubtitleId: line.Id)], [line]);
        var owner = new Window();
        owner.Show();
        var answer = new WindowWorkbenchDialogService(owner).ConfirmSubtitleConversionAsync(review);
        var dialog = Assert.Single(owner.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            var details = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxDetail");
            var summary = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage");
            Localization.SetLanguage("zh-CN");
            Assert.Contains("字幕 1", details.Text);
            Assert.Contains("1 条转换提示，涉及 1 条字幕", summary.Text);
            Localization.SetLanguage("en-US");
            Assert.Contains("Subtitle 1", details.Text);
            Assert.Contains("Conversion notes: 1 · Subtitles: 1", summary.Text);
            Assert.Contains("Business diagnostic", details.Text);
            dialog.Close();
            Assert.False(await answer);
            var previousDetails = details.Text;
            var previousSummary = summary.Text;
            Localization.SetLanguage("zh-CN");
            Assert.Equal(previousDetails, details.Text);
            Assert.Equal(previousSummary, summary.Text);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    /// <summary>The project lifecycle has been canceled, and the conversion confirmation has been cancelled. Requests that have been canceled will not be created or registered in the window.</summary>
    [AvaloniaFact]
    public async Task CancellationClosesPendingReviewAndPrecancelledRequestDoesNotCreateWindow()
    {
        await using var context = new MainWindowTestContext();
        using var cancellation = new CancellationTokenSource();
        var registeredWindows = new List<Window>();
        var service = new WindowWorkbenchDialogService(context.Window, registerWindow: window =>
        {
            registeredWindows.Add(window);
            context.WindowRegistry.RegisterAuxiliary(window);
        });
        var review = new SubtitleConversionReview([new("Ass.Note", "Note")], []);
        var answer = service.ConfirmSubtitleConversionAsync(review, cancellation.Token);
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            await cancellation.CancelAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.False(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(dialog.IsVisible);
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.ConfirmSubtitleConversionAsync(review, cancellation.Token));
            Assert.Same(dialog, Assert.Single(registeredWindows));
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task EscapeCancelsWithoutLeavingAWindow()
    {
        await using var context = new MainWindowTestContext();
        var service = new WindowWorkbenchDialogService(context.Window, registerWindow: context.WindowRegistry.RegisterAuxiliary);
        var answer = service.ConfirmSubtitleConversionAsync(new([new("Ass.Note", "Note")], []));
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.False(await answer);
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        }
        finally
        {
            dialog.Close();
        }
    }
}

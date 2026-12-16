using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the actual input, page mapping, and localization layout of the grouped navigation structure.</summary>
public sealed class SettingsNavigationUiTests
{
    /// <summary>Using the up and down keys allows you to skip through the category headings, while keeping the selected items on the screen consistent with the actual content of the page.</summary>
    [AvaloniaFact]
    public void KeyboardNavigationSkipsSectionHeadingsAndOpensTheMatchingPage()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new());
        try
        {
            window.Show();
            var navigation = UiTestActions.Find<ListBox>(window, "Navigation");
            var items = navigation.Items.Cast<ListBoxItem>().ToArray();
            var headings = items.Where(item => item.DataContext is not SettingsPage).ToArray();
            Assert.Equal(4, headings.Length);
            Assert.All(headings, heading =>
            {
                Assert.False(heading.IsEnabled);
                Assert.False(heading.Focusable);
            });
            var pages = items.Where(item => item.DataContext is SettingsPage).ToArray();
            Assert.Equal(Enum.GetValues<SettingsPage>().Length, pages.Length);
            Assert.Equal(new[]
            {
                SettingsPage.APPEARANCE, SettingsPage.COLORS, SettingsPage.SHORTCUTS, SettingsPage.MCP,
                SettingsPage.TIMELINE, SettingsPage.SUBTITLE_COLOR_TAGS, SettingsPage.KOUMORI, SettingsPage.TIMING_POST_PROCESSOR,
                SettingsPage.MEDIA, SettingsPage.AUDIO_ANALYSIS, SettingsPage.PROJECTS, SettingsPage.USER_DATA, SettingsPage.TRANSFER
            }, pages.Select(item => Assert.IsType<SettingsPage>(item.DataContext)));
            Assert.Equal(pages.Length, pages.Select(item => item.DataContext).Distinct().Count());
            Assert.True(pages[0].Focus());

            foreach (var item in pages)
            {
                Assert.Same(item, navigation.SelectedItem);
                Assert.Equal(item.DataContext, window.CurrentPage);
                Assert.Equal(item.DataContext, navigation.SelectedValue);
                Assert.Equal(window.ViewModel.PageTitle, UiTestActions.Find<TextBlock>(window, "PageTitle").Text);
                UiTestActions.Press(window, Key.Down);
            }

            for (var index = pages.Length - 1; index >= 0; index--)
            {
                Assert.Same(pages[index], navigation.SelectedItem);
                Assert.Equal(pages[index].DataContext, window.CurrentPage);
                UiTestActions.Press(window, Key.Up);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public void GeneralAndPlaybackRowsKeepAlignedAtMinimumAndRestoredWidth(string language)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var window = new SettingsWindow(new() { Language = language }) { Width = 860, Height = 580 };
        try
        {
            window.Show();
            foreach (var width in new[] { 860, 1240, 860 })
            {
                window.Width = width;
                window.SelectPage(SettingsPage.APPEARANCE);
                var theme = UiTestActions.Find<ComboBox>(window, "ThemeCombo");
                var tasks = UiTestActions.Find<AegiNext.Desktop.Controls.NumericDraftInput>(window, "MaximumConcurrentTasksInput");
                var updates = UiTestActions.Find<ToggleSwitch>(window, "AutoCheckUpdatesInput");
                Assert.Equal(240, theme.Bounds.Width);
                Assert.Equal(theme.Bounds.Width, tasks.Bounds.Width);
                Assert.Equal(40, updates.Bounds.Width);
                var rightEdge = Right(theme);
                Assert.Equal(rightEdge, Right(tasks), 1);
                Assert.Equal(rightEdge, Right(updates), 1);
                Assert.False(UiTestActions.Find<UserControl>(window, "TimelineView").IsEffectivelyVisible);

                window.SelectPage(SettingsPage.TIMELINE);
                var timeline = UiTestActions.Find<ScrollViewer>(window, "TimelinePage");
                var card = Assert.IsType<Border>(timeline.Content);
                Assert.InRange(card.Bounds.Height, 4 * 44, timeline.Viewport.Height - 1);
                Assert.Equal(rightEdge, Right(UiTestActions.Find<ComboBox>(window, "TimelineTimestampTriggerCombo")), 1);

                window.SelectPage(SettingsPage.MEDIA);
                var decoder = UiTestActions.Find<ComboBox>(window, "PreviewDecodeModeCombo");
                var delay = UiTestActions.Find<AegiNext.Desktop.Controls.NumericDraftInput>(window, "AudioExtraDelayInput");
                var audition = UiTestActions.Find<AegiNext.Desktop.Controls.NumericDraftInput>(window, "SubtitleAuditionMillisecondsInput");
                Assert.Equal(decoder.Bounds.Width, delay.Bounds.Width);
                Assert.Equal(decoder.Bounds.Width, audition.Bounds.Width);
                Assert.Equal(Right(decoder), Right(delay), 1);
                Assert.Equal(Right(decoder), Right(audition), 1);
                Assert.True(audition.IsEffectivelyVisible);
            }

            double Right(Control control) => control.TranslatePoint(new(control.Bounds.Width, 0), window)!.Value.X;
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The classification title supports real-time language switching. Even when the window is small, it is still possible to access all settings.</summary>
    [AvaloniaTheory]
    [InlineData("en-US", false, 980, 720)]
    [InlineData("en-US", true, 860, 580)]
    [InlineData("zh-CN", false, 860, 580)]
    [InlineData("zh-CN", true, 980, 720)]
    [InlineData("ja-JP", false, 860, 580)]
    [InlineData("ja-JP", true, 1240, 900)]
    public void SectionHeadingsRefreshLanguageAndEveryPageRemainsReachable(string language, bool dark,
        int width, int height)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var window = new SettingsWindow(new() { Language = language })
        {
            Width = width,
            Height = height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            var navigation = UiTestActions.Find<ListBox>(window, "Navigation");
            var headings = navigation.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.Classes.Contains("navigation-section-title")).ToArray();
            var keys = new[]
            {
                "Settings.NavigationGeneral", "Settings.NavigationSubtitles",
                "Settings.NavigationMedia", "Settings.NavigationProjectData"
            };
            Assert.Equal(keys.Select(Localization.Get), headings.Select(text => text.Text));
            Assert.All(headings, heading =>
            {
                Assert.True(heading.Bounds.Height >= heading.LineHeight);
                Assert.True(heading.Bounds.Width >= heading.DesiredSize.Width);
            });
            foreach (var page in Enum.GetValues<SettingsPage>())
            {
                window.SelectPage(page);
                Assert.Equal(page, navigation.SelectedValue);
            }
            window.SelectPage(SettingsPage.APPEARANCE);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var scroll = navigation.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width);
            Assert.True(scroll.Extent.Height <= scroll.Viewport.Height);
            if (height == 580)
            {
                window.SelectPage(SettingsPage.TRANSFER);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var selected = Assert.IsType<ListBoxItem>(navigation.SelectedItem);
                var point = selected.TranslatePoint(new(0, 0), scroll)!.Value;
                Assert.InRange(point.Y, 0, scroll.Viewport.Height - selected.Bounds.Height);
            }

            var artifactDirectory = Environment.GetEnvironmentVariable("AEGINEXT_SETTINGS_NAVIGATION_ARTIFACTS");
            if (!string.IsNullOrWhiteSpace(artifactDirectory))
            {
                Directory.CreateDirectory(artifactDirectory);
                window.SelectPage(SettingsPage.APPEARANCE);
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(artifactDirectory, $"settings-{language}-{(dark ? "dark" : "light")}-{width}.png"), PngBitmapEncoderOptions.Default);
            }

            var currentPage = window.CurrentPage;
            Localization.SetLanguage(language == "en-US" ? "zh-CN" : "en-US");
            Assert.Equal(keys.Select(Localization.Get), headings.Select(text => text.Text));
            Assert.Equal(currentPage, window.CurrentPage);
            Assert.Equal(currentPage, navigation.SelectedValue);
        }
        finally
        {
            window.Close();
        }
    }
}

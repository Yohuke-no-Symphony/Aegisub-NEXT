using AegiNext.Application.Tasks;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.UserData;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Exercises the profile data page without opening a project or accessing the host profile.</summary>
public sealed class UserDataSettingsUiTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    [AvaloniaFact]
    public async Task NavigationScansTheInjectedProfileAndRefreshesOnlyOnRequestOrReentry()
    {
        await WithSettingsAsync(async (context, window) =>
        {
            var profile = context.PreferencesStore.DirectoryPath;
            var cache = WritePreview(profile);
            var model = window.ViewModel.UserData;
            var opened = new List<string>();
            model.LaunchDirectoryAsync = directory =>
            {
                opened.Add(directory.FullName);
                return Task.FromResult(opened.Count > 1);
            };
            Assert.DoesNotContain(context.Tasks.GetSnapshots(), task => task.Name == "Tasks.UserDataScan");
            UiTestActions.SelectSettingsPage(window, SettingsPage.USER_DATA);
            await model.Completion.WaitAsync(timeout);
            Assert.Equal(profile, model.DirectoryPath);
            Assert.Equal(new FileInfo(cache).Length, Assert.Single(model.Rows, row =>
                row.Name == Localization.Get("Settings.UserDataCache")).Bytes);
            Assert.False(model.IsBusy);
            var initial = model.Rows.Sum(row => row.Bytes);
            Assert.Equal(profile, UiTestActions.Find<SelectableTextBlock>(window, "UserDataDirectoryPath").Text);
            UiTestActions.Click(window, "OpenUserDataDirectoryButton");
            await model.Completion.WaitAsync(timeout);
            Assert.Equal(profile, Assert.Single(opened));
            Assert.Equal(Localization.Get("Settings.UserDataOpenFailed"),
                UiTestActions.Find<TextBlock>(window, "SettingsError").Text);
            UiTestActions.Click(window, "OpenUserDataDirectoryButton");
            await model.Completion.WaitAsync(timeout);
            Assert.Equal(new[] { profile, profile }, opened);
            Assert.False(window.ViewModel.HasError);

            var extra = Path.Combine(profile, "extra.bin");
            File.WriteAllBytes(extra, new byte[4096]);
            UiTestActions.Click(window, "RefreshUserDataButton");
            await model.Completion.WaitAsync(timeout);
            Assert.Equal(initial + 4096, model.Rows.Sum(row => row.Bytes));
            AssertLinkedHighlights(window);
            UiTestActions.SelectSettingsPage(window, SettingsPage.PROJECTS);
            File.Delete(extra);
            UiTestActions.SelectSettingsPage(window, SettingsPage.USER_DATA);
            await model.Completion.WaitAsync(timeout);
            Assert.Equal(initial, model.Rows.Sum(row => row.Bytes));
        });
    }

    [AvaloniaFact]
    public async Task MinimumWidthKeepsTranslatedRowsVisibleAndChangingLanguageKeepsTheScan()
    {
        await WithSettingsAsync(async (context, window) =>
        {
            WritePreview(context.PreferencesStore.DirectoryPath);
            window.Width = 860;
            window.Height = 580;
            window.SelectPage(SettingsPage.USER_DATA);
            var model = window.ViewModel.UserData;
            await model.Completion.WaitAsync(timeout);
            var bytes = model.Rows.Select(row => row.Bytes).ToArray();
            foreach (var language in new[] { "en-US", "zh-CN", "ja-JP" })
            {
                Localization.SetLanguage(language);
                window.RequestedThemeVariant = language == "zh-CN" ? ThemeVariant.Dark : ThemeVariant.Light;
                var scroll = UiTestActions.Find<ScrollViewer>(window, "UserDataPage");
                Assert.True(scroll.IsEffectivelyVisible);
                Assert.True(scroll.Extent.Width <= scroll.Viewport.Width);
                Assert.True(scroll.Extent.Height <= scroll.Viewport.Height,
                    $"{language} content {scroll.Extent} exceeds the available area {scroll.Viewport}.");
                Assert.Equal(Localization.Get("Settings.UserData"), UiTestActions.Find<TextBlock>(window, "PageTitle").Text);
                Assert.Equal(bytes, model.Rows.Select(row => row.Bytes));
                var labels = scroll.GetVisualDescendants().OfType<TextBlock>()
                    .Where(label => label.IsEffectivelyVisible).Select(label => label.Text).ToArray();
                Assert.Contains(model.TotalSize, labels);
                Assert.Contains(Localization.Get("Settings.UserDataCache"), labels);
                Assert.All(model.Rows, row =>
                {
                    Assert.Contains(row.Name, labels);
                    Assert.Contains(row.Size, labels);
                    Assert.Contains(row.Percentage, labels);
                });
                Assert.Equal(new[]
                {
                    Localization.Get("Settings.UserDataFontPreviews"),
                    Localization.Get("Settings.UserDataSpeakerEmbeddings")
                }, model.CacheRows.Select(row => row.Name));
                Assert.All(model.CacheRows, row =>
                {
                    Assert.Contains(row.Name, labels);
                    Assert.Contains(row.Size, labels);
                    Assert.Contains(row.Count, labels);
                });
                foreach (var name in new[] { "OpenUserDataDirectoryButton", "ClearUserDataCacheButton", "RefreshUserDataButton", "UserDataBar" })
                {
                    var control = UiTestActions.Find<Control>(window, name);
                    Assert.True(control.IsEffectivelyVisible);
                    Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
                    var left = control.TranslatePoint(default, window)!.Value.X;
                    Assert.InRange(left, 0, window.ClientSize.Width - control.Bounds.Width);
                }
            }
            Assert.Single(context.Tasks.GetSnapshots(), task => task.Name == "Tasks.UserDataScan");
        });
    }

    [AvaloniaFact]
    public async Task CacheCleanupDefaultsToCancelAndRefreshesUsageAfterConfirmation()
    {
        await WithSettingsAsync(async (context, window) =>
        {
            var profile = context.PreferencesStore.DirectoryPath;
            var cache = WritePreview(profile);
            var embedding = await WriteEmbeddingAsync(profile);
            var unknown = Path.Combine(Path.GetDirectoryName(cache)!, "notes.afnp");
            File.WriteAllText(unknown, "keep");
            window.SelectPage(SettingsPage.USER_DATA);
            var model = window.ViewModel.UserData;
            await model.Completion.WaitAsync(timeout);
            var initial = model.Rows.Sum(row => row.Bytes);
            var cacheBytes = new FileInfo(cache).Length + new FileInfo(embedding).Length;
            var cacheSize = model.CacheSize;
            var clear = UiTestActions.Find<Button>(window, "ClearUserDataCacheButton");
            UiTestActions.Click(window, clear);
            var dialog = await UiTestActions.WaitForMessageBoxAsync(window, model.Completion);
            Assert.True(UiTestActions.Find<Button>(dialog, "MessageBoxCancelButton").IsFocused);
            Assert.Equal(Localization.Get("Settings.UserDataConfirmTitle"), dialog.Title);
            Assert.Contains(cacheSize, UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage").Text);
            UiTestActions.Click(dialog, "MessageBoxCancelButton");
            await model.Completion.WaitAsync(timeout);
            Assert.True(File.Exists(cache));
            Assert.True(File.Exists(embedding));
            Assert.DoesNotContain(context.Tasks.GetSnapshots(), task => task.Name == "Tasks.UserDataCacheCleanup");

            UiTestActions.Click(window, clear);
            dialog = await UiTestActions.WaitForMessageBoxAsync(window, model.Completion);
            var confirm = UiTestActions.Find<Button>(dialog, "MessageBoxOkButton");
            Assert.Equal(Localization.Get("Settings.UserDataClear"), confirm.Content);
            UiTestActions.Click(dialog, confirm);
            await model.Completion.WaitAsync(timeout);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            Assert.False(File.Exists(cache));
            Assert.False(File.Exists(embedding));
            Assert.Equal("keep", File.ReadAllText(unknown));
            Assert.Equal(initial - cacheBytes, model.Rows.Sum(row => row.Bytes));
            Assert.Contains(cacheSize, UiTestActions.Find<TextBlock>(window, "UserDataStatus").Text);
            Assert.False(clear.IsEffectivelyEnabled);
            Assert.Single(context.Tasks.GetSnapshots(), task =>
                task.Name == "Tasks.UserDataCacheCleanup" && task.State == AegiTaskState.Succeeded);
        });
    }

    [AvaloniaFact]
    public async Task ClearingEachCacheIndividuallyConfirmsItsOwnSizeAndLeavesTheOtherAvailable()
    {
        await WithSettingsAsync(async (context, window) =>
        {
            var profile = context.PreferencesStore.DirectoryPath;
            var files = new[] { WritePreview(profile), await WriteEmbeddingAsync(profile) };
            var titles = new[] { "Settings.UserDataConfirmFonts", "Settings.UserDataConfirmSpeakers" };
            var model = window.ViewModel.UserData;
            window.SelectPage(SettingsPage.USER_DATA);
            await model.Completion.WaitAsync(timeout);

            Button ButtonFor(UserDataCacheRow row) => UiTestActions.Find<ItemsControl>(window, "UserDataCacheRows")
                .GetVisualDescendants().OfType<Button>().Single(button => ReferenceEquals(button.DataContext, row));

            Assert.All(model.CacheRows, row => Assert.Equal(Localization.Get("Settings.UserDataOneEntry"), row.Count));
            for (var index = 0; index < files.Length; index++)
            {
                var size = FileSizeFormatter.Format(new FileInfo(files[index]).Length);
                var row = model.CacheRows[index];
                Assert.Equal(size, row.Size);
                UiTestActions.Click(window, ButtonFor(row));
                var dialog = await UiTestActions.WaitForMessageBoxAsync(window, model.Completion);
                Assert.Equal(Localization.Get(titles[index]), dialog.Title);
                Assert.Contains(size, UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage").Text);
                UiTestActions.Click(dialog, "MessageBoxOkButton");
                await model.Completion.WaitAsync(timeout);
                Assert.False(File.Exists(files[index]));
                Assert.False(ButtonFor(model.CacheRows[index]).IsEffectivelyEnabled);
                Assert.Equal(Localization.Format("Settings.UserDataEntries", 0), model.CacheRows[index].Count);
                Assert.Contains(size, model.Status);
                Assert.Equal(index == 0, model.ClearCacheCommand.CanExecute(null));
            }
            Assert.Equal(2, context.Tasks.GetSnapshots().Count(task =>
                task.Name == "Tasks.UserDataCacheCleanup" && task.State == AegiTaskState.Succeeded));
        });
    }

    [AvaloniaFact]
    public async Task LeavingAndClosingCancelQueuedScans()
    {
        await WithSettingsAsync(async (context, window) =>
        {
            var blocker = new TaskCenterTestTask("Scan barrier", false, AegiTaskMode.Blocking);
            var barrier = context.Tasks.Submit(blocker);
            try
            {
                await blocker.Started.Task.WaitAsync(timeout);
                var model = window.ViewModel.UserData;
                window.SelectPage(SettingsPage.USER_DATA);
                Assert.True(model.IsLoading);
                Assert.False(UiTestActions.Find<Button>(window, "RefreshUserDataButton").IsEffectivelyEnabled);
                Assert.False(UiTestActions.Find<Button>(window, "ClearUserDataCacheButton").IsEffectivelyEnabled);
                var firstScan = model.Completion;
                window.SelectPage(SettingsPage.APPEARANCE);
                await firstScan.WaitAsync(timeout);
                Assert.Single(context.Tasks.GetSnapshots(), task =>
                    task.Name == "Tasks.UserDataScan" && task.State == AegiTaskState.Cancelled);

                window.SelectPage(SettingsPage.USER_DATA);
                var secondScan = model.Completion;
                Assert.True(model.IsLoading);
                window.Close();
                await secondScan.WaitAsync(timeout);
                Assert.False(window.IsVisible);
                Assert.Equal(new[] { AegiTaskState.Cancelled, AegiTaskState.Cancelled },
                    context.Tasks.GetSnapshots().Where(task => task.Name == "Tasks.UserDataScan").Select(task => task.State));
            }
            finally
            {
                blocker.Finish.TrySetResult();
                blocker.Cleanup.TrySetResult();
                await barrier.Completion.WaitAsync(timeout);
            }
        });
    }

    private static void AssertLinkedHighlights(SettingsWindow window)
    {
        var bar = UiTestActions.Find<SegmentedProgressBar>(window, "UserDataBar");
        var rows = UiTestActions.Find<ItemsControl>(window, "UserDataRows");
        var borders = rows.GetVisualDescendants().OfType<Border>().Where(row => row.Classes.Contains("usage-row")).ToArray();
        Assert.Equal(window.ViewModel.UserData.Rows.Select(row => row.Bytes), bar.Segments.Select(segment => segment.Weight));
        Assert.True(bar.Segments[1].Weight > 0);
        window.MouseMove(borders[1].TranslatePoint(new(12, 12), window)!.Value);
        Assert.Equal(1, bar.HighlightedIndex);
        Assert.True(bar.Children[0].Opacity < bar.Children[1].Opacity);
        window.MouseMove(bar.TranslatePoint(new(10, bar.Bounds.Height / 2), window)!.Value);
        Assert.Equal(0, bar.HighlightedIndex);
        Assert.Same(borders[0], Assert.Single(borders, row => row.Classes.Contains("highlighted")));
    }

    private static async Task<string> WriteEmbeddingAsync(string profile)
    {
        await using var cache = new SpeakerEmbeddingCache(profile);
        var sample = new string('a', 64);
        var batch = await cache.ReadAsync("test-extractor", new string('b', 64), [sample], default);
        await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = [1, 0] }, default);
        return Assert.Single(Directory.EnumerateFiles(SpeakerEmbeddingCache.GetDirectoryPath(profile), "*.aemb"));
    }

    private static string WritePreview(string profile)
    {
        var previews = Directory.CreateDirectory(Path.Combine(profile, "caches", "fonts", "v1"));
        var cache = Path.Combine(previews.FullName, new string('A', 64) + ".afnp");
        File.WriteAllBytes(cache, new byte[2048]);
        return cache;
    }

    private static async Task WithSettingsAsync(Func<DesktopApplicationContext, SettingsWindow, Task> test)
    {
        using var environment = new UiTestEnvironment();
        await using var context = StyleExchangeUiTestFonts.CreateContext(Path.Combine(environment.DirectoryPath, "profile"));
        await context.Initialization;
        var owner = new Window();
        var coordinator = new SettingsWindowCoordinator(context);
        try
        {
            owner.Show();
            await coordinator.OpenAsync(owner);
            await test(context, Assert.IsType<SettingsWindow>(coordinator.Window));
        }
        finally
        {
            coordinator.Dispose();
            owner.Close();
            await coordinator.DisposalCompletion.WaitAsync(timeout);
        }
    }
}

using System.Security.Cryptography;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Settings.SpeechAnalysis;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class SpeakerModelSettingsUiTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    [AvaloniaFact]
    public void SharedModelManagerOffersEachSpeakerCategoryUsingTheSameCatalog()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new() { Theme = WorkbenchTheme.LIGHT });
        try
        {
            window.ViewModel.SpeechAnalysis.Attach(environment.DirectoryPath);
            window.SelectPage(SettingsPage.KOUMORI);
            window.Show();
            UiTestActions.Click(window, "OpenSpeechModelManager");

            var dialog = Assert.Single(window.OwnedWindows.OfType<SpeechModelManagerWindow>());
            var model = Assert.IsType<SpeechModelManagerViewModel>(dialog.DataContext);
            var categories = UiTestActions.Find<ListBox>(dialog, "SpeechModelCategories");
            var catalog = UiTestActions.Find<ListBox>(dialog, "SpeechModelList");
            var tabs = UiTestActions.Find<TabControl>(dialog, "SpeechModelTabs");
            Assert.Equal(4, categories.Items.Count);
            foreach (var kind in Enum.GetValues<SpeakerModelKind>())
            {
                categories.SelectedItem = Assert.Single(model.Categories, category => category.SpeakerKind == kind);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, tabs.SelectedIndex);
                Assert.Equal(SpeakerModelCatalog.Packages.Count(package => package.Kind == kind), catalog.Items.Count);
                Assert.All(catalog.Items.Cast<SpeechModelEntry>(), row => Assert.Equal(kind, row.Speaker!.Kind));
                Assert.False(UiTestActions.Find<CheckBox>(dialog, "SpeechShowAllModels").IsVisible);
                Assert.True(UiTestActions.Find<Button>(dialog, "SpeechDownloadModel").IsEnabled);
                tabs.SelectedIndex = 0;
                Assert.Empty(catalog.Items);
            }

            categories.SelectedIndex = 2;
            var current = catalog.SelectedItem;
            Assert.NotNull(current);
            Localization.SetLanguage("ja-JP");
            Dispatcher.UIThread.RunJobs();
            Assert.Same(current, catalog.SelectedItem);
            Assert.Contains("声紋", model.SelectedCategory.Label);
            Assert.False(Directory.Exists(model.DirectoryPath));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task VoxLockRequiresBothFilesAndABadImportCanBeRetried()
    {
        using var environment = new UiTestEnvironment();
        var enroll = new byte[] { 4, 5 };
        var extract = new byte[] { 6, 7, 8 };
        var package = new SpeakerModelPackage(SpeakerModelKind.EXTRACTION, "voxlock", "VoxLock",
            FileSpec("enroll.onnx", enroll), FileSpec("extract.onnx", extract));
        var store = new SpeakerModelStore(environment.DirectoryPath, catalog: [package]);
        using var models = new SpeechModelManagerViewModel(new(environment.DirectoryPath), store);
        Assert.True(models.TryOpenDialog());
        models.SelectedCategory = models.Categories[3];
        var row = Assert.IsType<SpeechModelEntry>(models.SelectedModel);
        var enrollPath = Path.Combine(environment.DirectoryPath, "local-enroll.onnx");
        var extractPath = Path.Combine(environment.DirectoryPath, "local-extract.onnx");
        await File.WriteAllBytesAsync(enrollPath, enroll);
        await File.WriteAllBytesAsync(extractPath, extract);

        Assert.False(await models.ImportAsync(row, [enrollPath]).WaitAsync(timeout));
        Assert.Equal(Localization.Get("Settings.SpeakerModelsInvalidFiles"), models.Error);
        Assert.False(store.IsInstalled(package));
        Assert.Empty(Directory.EnumerateDirectories(store.DirectoryPath, ".temporary-*"));

        Assert.True(await models.ImportAsync(Assert.IsType<SpeechModelEntry>(models.SelectedModel), [extractPath, enrollPath]).WaitAsync(timeout));
        Assert.Null(models.Error);
        Assert.Same(package, store.ReadActive(SpeakerModelKind.EXTRACTION));
        models.SelectInstalledTab();
        Assert.True(Assert.Single(models.VisibleModels).IsActive);
        Assert.Equal(package.Name, models.SelectedCategory.CurrentModelName);
        models.CloseDialog();
    }

    [AvaloniaFact]
    public async Task ClosingTheManagerCancelsTransferAndWaitsForCleanup()
    {
        using var environment = new UiTestEnvironment();
        using var handler = new SpeechModelPendingDownloadHandler();
        using var client = new HttpClient(handler);
        var package = new SpeakerModelPackage(SpeakerModelKind.SEGMENTATION, "segments", "Segments", FileSpec("segments.onnx", [1]));
        var store = new SpeakerModelStore(environment.DirectoryPath, client, [package]);
        using var models = new SpeechModelManagerViewModel(new(environment.DirectoryPath), store);
        var owner = new Window();
        var dialog = new SpeechModelManagerWindow(models);
        try
        {
            owner.Show();
            Assert.True(models.TryOpenDialog());
            var showing = dialog.ShowDialog(owner);
            var categories = UiTestActions.Find<ListBox>(dialog, "SpeechModelCategories");
            categories.SelectedIndex = 1;
            UiTestActions.Click(dialog, "SpeechDownloadModel");
            await handler.Started.Task.WaitAsync(timeout);
            Assert.True(models.IsBusy);
            Assert.Equal(Localization.Get("Workbench.Cancel"), UiTestActions.Find<Button>(dialog, "SpeechCloseManager").Content);
            Assert.False(categories.IsEnabled);

            dialog.Close();
            await showing.WaitAsync(timeout);
            Assert.True(models.Completion.IsCompletedSuccessfully);
            Assert.False(store.IsInstalled(package));
            Assert.Empty(Directory.EnumerateDirectories(store.DirectoryPath, ".temporary-*"));
            Assert.True(models.CanOpen);
        }
        finally
        {
            models.Cancel();
            await models.Completion.WaitAsync(timeout);
            dialog.Close();
            owner.Close();
        }
    }

    private static SpeakerModelFile FileSpec(string name, byte[] bytes) => new(name, "https://example.test/" + name, bytes.LongLength,
        Convert.ToHexStringLower(SHA256.HashData(bytes)));
}

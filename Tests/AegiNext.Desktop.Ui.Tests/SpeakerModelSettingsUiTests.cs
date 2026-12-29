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
            Assert.Equal(5, categories.Items.Count);
            Assert.Equal(new[] { "campplus-zh-en", "nemotron3", "sond", "voxlock-v2", "voxlock-v2-int8" },
                SpeakerModelCatalog.Packages.Select(package => package.Id).Order(StringComparer.Ordinal));
            var store = new SpeakerModelStore(environment.DirectoryPath);
            foreach (var kind in Enum.GetValues<SpeakerModelKind>())
            {
                categories.SelectedItem = Assert.Single(model.Categories, category => category.SpeakerKind == kind);
                Dispatcher.UIThread.RunJobs();
                var packages = SpeakerModelCatalog.Packages.Where(package => package.Kind == kind).ToArray();
                var installed = packages.Where(store.IsInstalled).ToArray();
                Assert.Equal(installed.Length == 0 ? 1 : 0, tabs.SelectedIndex);
                Assert.Equal(installed.Length == 0 ? packages.Length : installed.Length, catalog.Items.Count);
                Assert.All(catalog.Items.Cast<SpeechModelEntry>(), row => Assert.Equal(kind, row.Speaker!.Kind));
                Assert.False(UiTestActions.Find<CheckBox>(dialog, "SpeechShowAllModels").IsVisible);
                if (installed.Length > 0)
                {
                    var row = Assert.Single(model.VisibleModels);
                    Assert.True(row.IsActive);
                    Assert.False(row.CanActivate);
                    Assert.False(model.CanRemove(row));
                    Assert.Equal(row.Name, model.SelectedCategory.CurrentModelName);
                    Assert.Equal(Localization.Get("Settings.SpeechModelAutoLoad"), row.Status);
                }
                else
                {
                    Assert.True(model.CanImport);
                    Assert.Equal(kind != SpeakerModelKind.OVERLAP,
                        UiTestActions.Find<Button>(dialog, "SpeechDownloadModel").IsEnabled);
                    Assert.Equal(kind == SpeakerModelKind.OVERLAP, model.ShowSondImportHint);
                }
                tabs.SelectedIndex = 0;
                Assert.Equal(installed.Length, catalog.Items.Count);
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
    public async Task SondImportValidatesBothFilesAndPreservesTheLegacySelection()
    {
        using var environment = new UiTestEnvironment();
        var root = Path.Combine(environment.DirectoryPath, "application-models");
        var pair = new SpeakerModelPackage(SpeakerModelKind.OVERLAP, "sond", "SOND + SV",
            FileSpec("sond.onnx", [1, 2]) with { Url = null }, FileSpec("sv.onnx", [3]) with { Url = null })
            { InApplicationDirectory = true };
        var store = new SpeakerModelStore(environment.DirectoryPath, catalog: [pair], applicationModelsDirectory: root);
        using var manager = new SpeechModelManagerViewModel(new(environment.DirectoryPath), store);
        Assert.True(manager.TryOpenDialog());
        manager.SelectedCategory = manager.Categories.Single(c => c.SpeakerKind == SpeakerModelKind.OVERLAP);
        var network = Path.Combine(environment.DirectoryPath, "a.onnx");
        var encoder = Path.Combine(environment.DirectoryPath, "b.onnx");
        await File.WriteAllBytesAsync(network, [1, 2]);
        await File.WriteAllBytesAsync(encoder, [4]);
        Assert.False(manager.CanDownload);
        Assert.True(manager.CanImport);
        Assert.False(await manager.ImportAsync(manager.SelectedModel, [network]));
        Assert.False(await manager.ImportAsync(manager.SelectedModel, [network, encoder]));
        Assert.False(Directory.Exists(Path.Combine(root, pair.Id)));
        await File.WriteAllBytesAsync(encoder, [3]);
        Assert.True(await manager.ImportAsync(manager.SelectedModel, [encoder, network]));
        manager.SelectInstalledTab();
        var row = Assert.Single(manager.VisibleModels);
        Assert.True(row.IsActive);
        Assert.False(manager.CanRemove(row));
        Assert.False(await manager.ActivateAsync(row));
        Assert.Equal(Path.Combine(root, "sond"), manager.DirectoryPath);
        Assert.True(File.Exists(Path.Combine(root, "sond", "sond.onnx")));
        Assert.True(File.Exists(Path.Combine(root, "sond", "sv.onnx")));
        Assert.False(File.Exists(Path.Combine(store.DirectoryPath, "active-overlap")));
        manager.CloseDialog();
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

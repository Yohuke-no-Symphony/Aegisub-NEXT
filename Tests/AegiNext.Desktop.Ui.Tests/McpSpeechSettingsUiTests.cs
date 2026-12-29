using AegiNext.Inference;
using AegiNext.Desktop.Inference;
using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Mcp;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Settings.SpeechAnalysis;
using AegiNext.Mcp.Protocol;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class McpSpeechSettingsUiTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    [AvaloniaFact]
    public void EmptySpeechAnalysisSettingsOpenTheSharedModelCatalogWithoutMcp()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            window.ViewModel.SpeechAnalysis.Attach(environment.DirectoryPath);
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(SettingsPage.MCP, window.CurrentPage);
            var mcp = Assert.Single(window.GetVisualDescendants().OfType<McpSettingsView>());
            Assert.DoesNotContain(mcp.GetVisualDescendants().OfType<Button>(), button => button.Name == "OpenSpeechModelManager");

            window.SelectPage(SettingsPage.KOUMORI);
            var opener = UiTestActions.Find<Button>(window, "OpenSpeechModelManager");
            Assert.True(opener.IsEffectivelyVisible);
            Assert.Equal("Speech analysis", window.ViewModel.PageTitle);
            Assert.Equal("Manage speech models", AutomationProperties.GetName(opener));
            UiTestActions.Click(window, opener);
            var dialog = Assert.Single(window.OwnedWindows.OfType<SpeechModelManagerWindow>());
            var tabs = UiTestActions.Find<TabControl>(dialog, "SpeechModelTabs");
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.Equal("Installed", Assert.IsType<TabItem>(tabs.Items[0]).Header);
            Assert.Equal("Available", Assert.IsType<TabItem>(tabs.Items[1]).Header);
            var catalog = UiTestActions.Find<ListBox>(dialog, "SpeechModelList");
            Assert.Equal(McpSpeechModelCatalog.Models.Count(model => model.Featured), catalog.Items.Count);
            Assert.Equal(McpSpeechModelCatalog.Default, Assert.IsType<SpeechModelEntry>(catalog.SelectedItem).Whisper);

            var all = UiTestActions.Find<CheckBox>(dialog, "SpeechShowAllModels");
            UiTestActions.Click(dialog, all);
            Assert.True(all.IsChecked);
            Assert.Equal(McpSpeechModelCatalog.Models.Count, catalog.Items.Count);
            var scroll = Assert.Single(catalog.GetVisualDescendants().OfType<ScrollViewer>());
            var shortViewport = scroll.Viewport.Height;
            var shortWindow = dialog.ClientSize.Height;
            dialog.SizeToContent = SizeToContent.Manual;
            dialog.Height = shortWindow + 120;
            dialog.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            Assert.True(dialog.ClientSize.Height > shortWindow);
            Assert.Equal(dialog.ClientSize.Height - shortWindow, scroll.Viewport.Height - shortViewport, 1);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);

            var large = Assert.Single(catalog.Items.Cast<SpeechModelEntry>(), item => item.Id == "large-v3");
            catalog.ScrollIntoView(large);
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            ClickCenter(Assert.IsType<ListBoxItem>(catalog.ContainerFromItem(large)));

            Localization.SetLanguage("zh-CN");
            Assert.Same(large, catalog.SelectedItem);
            Assert.Equal("显示全部模型", all.Content);
            Assert.Equal("管理语音模型", dialog.Title);
            Assert.Equal("已安装", Assert.IsType<TabItem>(tabs.Items[0]).Header);
            Assert.Equal("可安装", Assert.IsType<TabItem>(tabs.Items[1]).Header);
            Assert.Equal("导入", Assert.IsType<IconText>(UiTestActions.Find<Button>(dialog, "SpeechImportModel").Content).Text);
            var download = UiTestActions.Find<Button>(dialog, "SpeechDownloadModel");
            Assert.Equal("下载", Assert.IsType<IconText>(download.Content).Text);
            Assert.True(download.IsEnabled);

            UiTestActions.Click(dialog, "SpeechCloseManager");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            Assert.True(opener.IsEnabled);
            Assert.False(Directory.Exists(new McpSpeechModelStore(environment.DirectoryPath).DirectoryPath));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FolderButtonOpensTheSelectedModelDirectoryAndReportsLaunchFailure()
    {
        using var environment = new UiTestEnvironment();
        var store = new McpSpeechModelStore(environment.DirectoryPath);
        var speakers = new SpeakerModelStore(environment.DirectoryPath,
            applicationModelsDirectory: Path.Combine(environment.DirectoryPath, "application-models"));
        using var model = new SpeechModelManagerViewModel(store, speakers);
        var openedDirectories = new List<string>();
        var owner = new Window();
        var dialog = new SpeechModelManagerWindow(model, directory =>
        {
            openedDirectories.Add(directory.FullName);
            return Task.FromResult(openedDirectories.Count > 1);
        }) { Width = 720 };
        try
        {
            owner.Show();
            Assert.True(model.TryOpenDialog());
            var showing = dialog.ShowDialog(owner);
            var reveal = UiTestActions.Find<Button>(dialog, "SpeechOpenModelDirectory");
            var close = UiTestActions.Find<Button>(dialog, "SpeechCloseManager");
            Assert.Equal(close.Bounds.Height, reveal.Bounds.Height);
            Assert.Equal(close.Bounds.Center.Y, reveal.Bounds.Center.Y);
            Assert.True(reveal.Bounds.Right < close.Bounds.Left);
            Assert.False(Directory.Exists(store.DirectoryPath));
            Assert.Empty(dialog.OwnedWindows);

            UiTestActions.Click(dialog, reveal);
            Assert.Equal(store.DirectoryPath, Assert.Single(openedDirectories));
            Assert.True(Directory.Exists(store.DirectoryPath));
            var error = await UiTestActions.WaitForMessageBoxAsync(dialog);
            Localization.SetLanguage("zh-CN");
            Assert.Equal("无法打开模型目录。", UiTestActions.Find<SelectableTextBlock>(error, "MessageBoxMessage").Text);
            UiTestActions.Click(error, "MessageBoxOkButton");
            Assert.Empty(dialog.OwnedWindows);
            var categories = UiTestActions.Find<ListBox>(dialog, "SpeechModelCategories");
            categories.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            UiTestActions.Click(dialog, reveal);
            Assert.Equal(new[] { store.DirectoryPath, speakers.ApplicationModelsDirectory }, openedDirectories);
            Assert.False(Directory.Exists(Path.Combine(speakers.ApplicationModelsDirectory, "nemotron3")));
            Assert.Empty(dialog.OwnedWindows);
            dialog.Close();
            await showing.WaitAsync(timeout);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModelSelectionVerifiesTheFileAndUninstallingTheActiveModelClearsTheSelection()
    {
        using var environment = new UiTestEnvironment();
        var store = new McpSpeechModelStore(environment.DirectoryPath);
        Directory.CreateDirectory(store.DirectoryPath);
        var existing = McpSpeechModelCatalog.Default;
        File.WriteAllText(store.GetPath(existing), "Legacy model placeholder");
        var content = "Local model bytes"u8.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var imported = new McpSpeechModel(McpSpeechModel.LOCAL_PREFIX + hash, "Local Whisper", content.Length, hash);
        File.WriteAllBytes(store.GetPath(imported), content);
        File.WriteAllBytes(Path.Combine(store.DirectoryPath, imported.Id + ".json"), JsonSerializer.SerializeToUtf8Bytes(imported, McpJson.Options));

        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            window.ViewModel.SpeechAnalysis.Attach(environment.DirectoryPath);
            window.SelectPage(SettingsPage.KOUMORI);
            window.Show();
            UiTestActions.Click(window, "OpenSpeechModelManager");

            var dialog = Assert.Single(window.OwnedWindows.OfType<SpeechModelManagerWindow>());
            var tabs = UiTestActions.Find<TabControl>(dialog, "SpeechModelTabs");
            Assert.Equal(0, tabs.SelectedIndex);
            var rows = UiTestActions.Find<ListBox>(dialog, "SpeechModelList");
            Assert.Equal(2, rows.Items.Count);
            var model = Assert.IsType<SpeechModelManagerViewModel>(dialog.DataContext);

            UiTestActions.Click(dialog, ModelButton(dialog, "SpeechActivateModel", imported.Id));
            await model.Completion.WaitAsync(timeout);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(imported, store.ReadActiveModel());
            Assert.Equal(imported.DisplayName, model.Categories[0].CurrentModelName);
            Assert.True(Assert.Single(rows.Items.Cast<SpeechModelEntry>(), row => row.Id == imported.Id).IsActive);

            UiTestActions.Click(dialog, ModelButton(dialog, "SpeechActivateModel", existing.Id));
            var activationError = await UiTestActions.WaitForMessageBoxAsync(dialog, model.Completion);
            Assert.Equal(Localization.Get("Settings.McpSpeechInvalidModel"),
                UiTestActions.Find<SelectableTextBlock>(activationError, "MessageBoxMessage").Text);
            UiTestActions.Click(activationError, "MessageBoxOkButton");
            await model.Completion.WaitAsync(timeout);
            Assert.Equal(imported, store.ReadActiveModel());

            var localAction = ModelButton(dialog, "SpeechRemoveModel", imported.Id);
            Assert.IsType<MaterialIcon>(localAction.Content);
            Assert.Equal(localAction.Bounds.Width, localAction.Bounds.Height);
            Assert.Equal("Uninstall", ToolTip.GetTip(localAction));
            Assert.Equal("Uninstall", AutomationProperties.GetName(localAction));
            UiTestActions.Click(dialog, localAction);
            var confirmation = Assert.Single(dialog.OwnedWindows.OfType<CommonMessageBox>());
            var message = UiTestActions.Find<SelectableTextBlock>(confirmation, "MessageBoxMessage");
            Assert.Contains(imported.DisplayName, message.Text);
            Assert.True(store.IsPresent(imported));
            var cancel = UiTestActions.Find<Button>(confirmation, "MessageBoxCancelButton");
            Assert.True(cancel.IsFocused);
            Localization.SetLanguage("zh-CN");
            Assert.Equal("卸载转写模型", confirmation.Title);
            Assert.Equal("取消", cancel.Content);
            UiTestActions.Click(confirmation, cancel);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(dialog.OwnedWindows);
            Assert.Equal(imported, store.ReadActiveModel());

            UiTestActions.Click(dialog, localAction);
            Assert.Single(dialog.OwnedWindows.OfType<CommonMessageBox>()).Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(store.IsPresent(imported));

            UiTestActions.Click(dialog, localAction);
            confirmation = Assert.Single(dialog.OwnedWindows.OfType<CommonMessageBox>());
            UiTestActions.Click(confirmation, "MessageBoxOkButton");
            Dispatcher.UIThread.RunJobs();
            await model.Completion.WaitAsync(timeout);
            Dispatcher.UIThread.RunJobs();

            Assert.False(store.IsPresent(imported));
            Assert.False(File.Exists(Path.Combine(store.DirectoryPath, imported.Id + ".json")));
            Assert.True(store.IsPresent(existing));
            Assert.Null(store.ReadActiveModel());
            Assert.Equal(existing, Assert.IsType<SpeechModelEntry>(Assert.Single(rows.Items)).Whisper);
            Assert.Equal(Localization.Get("Settings.SpeakerModelsNone"), model.Categories[0].CurrentModelName);
            Assert.True(dialog.IsVisible);

            tabs.SelectedIndex = 1;
            Assert.DoesNotContain(rows.Items.Cast<SpeechModelEntry>(), choice => choice.Id == existing.Id);
            UiTestActions.Click(dialog, "SpeechCloseManager");
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ComputeModeAutosavesAndClosingWaitsForTheLastSelection()
    {
        using var environment = new UiTestEnvironment();
        var store = new McpSpeechModelStore(environment.DirectoryPath);
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            window.ViewModel.SpeechAnalysis.Attach(environment.DirectoryPath, probe: _ =>
                [new(InferenceBackend.Gpu, true), new(InferenceBackend.Cpu, true)]);
            window.SelectPage(SettingsPage.KOUMORI);
            window.Show();
            await window.ViewModel.SpeechAnalysis.Completion.WaitAsync(timeout);
            Dispatcher.UIThread.RunJobs();

            var settings = Assert.IsType<InferenceDeviceViewModel>(window.ViewModel.SpeechAnalysis.WhisperCompute);
            var combo = UiTestActions.Find<ComboBox>(UiTestActions.Find<InferenceDeviceRow>(window, "WhisperComputeRow"), "InferenceDeviceCombo");
            var automatic = Assert.IsType<InferenceDeviceChoice>(combo.SelectedItem);
            Assert.Null(automatic.Mode);
            Assert.Contains("GPU", automatic.Label);
            Assert.Null(Assert.Single(combo.GetVisualAncestors().OfType<PropertyRowControl>()).Actions);
            Assert.False(Directory.Exists(store.DirectoryPath));

            var gpu = Assert.Single(combo.Items.Cast<InferenceDeviceChoice>(), mode => mode.Mode == InferenceBackend.Gpu);
            Assert.Equal("GPU", gpu.Label);
            var computeModePath = Path.Combine(store.DirectoryPath, "compute-mode");
            Directory.CreateDirectory(computeModePath);
            SelectChoice(window, combo, gpu);
            await settings.Completion.WaitAsync(timeout);
            Assert.Same(automatic, combo.SelectedItem);
            Assert.NotNull(settings.Error);
            Directory.Delete(computeModePath);

            SelectChoice(window, combo, gpu);
            Localization.SetLanguage("zh-CN");
            Assert.Same(gpu, combo.SelectedItem);
            Assert.Equal("GPU", gpu.Label);
            await settings.Completion.WaitAsync(timeout);
            Assert.Null(settings.Error);
            Assert.Equal(McpSpeechComputeMode.GPU, store.ReadComputeMode());

            var cpu = Assert.Single(combo.Items.Cast<InferenceDeviceChoice>(), mode => mode.Mode == InferenceBackend.Cpu);
            combo.SelectedItem = automatic;
            combo.SelectedItem = cpu;
            Assert.Same(cpu, settings.SelectedMode);
            window.Close();
            await window.CloseCompletion.WaitAsync(timeout);
            Assert.False(window.IsVisible);
            Assert.Equal(McpSpeechComputeMode.CPU, store.ReadComputeMode());
        }
        finally
        {
            window.Close();
            await window.CloseCompletion.WaitAsync(timeout);
        }

        var reopened = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            reopened.ViewModel.SpeechAnalysis.Attach(environment.DirectoryPath);
            reopened.SelectPage(SettingsPage.KOUMORI);
            reopened.Show();
            var combo = UiTestActions.Find<ComboBox>(UiTestActions.Find<InferenceDeviceRow>(reopened, "WhisperComputeRow"), "InferenceDeviceCombo");
            var selected = Assert.IsType<InferenceDeviceChoice>(combo.SelectedItem);
            Assert.Equal(InferenceBackend.Cpu, selected.Mode);
        }
        finally
        {
            reopened.Close();
        }
    }

    [AvaloniaFact]
    public async Task UnavailableDevicesStayDisabledAndPreviousSelectionsSurvive()
    {
        using var environment = new UiTestEnvironment();
        var directory = environment.DirectoryPath;
        var store = new McpSpeechModelStore(directory);
        await store.SaveComputeModeAsync(McpSpeechComputeMode.GPU, CancellationToken.None);
        using var page = new SpeechAnalysisSettingsViewModel(new());
        page.Attach(directory, probe: _ => [new(InferenceBackend.Cpu, true)]);
        await page.Completion.WaitAsync(timeout);
        var whisper = page.WhisperCompute!;
        Assert.Equal(InferenceBackend.Gpu, whisper.SelectedMode.Mode);
        Assert.False(whisper.SelectedMode.IsEnabled);
        Assert.True(whisper.HasError);
        foreach (var row in page.Devices.Where(device => device != whisper))
        {
            var unavailable = row.Modes.First(mode => mode.Mode == InferenceBackend.Gpu);
            row.SelectedMode = unavailable;
            Assert.Null(row.SelectedMode.Mode);
            row.SelectedMode = row.Modes.First(mode => mode.Mode == InferenceBackend.Cpu);
        }
        page.RefreshLanguage();
        await page.Completion.WaitAsync(timeout);
        Assert.Equal(McpSpeechComputeMode.GPU, store.ReadComputeMode());
        Assert.Equal(InferenceBackend.Cpu, InferencePreferences.Read(directory, InferenceEngine.Koumori));
        Assert.Equal(InferenceBackend.Cpu, InferencePreferences.Read(directory, InferenceEngine.Speaker));
    }

    [AvaloniaFact]
    public async Task HardwareWithoutAProviderCannotBeSelectedInTheDeviceCombo()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new()) { Width = 860, Height = 700 };
        try
        {
            window.ViewModel.SpeechAnalysis.Attach(environment.DirectoryPath, probe: _ =>
                [new(InferenceBackend.Cpu, true), new(InferenceBackend.Gpu, false, "provider_unavailable")]);
            window.SelectPage(SettingsPage.KOUMORI);
            window.Show();
            await window.ViewModel.SpeechAnalysis.Completion.WaitAsync(timeout);
            var row = UiTestActions.Find<InferenceDeviceRow>(window, "WhisperComputeRow");
            var combo = UiTestActions.Find<ComboBox>(row, "InferenceDeviceCombo");
            var initial = combo.SelectedItem;
            combo.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            combo.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            foreach (var index in new[] { 1, 2 })
            {
                var unavailable = Assert.IsType<ComboBoxItem>(combo.ContainerFromIndex(index));
                Assert.False(unavailable.IsEnabled);
                Assert.True(ToolTip.GetShowOnDisabled(unavailable));
                Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(ToolTip.GetTip(unavailable))));
                ClickCenter(unavailable);
                Assert.Same(initial, combo.SelectedItem);
            }
            combo.IsDropDownOpen = false;
            combo.Focus();
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(Assert.IsType<InferenceDeviceChoice>(combo.SelectedItem).IsEnabled);
        }
        finally
        {
            window.Close();
            await window.CloseCompletion.WaitAsync(timeout);
        }
    }

    private static Button ModelButton(Window dialog, string name, string id)
    {
        dialog.UpdateLayout();
        return Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button =>
            button.Name == name && button.CommandParameter is SpeechModelEntry item && item.Id == id);
    }

    private static void SelectChoice(Window window, ComboBox combo, object choice)
    {
        combo.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        ClickCenter(combo);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.True(combo.IsDropDownOpen);

        var item = Assert.IsType<ComboBoxItem>(combo.ContainerFromIndex(combo.Items.IndexOf(choice)));
        ClickCenter(item);
    }

    private static void ClickCenter(Control control)
    {
        var root = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(control));
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
        root.MouseDown(point, MouseButton.Left);
        root.MouseUp(point, MouseButton.Left);
    }
}

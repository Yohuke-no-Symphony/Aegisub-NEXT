using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Mcp;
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
    [AvaloniaFact]
    public void EmptySettingsOpenAnIndependentModelDownloadDialog()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            window.ViewModel.Mcp.Attach(null, environment.DirectoryPath);
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var installed = UiTestActions.Find<ComboBox>(window, "McpSpeechModelCombo");
            Assert.Empty(installed.Items);
            Assert.Null(installed.SelectedItem);
            Assert.False(installed.IsEnabled);
            Assert.Equal("No transcription models installed", installed.PlaceholderText);

            var opener = UiTestActions.Find<Button>(window, "McpSpeechOpenDownloadDialog");
            Assert.IsType<MaterialIcon>(opener.Content);
            Assert.Equal(opener.Bounds.Width, opener.Bounds.Height);
            Assert.Equal("Manage transcription models", AutomationProperties.GetName(opener));
            Assert.Equal("Manage transcription models", ToolTip.GetTip(opener));
            UiTestActions.Click(window, opener);
            var dialog = Assert.Single(window.OwnedWindows.OfType<McpSpeechModelDownloadDialog>());
            var tabs = UiTestActions.Find<TabControl>(dialog, "McpSpeechModelTabs");
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.Equal("Installed", Assert.IsType<TabItem>(tabs.Items[0]).Header);
            Assert.Equal("Available", Assert.IsType<TabItem>(tabs.Items[1]).Header);
            var catalog = UiTestActions.Find<ListBox>(dialog, "McpSpeechDownloadModelList");
            var all = UiTestActions.Find<CheckBox>(dialog, "McpSpeechShowAllModels");
            Assert.Equal(McpSpeechModelCatalog.Models.Count(model => model.Featured), catalog.Items.Count);
            Assert.Equal(McpSpeechModelCatalog.Default, Assert.IsType<McpSpeechModelChoice>(catalog.SelectedItem).Model);

            UiTestActions.Click(dialog, "McpSpeechShowAllModels");
            Assert.True(all.IsChecked);
            Assert.Equal(McpSpeechModelCatalog.Models.Count, catalog.Items.Count);
            var catalogScroll = Assert.Single(catalog.GetVisualDescendants().OfType<ScrollViewer>());
            AssertListTracksWindowHeight(dialog, catalogScroll);
            Assert.True(catalogScroll.Extent.Height > catalogScroll.Viewport.Height);
            var large = Assert.Single(catalog.Items.Cast<McpSpeechModelChoice>(), item => item.Model.Id == "large-v3");
            catalog.ScrollIntoView(large);
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            ClickCenter(Assert.IsType<ListBoxItem>(catalog.ContainerFromItem(large)));
            Assert.Same(large, catalog.SelectedItem);

            Localization.SetLanguage("zh-CN");
            Assert.Same(large, catalog.SelectedItem);
            Assert.Equal("显示全部模型", all.Content);
            Assert.Equal("管理转写模型", dialog.Title);
            Assert.Equal("已安装", Assert.IsType<TabItem>(tabs.Items[0]).Header);
            Assert.Equal("可安装", Assert.IsType<TabItem>(tabs.Items[1]).Header);
            var import = UiTestActions.Find<Button>(dialog, "McpSpeechImportModel");
            var download = UiTestActions.Find<Button>(dialog, "McpSpeechDownloadModel");
            Assert.Equal("导入", Assert.IsType<IconText>(import.Content).Text);
            Assert.Equal("下载", Assert.IsType<IconText>(download.Content).Text);
            Assert.True(download.IsEnabled);
            Assert.Equal("尚未安装转写模型", installed.PlaceholderText);
            Assert.Null(installed.SelectedItem);

            UiTestActions.Click(dialog, "McpSpeechCancelDownload");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            Assert.True(UiTestActions.Find<Button>(window, "McpSpeechOpenDownloadDialog").IsEnabled);
            Assert.False(Directory.Exists(new McpSpeechModelStore(environment.DirectoryPath).DirectoryPath));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RevealButtonOpensTheModelDirectoryAndReportsLaunchFailure()
    {
        using var environment = new UiTestEnvironment();
        using var model = new McpSpeechModelSettingsViewModel(environment.DirectoryPath);
        var directoryPath = new McpSpeechModelStore(environment.DirectoryPath).DirectoryPath;
        var revealedDirectories = new List<string>();
        var owner = new Window();
        var dialog = new McpSpeechModelDownloadDialog(model, directory =>
        {
            revealedDirectories.Add(directory.FullName);
            return Task.FromResult(revealedDirectories.Count > 1);
        }) { Width = 420 };
        try
        {
            owner.Show();
            Assert.True(model.TryOpenDownloadDialog());
            var showing = dialog.ShowDialog(owner);
            var reveal = UiTestActions.Find<Button>(dialog, "McpSpeechRevealModelDirectory");
            var close = UiTestActions.Find<Button>(dialog, "McpSpeechCancelDownload");
            var error = UiTestActions.Find<TextBlock>(dialog, "McpSpeechRevealError");
            var expectedLabel = OperatingSystem.IsMacOS() ? "Reveal in Finder"
                : OperatingSystem.IsWindows() ? "Reveal in Explorer" : "Reveal in File Manager";
            Assert.Equal(expectedLabel, reveal.Content);
            Assert.Equal(close.Bounds.Height, reveal.Bounds.Height);
            Assert.Equal(close.Bounds.Center.Y, reveal.Bounds.Center.Y);
            Assert.True(reveal.Bounds.Right < close.Bounds.Left);
            Assert.False(Directory.Exists(directoryPath));
            Assert.False(error.IsVisible);

            UiTestActions.Click(dialog, reveal);
            Assert.Equal(directoryPath, Assert.Single(revealedDirectories));
            Assert.True(Directory.Exists(directoryPath));
            Assert.True(error.IsVisible);

            Localization.SetLanguage("zh-CN");
            var expectedChineseLabel = OperatingSystem.IsMacOS() ? "在访达中显示"
                : OperatingSystem.IsWindows() ? "在资源管理器中显示" : "在文件管理器中显示";
            Assert.Equal(expectedChineseLabel, reveal.Content);
            Assert.Equal("无法打开模型目录。", error.Text);

            UiTestActions.Click(dialog, reveal);
            Assert.Equal(new[] { directoryPath, directoryPath }, revealedDirectories);
            Assert.False(error.IsVisible);
            dialog.Close();
            await showing.WaitAsync(TimeSpan.FromSeconds(5));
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
            window.ViewModel.Mcp.Attach(null, environment.DirectoryPath);
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var installed = UiTestActions.Find<ComboBox>(window, "McpSpeechModelCombo");
            Assert.Equal(2, installed.Items.Count);
            Assert.Equal(existing, Assert.IsType<McpSpeechModelChoice>(installed.SelectedItem).Model);
            var model = window.ViewModel.Mcp.SpeechModel!;
            Assert.Null(model.ActivateCommand.ExecutionTask);

            SelectModel(window, installed, imported);
            await model.ActivateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(imported, store.ReadActiveModel());
            Assert.Equal(imported, Assert.IsType<McpSpeechModelChoice>(installed.SelectedItem).Model);

            SelectModel(window, installed, existing);
            await model.ActivateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(imported, store.ReadActiveModel());
            Assert.Equal(imported, Assert.IsType<McpSpeechModelChoice>(installed.SelectedItem).Model);
            Assert.Equal(Localization.Get("Settings.McpSpeechInvalidModel"), model.Error);

            UiTestActions.Click(window, "McpSpeechOpenDownloadDialog");
            var dialog = Assert.Single(window.OwnedWindows.OfType<McpSpeechModelDownloadDialog>());
            var tabs = UiTestActions.Find<TabControl>(dialog, "McpSpeechModelTabs");
            Assert.Equal(0, tabs.SelectedIndex);
            var rows = UiTestActions.Find<ItemsControl>(dialog, "McpSpeechInstalledModels");
            var installedScroll = Assert.Single(rows.GetVisualAncestors().OfType<ScrollViewer>());
            AssertListTracksWindowHeight(dialog, installedScroll);
            var localAction = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button =>
                button.Name == "McpSpeechUninstallModel" &&
                button.CommandParameter is McpSpeechModelChoice choice && choice.Model.Id == imported.Id);
            Assert.IsType<MaterialIcon>(localAction.Content);
            Assert.Equal(localAction.Bounds.Width, localAction.Bounds.Height);
            Assert.Equal("Uninstall", ToolTip.GetTip(localAction));
            Assert.Equal("Uninstall", AutomationProperties.GetName(localAction));
            UiTestActions.Click(dialog, localAction);
            var confirmation = Assert.Single(dialog.OwnedWindows.OfType<McpSpeechModelUninstallDialog>());
            var message = UiTestActions.Find<TextBlock>(confirmation, "McpSpeechUninstallMessage");
            Assert.Contains(imported.DisplayName, message.Text);
            Assert.True(store.IsPresent(imported));
            var cancel = UiTestActions.Find<Button>(confirmation, "McpSpeechCancelUninstall");
            Assert.True(cancel.IsDefault);
            Assert.True(cancel.IsCancel);
            Localization.SetLanguage("zh-CN");
            Assert.Equal("卸载转写模型", confirmation.Title);
            Assert.Contains(imported.DisplayName, message.Text);
            Assert.Equal("取消", cancel.Content);
            Localization.SetLanguage("en-US");
            UiTestActions.Click(confirmation, cancel);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(dialog.OwnedWindows);
            Assert.Null(model.UninstallCommand.ExecutionTask);
            Assert.Equal(imported, store.ReadActiveModel());

            UiTestActions.Click(dialog, localAction);
            Assert.Single(dialog.OwnedWindows.OfType<McpSpeechModelUninstallDialog>()).Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(model.UninstallCommand.ExecutionTask);
            Assert.True(store.IsPresent(imported));

            UiTestActions.Click(dialog, localAction);
            confirmation = Assert.Single(dialog.OwnedWindows.OfType<McpSpeechModelUninstallDialog>());
            UiTestActions.Click(confirmation, "McpSpeechConfirmUninstall");
            Dispatcher.UIThread.RunJobs();
            await model.UninstallCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();

            Assert.False(store.IsPresent(imported));
            Assert.False(File.Exists(Path.Combine(store.DirectoryPath, imported.Id + ".json")));
            Assert.True(store.IsPresent(existing));
            Assert.Null(store.ReadActiveModel());
            Assert.Null(installed.SelectedItem);
            Assert.Equal(existing, Assert.IsType<McpSpeechModelChoice>(Assert.Single(installed.Items)).Model);
            Assert.True(dialog.IsVisible);

            tabs.SelectedIndex = 1;
            var catalog = UiTestActions.Find<ListBox>(dialog, "McpSpeechDownloadModelList");
            Assert.DoesNotContain(catalog.Items.Cast<McpSpeechModelChoice>(), choice => choice.Model == existing);
            UiTestActions.Click(dialog, "McpSpeechCancelDownload");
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
        var timeout = TimeSpan.FromSeconds(5);
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            window.ViewModel.Mcp.Attach(null, environment.DirectoryPath);
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var settings = Assert.IsType<McpSpeechModelSettingsViewModel>(window.ViewModel.Mcp.SpeechModel);
            var combo = UiTestActions.Find<ComboBox>(window, "McpSpeechComputeModeCombo");
            var automatic = Assert.IsType<McpSpeechComputeModeChoice>(combo.SelectedItem);
            Assert.Equal(McpSpeechComputeMode.AUTO, automatic.Mode);
            Assert.Null(Assert.Single(combo.GetVisualAncestors().OfType<PropertyRowControl>()).Actions);
            Assert.Equal(UiTestActions.Find<ComboBox>(window, "McpSpeechModelCombo").Bounds.Width, combo.Bounds.Width);
            Assert.False(Directory.Exists(store.DirectoryPath));

            var gpu = Assert.Single(combo.Items.Cast<McpSpeechComputeModeChoice>(), mode => mode.Mode == McpSpeechComputeMode.GPU);
            Assert.Equal("GPU only", gpu.Label);
            var computeModePath = Path.Combine(store.DirectoryPath, "compute-mode");
            Directory.CreateDirectory(computeModePath);
            SelectChoice(window, combo, gpu);
            await settings.ComputeModeSaveCompletion.WaitAsync(timeout);
            Assert.Same(automatic, combo.SelectedItem);
            Assert.NotNull(settings.ComputeModeError);
            Directory.Delete(computeModePath);

            SelectChoice(window, combo, gpu);
            Localization.SetLanguage("zh-CN");
            Assert.Same(gpu, combo.SelectedItem);
            Assert.Equal("仅 GPU", gpu.Label);
            await settings.ComputeModeSaveCompletion.WaitAsync(timeout);
            Assert.Null(settings.ComputeModeError);
            Assert.Equal(McpSpeechComputeMode.GPU, store.ReadComputeMode());

            var cpu = Assert.Single(combo.Items.Cast<McpSpeechComputeModeChoice>(), mode => mode.Mode == McpSpeechComputeMode.CPU);
            combo.SelectedItem = automatic;
            combo.SelectedItem = cpu;
            Assert.Same(cpu, settings.SelectedComputeMode);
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
            reopened.ViewModel.Mcp.Attach(null, environment.DirectoryPath);
            reopened.SelectPage(SettingsPage.MCP);
            reopened.Show();
            Dispatcher.UIThread.RunJobs();

            var combo = UiTestActions.Find<ComboBox>(reopened, "McpSpeechComputeModeCombo");
            var selected = Assert.IsType<McpSpeechComputeModeChoice>(combo.SelectedItem);
            Assert.Equal(McpSpeechComputeMode.CPU, selected.Mode);
        }
        finally
        {
            reopened.Close();
        }
    }

    private static void AssertListTracksWindowHeight(Window dialog, ScrollViewer scroll)
    {
        var close = UiTestActions.Find<Button>(dialog, "McpSpeechCancelDownload");
        dialog.SizeToContent = SizeToContent.Manual;
        var shortViewport = Resize(320);
        var shortWindow = dialog.ClientSize.Height;
        Assert.True(shortViewport > 0);

        var tallViewport = Resize(620);
        Assert.True(dialog.ClientSize.Height > shortWindow);
        Assert.Equal(dialog.ClientSize.Height - shortWindow, tallViewport - shortViewport, 1);
        var listBottom = scroll.TranslatePoint(new(0, scroll.Bounds.Height), dialog)!.Value.Y;
        var closeTop = close.TranslatePoint(default, dialog)!.Value.Y;
        Assert.InRange(closeTop - listBottom, 0, 16);

        Assert.Equal(shortViewport, Resize(320), 1);

        double Resize(double height)
        {
            dialog.Height = height;
            dialog.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            return scroll.Viewport.Height;
        }
    }

    private static void SelectModel(Window window, ComboBox combo, McpSpeechModel model)
    {
        var choice = Assert.Single(combo.Items.Cast<McpSpeechModelChoice>(), item => item.Model.Id == model.Id);
        SelectChoice(window, combo, choice);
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

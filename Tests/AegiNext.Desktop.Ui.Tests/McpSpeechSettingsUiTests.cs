using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Mcp;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class McpSpeechSettingsUiTests
{
    [AvaloniaFact]
    public void ExtendedModelListAndLanguageChangesKeepTheDraftSeparateFromTheActiveModel()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        try
        {
            window.ViewModel.Mcp.Attach(null, environment.DirectoryPath);
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var combo = UiTestActions.Find<ComboBox>(window, "McpSpeechModelCombo");
            var all = UiTestActions.Find<CheckBox>(window, "McpSpeechShowAllModels");
            var active = UiTestActions.Find<TextBlock>(window, "McpSpeechActiveModel");
            var selected = Assert.IsType<McpSpeechModelChoice>(combo.SelectedItem);
            Assert.Equal(McpSpeechModelCatalog.Default, selected.Model);
            Assert.Equal(6, combo.Items.Count);
            Assert.Equal("No transcription model is active", active.Text);

            UiTestActions.Click(window, "McpSpeechShowAllModels");
            Assert.True(all.IsChecked);
            Assert.Equal(McpSpeechModelCatalog.Models.Count, combo.Items.Count);
            var large = Assert.Single(combo.Items.Cast<McpSpeechModelChoice>(), item => item.Model.Id == "large-v3");
            combo.SelectedItem = large;
            Assert.Same(large, window.ViewModel.Mcp.SpeechModel!.SelectedModel);

            Localization.SetLanguage("zh-CN");
            Assert.Same(large, combo.SelectedItem);
            Assert.Equal("显示全部模型", all.Content);
            Assert.Equal("尚未启用转写模型", active.Text);
            Assert.False(Directory.Exists(new McpSpeechModelStore(environment.DirectoryPath).DirectoryPath));
        }
        finally
        {
            window.Close();
        }
    }
}

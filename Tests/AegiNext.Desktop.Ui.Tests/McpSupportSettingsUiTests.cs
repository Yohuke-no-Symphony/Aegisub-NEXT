using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Mcp.Protocol;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class McpSupportSettingsUiTests
{
    [AvaloniaFact]
    public async Task SwitchAppliesImmediatelyAndRestoresTheSavedStateIfEnablingFails()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        var model = window.ViewModel.Mcp;
        var preferences = new McpPreferences(17871, "Keep pauses.");
        var firstSave = new TaskCompletionSource<McpServiceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSave = new TaskCompletionSource<McpServiceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        List<McpPreferencesChange> changes = [];
        try
        {
            model.ReadInstallations = () => [];
            model.ReadStatusAsync = _ => Task.FromResult(new McpServiceStatus(preferences, preferences.Enabled, null, []));
            model.SavePreferencesAsync = (change, token) =>
            {
                changes.Add(change);
                return (changes.Count == 1 ? firstSave : secondSave).Task.WaitAsync(token);
            };
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            await model.RefreshCommand.ExecuteAsync(null);

            var toggle = UiTestActions.Find<ToggleSwitch>(window, "McpSupportSwitch");
            var port = UiTestActions.Find<NumericDraftInput>(window, "McpPortInput");
            var endpoint = UiTestActions.Find<SelectableTextBlock>(window, "McpEndpoint");
            var timing = UiTestActions.Find<TextBox>(window, "McpTimingRequirementsInput");
            var resize = UiTestActions.Find<Border>(window, "McpTimingRequirementsResize");
            var clients = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => button.Command == model.RefreshCommand);
            Assert.Equal(preferences.Endpoint, endpoint.Text);
            Assert.True(endpoint.TranslatePoint(default, window)!.Value.Y < port.TranslatePoint(default, window)!.Value.Y);
            Assert.True(port.TranslatePoint(new(0, port.Bounds.Height), window)!.Value.Y < timing.TranslatePoint(default, window)!.Value.Y);
            Assert.True(resize.TranslatePoint(new(0, resize.Bounds.Height), window)!.Value.Y < clients.TranslatePoint(default, window)!.Value.Y);
            Assert.Equal(preferences.TimingRequirements, timing.Text);
            var indicator = UiTestActions.Find<Avalonia.Controls.Shapes.Ellipse>(window, "ListeningIndicator");
            Assert.True(indicator.IsVisible);
            string? copied = null;
            model.WriteClipboardAsync = text =>
            {
                copied = text;
                return Task.CompletedTask;
            };
            UiTestActions.Click(window, "McpCopyEndpointButton");
            Assert.Equal(preferences.Endpoint, copied);
            var track = toggle.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "SwitchKnobBounds");
            var trackRight = track.TranslatePoint(new(track.Bounds.Width, 0), window)!.Value.X;
            var portRight = port.TranslatePoint(new(port.Bounds.Width, 0), window)!.Value.X;
            Assert.Equal(portRight, trackRight, precision: 1);
            Assert.True(toggle.IsChecked);
            Assert.True(toggle.IsEffectivelyEnabled);
            foreach (var language in new[] { "en-US", "ja-JP", "zh-CN" })
            {
                Localization.SetLanguage(language);
                Assert.Equal(Localization.Get("Settings.McpEnableSupport"), AutomationProperties.GetName(toggle));
            }
            Assert.Empty(changes);

            UiTestActions.Click(window, toggle);
            var disabled = preferences with { Enabled = false };
            Assert.Equal(new McpPreferencesChange(preferences, disabled), Assert.Single(changes));
            Assert.False(toggle.IsEffectivelyEnabled);
            preferences = disabled;
            firstSave.SetResult(new(disabled, false, null, []));
            await model.FlushPendingSettingsAsync();

            Assert.False(toggle.IsChecked);
            Assert.False(indicator.IsVisible);
            Assert.True(toggle.IsEffectivelyEnabled);
            Assert.Equal(Localization.Get("Settings.McpDisabled"), model.ServiceState);

            UiTestActions.Click(window, toggle);
            Assert.Equal(2, changes.Count);
            Assert.Equal(new McpPreferencesChange(disabled, disabled with { Enabled = true }), changes[1]);
            secondSave.SetException(new McpOperationException("port_unavailable", "Test port is in use."));
            await model.FlushPendingSettingsAsync();

            Assert.False(toggle.IsChecked);
            Assert.False(indicator.IsVisible);
            Assert.True(toggle.IsEffectivelyEnabled);
            Assert.Equal(Localization.Get("Settings.McpDisabled"), model.ServiceState);
            Assert.Equal(Localization.Format("Settings.McpFailed", "Test port is in use."), model.Error);
        }
        finally
        {
            firstSave.TrySetCanceled();
            secondSave.TrySetCanceled();
            await model.FlushPendingSettingsAsync();
            window.Close();
        }
    }
}

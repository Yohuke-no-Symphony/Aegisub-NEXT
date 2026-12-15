using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Mcp;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class McpHarnessSkillUiTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    [AvaloniaFact]
    public async Task DetectedClientInstallsWhileServiceIsUnavailableAndConfirmsReplacement()
    {
        using var environment = new UiTestEnvironment();
        var codex = Path.Combine(environment.DirectoryPath, ".codex", "skills");
        var claude = Path.Combine(environment.DirectoryPath, ".claude", "skills");
        var target = Path.Combine(codex, "aeginext-mcp", "SKILL.md");
        var legacyDirectory = Path.Combine(environment.DirectoryPath, ".agents", "skills");
        await McpHarnessSkillInstaller.InstallAsync(legacyDirectory, null, TestContext.Current.CancellationToken);
        var legacySkill = Path.Combine(legacyDirectory, "aeginext-mcp", "SKILL.md");
        var legacyWriteTime = File.GetLastWriteTimeUtc(legacySkill);
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        var model = window.ViewModel.Mcp;
        var statusStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingStatus = new TaskCompletionSource<McpServiceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmation = new TaskCompletionSource<CommonMessageBox>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogs = new WindowWorkbenchDialogService(window,
            registerWindow: dialog => confirmation.TrySetResult(Assert.IsType<CommonMessageBox>(dialog)));
        try
        {
            model.Attach(null, environment.DirectoryPath);
            model.ConfirmSkillReplacementAsync = dialogs.ConfirmMcpSkillReplacementAsync;
            model.ReadInstallations = () => McpHarnessDiscovery.Read(environment.DirectoryPath, environment.DirectoryPath, _ => null)
                .Where(installation => installation.Kind is McpHarnessKind.CODEX or McpHarnessKind.CLAUDE_CODE)
                .Select(installation => installation with { Installed = installation.Kind == McpHarnessKind.CODEX })
                .ToArray();
            model.ReadStatusAsync = token =>
            {
                statusStarted.TrySetResult();
                return pendingStatus.Task.WaitAsync(token);
            };
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            await statusStarted.Task.WaitAsync(timeout);

            Assert.Single(model.VisibleClients);
            Assert.True(model.HasUndetectedClients);
            UiTestActions.Click(window, "McpShowUndetectedButton");
            Assert.Equal(2, model.VisibleClients.Count);
            foreach (var (language, label) in new[]
                     {
                         ("zh-CN", "安装 Skill"), ("ja-JP", "Skill をインストール"), ("en-US", "Install Skill")
                     })
            {
                Localization.SetLanguage(language);
                var install = FindInstall(window, McpHarnessKind.CODEX);
                Assert.True(install.IsEffectivelyEnabled);
                Assert.False(FindInstall(window, McpHarnessKind.CLAUDE_CODE).IsEffectivelyEnabled);
                Assert.Equal(label, AutomationProperties.GetName(install));
                var content = Assert.IsType<IconText>(install.Content);
                Assert.Equal(label, content.Text);
                Assert.Equal("Download", content.IconKey);
                var rightEdge = install.TranslatePoint(new(install.Bounds.Width, 0), window);
                Assert.NotNull(rightEdge);
                Assert.InRange(rightEdge.Value.X, 0, window.ClientSize.Width);
            }

            Assert.False(pendingStatus.Task.IsCompleted);
            Assert.Equal(Localization.Get("Settings.McpUnavailable"), model.ServiceState);
            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.CODEX));
            await AwaitInstallAsync(model);
            Assert.Equal(Localization.Get("Settings.McpSkillInstalled"), model.Feedback);
            AssertSkillButton(window, McpHarnessKind.CODEX, "Skill installed", "Check", enabled: false);
            var bundled = await File.ReadAllTextAsync(target);
            Assert.Contains("name: aeginext-mcp", bundled, StringComparison.Ordinal);
            Assert.False(Directory.Exists(claude));

            Localization.SetLanguage("zh-CN");
            AssertSkillButton(window, McpHarnessKind.CODEX, "已安装 Skill", "Check", enabled: false);
            await File.WriteAllTextAsync(target, "Custom Skill");
            await model.RefreshCommand.ExecuteAsync(null).WaitAsync(timeout);
            AssertSkillButton(window, McpHarnessKind.CODEX, "更新 Skill", "Refresh", enabled: true);
            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.CODEX));
            var prompt = await confirmation.Task.WaitAsync(timeout);
            Assert.Same(prompt, Assert.Single(window.OwnedWindows.OfType<CommonMessageBox>()));
            var cancel = UiTestActions.Find<Button>(prompt, "MessageBoxCancelButton");
            Assert.True(cancel.IsFocused);
            Assert.Equal(target, UiTestActions.Find<SelectableTextBlock>(prompt, "MessageBoxDetail").Text);
            Localization.SetLanguage("ja-JP");
            Assert.Equal("Skill を置き換え", prompt.Title);
            prompt.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await AwaitInstallAsync(model);
            Assert.Equal("Custom Skill", await File.ReadAllTextAsync(target));
            AssertSkillButton(window, McpHarnessKind.CODEX, "Skill を更新", "Refresh", enabled: true);

            confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.CODEX));
            prompt = await confirmation.Task.WaitAsync(timeout);
            UiTestActions.Click(prompt, "MessageBoxOkButton");
            await AwaitInstallAsync(model);
            Assert.Equal(bundled, await File.ReadAllTextAsync(target));
            Assert.Equal(bundled, await File.ReadAllTextAsync(legacySkill));
            Assert.Equal(legacyWriteTime, File.GetLastWriteTimeUtc(legacySkill));
            Assert.Equal(Localization.Get("Settings.McpSkillInstalled"), model.Feedback);
            AssertSkillButton(window, McpHarnessKind.CODEX, "Skill はインストール済み", "Check", enabled: false);
            Assert.Empty(window.OwnedWindows.OfType<CommonMessageBox>());
        }
        finally
        {
            foreach (var prompt in window.OwnedWindows.OfType<CommonMessageBox>().ToArray())
            {
                prompt.Close();
            }
            window.Close();
            pendingStatus.TrySetCanceled();
            if (model.InstallSkillCommand.ExecutionTask is { } operation)
            {
                await operation.WaitAsync(timeout);
            }
        }
    }

    [AvaloniaFact]
    public async Task OnlyUnregisteredMissingClientsCollapseAndTranslatedActionsStayAligned()
    {
        using var environment = new UiTestEnvironment();
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        var model = window.ViewModel.Mcp;
        var preferences = new McpPreferences();
        var directory = Path.Combine(environment.DirectoryPath, "skills");
        var found = false;
        try
        {
            model.ReadInstallations = () =>
            [
                new(McpHarnessKind.CODEX, "codex", "ChatGPT / Codex", "codex.yml", directory, true),
                new(McpHarnessKind.DEEPSEEK_DESKTOP, "desktop", "DeepSeek Harness Desktop", "desktop.yml", directory, false),
                new(McpHarnessKind.DEEPSEEK_WEB, "cli", "DeepSeek Harness CLI / Web", "cli.yml", directory, found)
            ];
            model.ReadStatusAsync = _ => Task.FromResult(new McpServiceStatus(preferences, true, null,
                [new("desktop", preferences.Port, true)]));
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            await model.RefreshCommand.ExecuteAsync(null).WaitAsync(timeout);
            Assert.Equal(2, model.VisibleClients.Count);
            Assert.True(Assert.Single(model.VisibleClients, row => !row.CanRegister).CanRevoke);
            Assert.False(model.ShowUndetectedClients);
            foreach (var language in new[] { "ja-JP", "zh-CN", "en-US" })
            {
                Localization.SetLanguage(language);
                var installed = FindInstall(window, McpHarnessKind.CODEX);
                var registered = FindInstall(window, McpHarnessKind.DEEPSEEK_DESKTOP);
                Assert.Equal(installed.TranslatePoint(default, window)!.Value.X, registered.TranslatePoint(default, window)!.Value.X, 1);
                Assert.Equal(installed.Bounds.Height, registered.Bounds.Height);
                var actions = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                    button => button.Name == "McpClientActions" && button.IsEffectivelyVisible);
                Assert.True(actions.TranslatePoint(new(actions.Bounds.Width, 0), window)!.Value.X < window.ClientSize.Width);
                Assert.Equal(actions.Bounds.Width, actions.Bounds.Height);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(actions)));
                var menu = Assert.IsType<MenuFlyout>(actions.Flyout);
                UiTestActions.Click(window, actions);
                var revoke = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
                Assert.Equal(Localization.Get("Settings.McpRevoke"), revoke.Header);
                Assert.Same(model.RevokeCommand, revoke.Command);
                Assert.Same(actions.DataContext, revoke.CommandParameter);
                Assert.True(revoke.IsEffectivelyEnabled);
                menu.Hide();
            }

            found = true;
            await model.RefreshCommand.ExecuteAsync(null).WaitAsync(timeout);
            Assert.False(model.HasUndetectedClients);
            Assert.Equal(3, model.VisibleClients.Count);
            Assert.False(UiTestActions.Find<Button>(window, "McpShowUndetectedButton").IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ExistingAndNewCopiesUpdateBothRowsSharingASkillDirectory()
    {
        using var environment = new UiTestEnvironment();
        var directory = Path.Combine(environment.DirectoryPath, ".dsh", "skills");
        await McpHarnessSkillInstaller.InstallAsync(directory, null, TestContext.Current.CancellationToken);
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        var model = window.ViewModel.Mcp;
        var scanCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            model.Attach(null, environment.DirectoryPath);
            model.ReadInstallations = () =>
            [
                new(McpHarnessKind.DEEPSEEK_DESKTOP, "dsh-desktop", "DeepSeek Harness Desktop", "desktop.yml", directory, true),
                new(McpHarnessKind.DEEPSEEK_WEB, "dsh-web", "DeepSeek Harness CLI / Web", "web.yml", directory, true)
            ];
            model.ReadStatusAsync = _ =>
            {
                scanCompleted.TrySetResult();
                return Task.FromResult(new McpServiceStatus(new(), false, null, []));
            };
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            await scanCompleted.Task.WaitAsync(timeout);

            AssertSkillButton(window, McpHarnessKind.DEEPSEEK_DESKTOP, "Skill installed", "Check", enabled: false);
            AssertSkillButton(window, McpHarnessKind.DEEPSEEK_WEB, "Skill installed", "Check", enabled: false);

            File.Delete(Path.Combine(directory, "aeginext-mcp", "SKILL.md"));
            await model.RefreshCommand.ExecuteAsync(null).WaitAsync(timeout);
            AssertSkillButton(window, McpHarnessKind.DEEPSEEK_DESKTOP, "Install Skill", "Download", enabled: true);
            AssertSkillButton(window, McpHarnessKind.DEEPSEEK_WEB, "Install Skill", "Download", enabled: true);

            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.DEEPSEEK_DESKTOP));
            await AwaitInstallAsync(model);
            AssertSkillButton(window, McpHarnessKind.DEEPSEEK_DESKTOP, "Skill installed", "Check", enabled: false);
            AssertSkillButton(window, McpHarnessKind.DEEPSEEK_WEB, "Skill installed", "Check", enabled: false);
        }
        finally
        {
            window.Close();
            if (model.InstallSkillCommand.ExecutionTask is { } operation)
            {
                await operation.WaitAsync(timeout);
            }
        }
    }

    private static void AssertSkillButton(Window window, McpHarnessKind client, string label, string iconKey, bool enabled)
    {
        var button = FindInstall(window, client);
        var content = Assert.IsType<IconText>(button.Content);
        Assert.Equal(label, AutomationProperties.GetName(button));
        Assert.Equal(label, content.Text);
        Assert.Equal(iconKey, content.IconKey);
        Assert.Equal(enabled, button.IsEffectivelyEnabled);
    }

    private static Button FindInstall(Window window, McpHarnessKind client)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return Assert.Single(window.GetVisualDescendants().OfType<Button>(), button =>
            button.Name == "McpInstallSkillButton" && button.DataContext is McpHarnessRow row && row.Installation.Kind == client);
    }

    private static Task AwaitInstallAsync(McpSettingsViewModel model) =>
        Assert.IsAssignableFrom<Task>(model.InstallSkillCommand.ExecutionTask).WaitAsync(timeout);
}

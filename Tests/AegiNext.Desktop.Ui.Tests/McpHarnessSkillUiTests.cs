using AegiNext.Desktop.Controls.Common;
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
        var window = new SettingsWindow(new()) { Width = 860, Height = 580 };
        var model = window.ViewModel.Mcp;
        var codex = Path.Combine(environment.DirectoryPath, ".agents", "skills");
        var claude = Path.Combine(environment.DirectoryPath, ".claude", "skills");
        var target = Path.Combine(codex, "aeginext-mcp", "SKILL.md");
        var statusStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingStatus = new TaskCompletionSource<McpServiceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmation = new TaskCompletionSource<McpSkillReplacementDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogs = new WindowWorkbenchDialogService(window,
            registerWindow: dialog => confirmation.TrySetResult(Assert.IsType<McpSkillReplacementDialog>(dialog)));
        try
        {
            model.Attach(null, environment.DirectoryPath);
            model.ConfirmSkillReplacementAsync = dialogs.ConfirmMcpSkillReplacementAsync;
            model.ReadInstallations = () =>
            [
                new(McpHarnessKind.CODEX, "codex", "ChatGPT / Codex", Path.Combine(environment.DirectoryPath, "config.toml"), codex, true),
                new(McpHarnessKind.CLAUDE_CODE, "claude", "Claude Code", Path.Combine(environment.DirectoryPath, ".claude.json"), claude, false)
            ];
            model.ReadStatusAsync = token =>
            {
                statusStarted.TrySetResult();
                return pendingStatus.Task.WaitAsync(token);
            };
            window.SelectPage(SettingsPage.MCP);
            window.Show();
            await statusStarted.Task.WaitAsync(timeout);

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
                Assert.Equal(label, Assert.IsType<IconText>(install.Content).Text);
                var rightEdge = install.TranslatePoint(new(install.Bounds.Width, 0), window);
                Assert.NotNull(rightEdge);
                Assert.InRange(rightEdge.Value.X, 0, window.ClientSize.Width);
            }

            Assert.False(pendingStatus.Task.IsCompleted);
            Assert.Equal(Localization.Get("Settings.McpUnavailable"), model.ServiceState);
            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.CODEX));
            await AwaitInstallAsync(model);
            Assert.Equal(Localization.Get("Settings.McpSkillInstalled"), model.Feedback);
            var bundled = await File.ReadAllTextAsync(target);
            Assert.Contains("name: aeginext-mcp", bundled, StringComparison.Ordinal);
            Assert.False(Directory.Exists(claude));

            await File.WriteAllTextAsync(target, "Custom Skill");
            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.CODEX));
            var prompt = await confirmation.Task.WaitAsync(timeout);
            Assert.Same(prompt, Assert.Single(window.OwnedWindows.OfType<McpSkillReplacementDialog>()));
            var cancel = UiTestActions.Find<Button>(prompt, "McpSkillCancelButton");
            Assert.True(cancel.IsDefault);
            Assert.True(cancel.IsFocused);
            Assert.Equal(target, UiTestActions.Find<SelectableTextBlock>(prompt, "McpSkillTargetPath").Text);
            Localization.SetLanguage("ja-JP");
            Assert.Equal("Skill を置き換え", prompt.Title);
            prompt.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await AwaitInstallAsync(model);
            Assert.Equal("Custom Skill", await File.ReadAllTextAsync(target));

            confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            UiTestActions.Click(window, FindInstall(window, McpHarnessKind.CODEX));
            prompt = await confirmation.Task.WaitAsync(timeout);
            UiTestActions.Click(prompt, "McpSkillReplaceButton");
            await AwaitInstallAsync(model);
            Assert.Equal(bundled, await File.ReadAllTextAsync(target));
            Assert.Equal(Localization.Get("Settings.McpSkillInstalled"), model.Feedback);
            Assert.Empty(window.OwnedWindows.OfType<McpSkillReplacementDialog>());
        }
        finally
        {
            foreach (var prompt in window.OwnedWindows.OfType<McpSkillReplacementDialog>().ToArray())
            {
                prompt.Close(false);
            }
            window.Close();
            pendingStatus.TrySetCanceled();
            if (model.InstallSkillCommand.ExecutionTask is { } operation)
            {
                await operation.WaitAsync(timeout);
            }
        }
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

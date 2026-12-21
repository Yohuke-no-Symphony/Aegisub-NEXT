using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.SpeechAnalysis;
using AegiNext.Mcp.Protocol;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class WhisperEncoderSettingsUiTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(5);

    [AvaloniaFact]
    public async Task OnlyActiveWhisperRowOffersThePackageWithExplicitConfirmationAndCancelableProgress()
    {
        using var environment = new UiTestEnvironment();
        var store = new McpSpeechModelStore(environment.DirectoryPath);
        var package = PrepareModel(store);
        File.WriteAllText(store.GetPath(McpSpeechModelCatalog.Models[0]), "Inactive");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var installed = false;
        using var model = new SpeechModelManagerViewModel(store, new(environment.DirectoryPath),
            findEncoder: _ => installed ? null : package,
            installEncoder: async (target, requested, report, token) =>
            {
                Assert.Same(store, target);
                Assert.Equal(package, requested);
                report.Report(new(package.ByteLength / 2, package.ByteLength, 1000));
                if (started.TrySetResult())
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                installed = true;
            });
        var owner = new Window();
        var dialog = new SpeechModelManagerWindow(model) { Width = 720 };
        try
        {
            owner.Show();
            Assert.True(model.TryOpenDialog());
            var showing = dialog.ShowDialog(owner);
            await model.Completion.WaitAsync(timeout);
            var button = FindInstallButton(dialog);
            Assert.Equal(package.Model, Assert.IsType<SpeechModelEntry>(button.CommandParameter).Whisper);
            UiTestActions.Click(dialog, button);
            var confirmation = await UiTestActions.WaitForMessageBoxAsync(dialog);
            var message = UiTestActions.Find<SelectableTextBlock>(confirmation, "MessageBoxMessage").Text;
            Assert.Contains(package.Model.DisplayName, message);
            Assert.Contains(package.FileName, message);
            Assert.Contains(FileSizeFormatter.Format(package.ByteLength), message);
            Assert.Equal(package.Source.AbsoluteUri, UiTestActions.Find<SelectableTextBlock>(confirmation, "MessageBoxDetail").Text);
            var cancel = UiTestActions.Find<Button>(confirmation, "MessageBoxCancelButton");
            Assert.True(cancel.IsFocused);
            UiTestActions.Click(confirmation, cancel);
            Dispatcher.UIThread.RunJobs();
            Assert.False(started.Task.IsCompleted);

            UiTestActions.Click(dialog, button);
            UiTestActions.Click(await UiTestActions.WaitForMessageBoxAsync(dialog), "MessageBoxOkButton");
            await started.Task.WaitAsync(timeout);
            Assert.True(model.IsBusy);
            Assert.Equal(50, UiTestActions.Find<ProgressBar>(dialog, "SpeechModelProgress").Value);
            UiTestActions.Click(dialog, "SpeechCloseManager");
            await model.Completion.WaitAsync(timeout);
            Assert.False(installed);
            Assert.True(dialog.IsVisible);
            Assert.True(model.CanInstallEncoder);

            UiTestActions.Click(dialog, FindInstallButton(dialog));
            UiTestActions.Click(await UiTestActions.WaitForMessageBoxAsync(dialog), "MessageBoxOkButton");
            Dispatcher.UIThread.RunJobs();
            await model.Completion.WaitAsync(timeout);
            Assert.True(installed);
            Assert.False(model.CanInstallEncoder);
            dialog.Close();
            await showing.WaitAsync(timeout);
        }
        finally
        {
            model.Cancel();
            await model.Completion.WaitAsync(timeout);
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task SwitchingModelsInvalidatesThePackagePreviouslyOfferedForDownload()
    {
        using var environment = new UiTestEnvironment();
        var store = new McpSpeechModelStore(environment.DirectoryPath);
        var package = PrepareModel(store);
        var bytes = "Local Whisper"u8.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var local = new McpSpeechModel(McpSpeechModel.LOCAL_PREFIX + hash, "Custom", bytes.Length, hash);
        File.WriteAllBytes(store.GetPath(local), bytes);
        File.WriteAllBytes(Path.Combine(store.DirectoryPath, local.Id + ".json"), JsonSerializer.SerializeToUtf8Bytes(local, McpJson.Options));
        using var model = new SpeechModelManagerViewModel(store, new(environment.DirectoryPath),
            findEncoder: _ => package, installEncoder: (_, _, _, _) => throw new InvalidOperationException());
        Assert.True(model.TryOpenDialog());
        await model.Completion.WaitAsync(timeout);
        var active = Assert.Single(model.VisibleModels, item => item.IsActive);
        Assert.Equal(package, model.EncoderFor(active));
        var other = Assert.Single(model.VisibleModels, item => item.Whisper == local);
        Assert.Null(model.EncoderFor(other));
        Assert.True(await model.ActivateAsync(other).WaitAsync(timeout));
        Assert.False(model.CanInstallEncoder);
        Assert.False(await model.InstallEncoderAsync(active, package));
        model.CloseDialog();
    }

    private static WhisperAccelerationPackage PrepareModel(McpSpeechModelStore store)
    {
        Directory.CreateDirectory(store.DirectoryPath);
        var model = McpSpeechModelCatalog.Default;
        File.WriteAllText(store.GetPath(model), "Installed");
        return new(model, McpWhisperEncoder.COREML, "encoder.zip", new("https://example.test/models/encoder.zip"), 2_000_000, new string('0', 64));
    }

    private static Button FindInstallButton(SpeechModelManagerWindow dialog)
    {
        Dispatcher.UIThread.RunJobs();
        dialog.UpdateLayout();
        return Assert.Single(dialog.GetVisualDescendants().OfType<Button>(),
            button => button.Name == "SpeechInstallEncoder" && button.IsEffectivelyVisible);
    }
}

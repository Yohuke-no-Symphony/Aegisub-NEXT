using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.EffectLibrary.Voices;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using AegiNext.Media.Probing;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class VoiceLibraryUiTests
{
    [AvaloniaFact]
    public async Task ProjectFreeLibraryShowsMigratedRolesAndRequiresConfirmationToRemoveTheLastSample()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var role = new ProjectSpeaker { Name = "独讲 A", Color = "#6C9BDD" };
        var legacy = new SpeakerVoiceLibrary(Path.Combine(environment.DirectoryPath, "speakers"));
        var token = TestContext.Current.CancellationToken;
        await legacy.RegisterAsync(role, CreateWave(environment.DirectoryPath, "first.wav", 0.11f), token);
        await legacy.RegisterAsync(role, CreateWave(environment.DirectoryPath, "second.wav", 0.23f), token);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var dialogs = new StartupTestDialogService();
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            var model = window.ViewModel.Voices;
            Assert.Equal(EffectLibraryPage.VOICES, window.CurrentPage);
            Assert.True(UiTestActions.Find<VoiceLibraryView>(window, "VoicesView").IsEffectivelyVisible);
            Assert.Equal(role, model.SelectedRole!.Speaker);
            Assert.Equal(2, model.Samples.Count);
            Assert.True(model.AuditionCommand.CanExecute(model.Samples[0]));
            var search = UiTestActions.Find<TextBox>(window, "VoiceSearch");
            search.Text = "different name";
            Assert.Empty(model.Roles);
            Assert.Equal(role.Name, model.SelectedName);
            model.ClearSearchCommand.Execute(null);
            Assert.Equal(role, model.SelectedRole!.Speaker);
            Localization.SetLanguage("zh-CN");
            Assert.Equal("角色声库", window.ViewModel.PageTitle);
            Assert.EndsWith(" 秒", model.Samples[0].Duration, StringComparison.Ordinal);
            model.NewRoleName = "新角色";
            Assert.True(model.CreateCommand.CanExecute(VoiceSampleSource.FILE));
            Assert.False(model.CreateCommand.CanExecute(VoiceSampleSource.RANGE));
            Assert.False(model.AddSampleCommand.CanExecute(VoiceSampleSource.UTTERANCE));

            dialogs.ConfirmVoiceDeletion = true;
            await model.RemoveSampleCommand.ExecuteAsync(model.Samples[0]);
            var last = Assert.Single(model.Samples);
            Assert.Equal("EffectLibrary.VoiceRemoveSampleConfirm", dialogs.VoiceDeletionMessageKey);
            dialogs.ConfirmVoiceDeletion = false;
            await model.RemoveSampleCommand.ExecuteAsync(last);
            Assert.Single(model.Samples);
            Assert.Equal("EffectLibrary.VoiceRemoveFinalSampleConfirm", dialogs.VoiceDeletionMessageKey);
            dialogs.ConfirmVoiceDeletion = true;
            await model.RemoveSampleCommand.ExecuteAsync(last);
            Assert.Empty(context.EffectLibrary.Snapshot.Voices);
            Assert.Empty(model.Samples);
            Assert.False(model.HasSelection);
            Assert.Equal(role, Assert.Single(legacy.ReadProfiles()));
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task FileEnrollmentCreatesACharacterAndItsFirstSampleWithoutAProject()
    {
        try
        {
            MediaToolchain.ResolveFfmpeg();
        }
        catch (FileNotFoundException)
        {
            Assert.Skip("File enrollment requires the local FFmpeg toolchain.");
        }

        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var path = CreateWave(environment.DirectoryPath, "solo.wav", 0.21f);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var dialogs = new StartupTestDialogService { OpenPath = path };
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var model = coordinator.Window!.ViewModel.Voices;
            model.NewRoleName = "Solo";
            await model.CreateCommand.ExecuteAsync(VoiceSampleSource.FILE).WaitAsync(TestContext.Current.CancellationToken);
            Assert.Null(model.Error);
            var saved = Assert.Single(context.EffectLibrary.Snapshot.Voices);
            Assert.Equal("Solo", saved.Speaker.Name);
            Assert.Equal(new MediaTime(3), Assert.Single(saved.Samples).Duration);
            Assert.Equal(saved.Speaker.Id, model.SelectedRole!.Speaker.Id);
            Assert.Empty(model.NewRoleName);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, ".aegivoice")]
    [InlineData(EffectLibraryExportFormat.PACKAGE, ".aegilibrary")]
    public async Task VoicePageExportsSavedAudioAndTheStandardImportPreviewRestoresIt(EffectLibraryExportFormat format, string extension)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var token = TestContext.Current.CancellationToken;
        var role = new ProjectSpeaker { Name = "Portable role" };
        var wav = CreateWave(environment.DirectoryPath, "sample.wav", 0.15f);
        await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RegisterVoiceSampleAsync(role, wav, cancellationToken: token));
        await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new SubtitleStylePreset(Guid.NewGuid(), "Portable style", new())));
        var clip = Assert.Single(Assert.Single(context.EffectLibrary.Snapshot.Voices).Samples);
        var path = Path.Combine(environment.DirectoryPath, "portable" + extension);
        var dialogs = new StartupTestDialogService { SavePath = path };
        dialogs.ExportDialogHandler = async (snapshot, exportAsync, cancellationToken) =>
        {
            using var selection = new EffectLibraryExportDialogViewModel(snapshot,
                (request, exportToken) => exportAsync(request, dialogs, exportToken), cancellationToken);
            var voice = Assert.Single(selection.Roots.SelectMany(node => node.Children), node => node.Voice is not null);
            Assert.False(voice.IsChecked);
            voice.IsChecked = true;
            Assert.DoesNotContain(selection.ExportFormats, choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            selection.SelectedFormat = format;
            if (format == EffectLibraryExportFormat.PACKAGE)
            {
                selection.StyleRoot.IsChecked = true;
                selection.ExcludeFonts = true;
            }
            await selection.ExportSelectedCommand.ExecuteAsync(null);
            Assert.Null(selection.Error);
            return selection.WasExported;
        };
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            UiTestActions.Click(window, "ExportVoicesButton");
            await window.ViewModel.Voices.ExportCommand.ExecutionTask!.WaitAsync(token);
            Assert.Equal(extension, dialogs.SaveExtension);
            Assert.True(File.Exists(path), window.ViewModel.Voices.Error);
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RemoveVoiceAsync(role.Id, token));
            Assert.Empty(window.ViewModel.Voices.Roles);
            var plan = await context.AnalyzeEffectLibraryImportAsync([path], token);
            Assert.Equal(EffectLibraryImportStatus.NEW, Assert.Single(plan.Rows, row => row.Kind == EffectLibraryItemKind.VOICE).Status);
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibraryTransfer.CommitImportAsync(
                plan, new Dictionary<int, EffectLibraryImportDecision>(), cancellationToken: token));
            var restored = Assert.Single(context.EffectLibrary.Snapshot.Voices);
            Assert.Equal(role, restored.Speaker);
            var restoredClip = Assert.Single(restored.Samples);
            Assert.Equal(clip.Sha256, restoredClip.Sha256);
            Assert.Equal(clip.WavData.ToArray(), restoredClip.WavData.ToArray());
            Assert.Equal(role, window.ViewModel.Voices.SelectedRole!.Speaker);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    private static string CreateWave(string directory, string filename, float peak)
    {
        var path = Path.Combine(directory, filename);
        var samples = new float[3 * SpeakerWaveFile.SAMPLE_RATE];
        samples[16] = peak;
        SpeakerWaveFile.Write(path, samples);
        return path;
    }
}

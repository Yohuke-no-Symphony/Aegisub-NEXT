using Avalonia;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.EffectLibrary.Voices;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using AegiNext.Media.Audio;
using AegiNext.Media.Probing;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class VoiceLibraryUiTests
{
    [AvaloniaFact]
    public async Task ProjectFreeLibraryShowsMigratedRolesAndDeletesTheLastSampleWithoutDeletingTheRole()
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
            var createButton = UiTestActions.Find<Button>(window, "VoiceCreateRole");
            var sampleButton = UiTestActions.Find<Button>(window.TitleBar, "VoiceAddSample");
            var browser = UiTestActions.Find<LibraryBrowser>(UiTestActions.Find<VoiceLibraryView>(window, "VoicesView"), "Browser");
            Assert.True(createButton.IsEffectivelyVisible && sampleButton.IsEffectivelyVisible);
            Assert.True(createButton.TranslatePoint(default, window)!.Value.Y > sampleButton.TranslatePoint(default, window)!.Value.Y);
            Assert.True(UiTestActions.Find<ListBox>(window, "VoiceRoles").AutoScrollToSelectedItem);
            Assert.Equal(role, model.SelectedRole!.Speaker);
            Assert.Equal(2, model.Samples.Count);
            Assert.True(model.AuditionCommand.CanExecute(model.Samples[0]));
            var search = UiTestActions.Find<TextBox>(browser, "ResourceSearch");
            search.Text = "different name";
            Assert.Empty(model.Roles);
            Assert.Equal(role.Name, model.SelectedName);
            model.ClearSearchCommand.Execute(null);
            Assert.Equal(role, model.SelectedRole!.Speaker);
            Localization.SetLanguage("zh-CN");
            Assert.Equal("角色声库", window.ViewModel.PageTitle);
            Assert.EndsWith(" 秒", model.Samples[0].Duration, StringComparison.Ordinal);
            Assert.True(model.CreateCommand.CanExecute(null));
            Assert.False(model.AddSampleCommand.CanExecute(VoiceSampleSource.RANGE));
            Assert.False(model.AddSampleCommand.CanExecute(VoiceSampleSource.UTTERANCE));

            dialogs.ConfirmVoiceDeletion = true;
            await model.RemoveSampleCommand.ExecuteAsync(model.Samples[0]);
            var last = Assert.Single(model.Samples);
            Assert.Equal("EffectLibrary.VoiceRemoveSampleConfirm", dialogs.VoiceDeletionMessageKey);
            dialogs.ConfirmVoiceDeletion = false;
            await model.RemoveSampleCommand.ExecuteAsync(last);
            Assert.Single(model.Samples);
            Assert.Equal("EffectLibrary.VoiceRemoveSampleConfirm", dialogs.VoiceDeletionMessageKey);
            dialogs.ConfirmVoiceDeletion = true;
            await model.RemoveSampleCommand.ExecuteAsync(last);
            Assert.Equal(role, Assert.Single(context.EffectLibrary.Snapshot.Voices).Speaker);
            Assert.Empty(model.Samples);
            Assert.True(model.HasSelection);
            Assert.True(UiTestActions.Find<TextBlock>(window, "VoiceNoSamples").IsEffectivelyVisible);
            await model.RemoveRoleCommand.ExecuteAsync(null);
            Assert.Equal("EffectLibrary.VoiceRemoveRoleConfirm", dialogs.VoiceDeletionMessageKey);
            Assert.Empty(context.EffectLibrary.Snapshot.Voices);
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
    public async Task ProjectFreeCreationValidatesNamesAndSelectsTheSavedRoleThroughAnActiveFilter()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var token = TestContext.Current.CancellationToken;
        using var coordinator = new EffectLibraryWindowCoordinator(context);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            var model = window.ViewModel.Voices;
            model.SearchText = "hidden";

            var dialog = OpenRoleCreation(window);
            var input = UiTestActions.Find<TextBox>(dialog, "MessageBoxStringInput");
            Assert.Equal(Localization.Get("EffectLibrary.VoiceDefaultRoleName"), input.Text);
            UiTestActions.SetText(input, "   ");
            Assert.True(UiTestActions.Find<TextBlock>(dialog, "MessageBoxValidationError").IsEffectivelyVisible);
            Assert.False(UiTestActions.Find<Button>(dialog, "MessageBoxOkButton").IsEffectivelyEnabled);
            UiTestActions.Press(dialog, Key.Enter);
            Assert.True(dialog.IsVisible);
            UiTestActions.Click(dialog, "MessageBoxCancelButton");
            await model.CreateCommand.ExecutionTask!.WaitAsync(token);
            Assert.Empty(context.EffectLibrary.Snapshot.Voices);
            Assert.Equal("hidden", model.SearchText);

            dialog = OpenRoleCreation(window);
            input = UiTestActions.Find<TextBox>(dialog, "MessageBoxStringInput");
            UiTestActions.SetText(input, "  New role  ");
            UiTestActions.Click(dialog, "MessageBoxOkButton");
            await model.CreateCommand.ExecutionTask!.WaitAsync(token);
            var saved = Assert.Single(context.EffectLibrary.Snapshot.Voices);
            Assert.Equal("New role", saved.Speaker.Name);
            Assert.Empty(saved.Samples);
            Assert.Equal(string.Empty, model.SearchText);
            Assert.Equal(saved.Speaker.Id, model.SelectedRole!.Speaker.Id);
            Assert.Equal(saved.Speaker.Id, Assert.IsType<SpeakerVoiceProfile>(
                UiTestActions.Find<ListBox>(window, "VoiceRoles").SelectedItem).Speaker.Id);
            Assert.True(UiTestActions.Find<TextBlock>(window, "VoiceNoSamples").IsEffectivelyVisible);

            using var reopened = new EffectLibraryRepository(context.EffectLibrary.DirectoryPath);
            await reopened.LoadAsync(token);
            Assert.Equal(saved.Speaker, Assert.Single(reopened.Snapshot.Voices).Speaker);

            dialog = OpenRoleCreation(window);
            input = UiTestActions.Find<TextBox>(dialog, "MessageBoxStringInput");
            UiTestActions.SetText(input, "new ROLE");
            Assert.True(UiTestActions.Find<TextBlock>(dialog, "MessageBoxValidationError").IsEffectivelyVisible);
            Assert.False(UiTestActions.Find<Button>(dialog, "MessageBoxOkButton").IsEffectivelyEnabled);
            UiTestActions.Click(dialog, "MessageBoxCancelButton");
            await model.CreateCommand.ExecutionTask!.WaitAsync(token);
            Assert.Same(saved, Assert.Single(context.EffectLibrary.Snapshot.Voices));
            Assert.Equal(saved.Speaker.Id, model.SelectedRole!.Speaker.Id);

            model.StartRenameCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var name = UiTestActions.Find<TextBox>(window, "VoiceRoleNameInput");
            Assert.True(name.IsFocused);
            name.Text = " ";
            Dispatcher.UIThread.RunJobs();
            Assert.True(model.HasInvalidRoleName);
            Assert.False(UiTestActions.Find<Button>(window, "VoiceSaveRoleName").IsEffectivelyEnabled);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(model.IsRenaming);

            model.StartRenameCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            name.Text = "  Solo  ";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await model.SaveRoleNameCommand.ExecutionTask!.WaitAsync(token);
            Assert.Equal(saved.Speaker with { Name = "Solo" }, Assert.Single(context.EffectLibrary.Snapshot.Voices).Speaker);
            Assert.False(model.IsRenaming);
            Assert.Equal(saved.Speaker.Id, model.SelectedRole!.Speaker.Id);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task FileEnrollmentAddsASampleToTheExistingRoleAfterCreationWithoutAProject()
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
        var shortPath = CreateWave(environment.DirectoryPath, "three-second-solo.wav", 0.21f);
        var path = CreateWave(environment.DirectoryPath, "solo.wav", 0.21f, durationSeconds: 4);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var token = TestContext.Current.CancellationToken;
        await context.VoiceLibrary.CreateRoleAsync("Solo", token);
        var created = Assert.Single(context.EffectLibrary.Snapshot.Voices);
        var dialogs = new StartupTestDialogService();
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var model = coordinator.Window!.ViewModel.Voices;
            await model.AddSampleCommand.ExecuteAsync(VoiceSampleSource.FILE).WaitAsync(token);
            Assert.Same(created, Assert.Single(context.EffectLibrary.Snapshot.Voices));
            dialogs.OpenPath = shortPath;
            await model.AddSampleCommand.ExecuteAsync(VoiceSampleSource.FILE).WaitAsync(token);
            Assert.Contains(Localization.Get("Speaker.SampleLength"), model.Error, StringComparison.Ordinal);
            Assert.Empty(Assert.Single(context.EffectLibrary.Snapshot.Voices).Samples);

            dialogs.OpenPath = path;
            await model.AddSampleCommand.ExecuteAsync(VoiceSampleSource.FILE).WaitAsync(token);
            Assert.Null(model.Error);
            var saved = Assert.Single(context.EffectLibrary.Snapshot.Voices);
            Assert.Equal(created.Speaker, saved.Speaker);
            Assert.Equal(new MediaTime(4), Assert.Single(saved.Samples).Duration);
            Assert.Equal(saved.Speaker.Id, model.SelectedRole!.Speaker.Id);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ShortPlaybackRangeShowsTheDurationRequirementAfterEnrollmentIsInvoked(int seconds)
    {
        await using var context = new MainWindowTestContext((_, _, position, _) =>
            Task.FromResult(new AudioPlaybackSession(new UiAuditionAudioSource(), new UiAuditionAudioOutput(), position)));
        var application = context.Session.ApplicationContext;
        await application.Initialization;
        await context.OpenMediaAsync();
        using var coordinator = new EffectLibraryWindowCoordinator(application);
        try
        {
            await coordinator.OpenAsync(context.Window, context.Session, EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            Localization.SetLanguage("zh-CN");
            var model = window.ViewModel.Voices;
            var token = TestContext.Current.CancellationToken;
            var dialog = OpenRoleCreation(window);
            UiTestActions.Click(dialog, "MessageBoxOkButton");
            await model.CreateCommand.ExecutionTask!.WaitAsync(token);
            var button = UiTestActions.Find<Button>(window, "VoiceAddSample");
            var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var item = Assert.Single(flyout.Items.OfType<MenuItem>(), item => Equals(item.CommandParameter, VoiceSampleSource.RANGE));

            Assert.False(item.IsEffectivelyEnabled);
            context.ViewModel.Timeline.PlaybackRange = new(new(1), new(1 + seconds));
            Assert.True(item.IsEffectivelyEnabled);
            flyout.Hide();

            var enrollment = model.AddSampleCommand.ExecuteAsync(item.CommandParameter);
            var error = await UiTestActions.WaitForMessageBoxAsync(window, enrollment);
            Assert.Contains("声样时长必须大于 3 秒。", UiTestActions.Find<SelectableTextBlock>(error, "MessageBoxDetail").Text,
                StringComparison.Ordinal);
            UiTestActions.Click(error, "MessageBoxOkButton");
            await enrollment.WaitAsync(token);
            Assert.Empty(model.Samples);
            Assert.Empty(Assert.Single(application.EffectLibrary.Snapshot.Voices).Samples);

            context.ViewModel.Timeline.PlaybackRange = null;
            Assert.False(model.AddSampleCommand.CanExecute(VoiceSampleSource.RANGE));
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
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
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            UiTestActions.Click(window, "ExportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(token);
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

    private static InputStringMessageBox OpenRoleCreation(EffectLibraryWindow window)
    {
        UiTestActions.Click(window, "VoiceCreateRole");
        return Assert.Single(window.OwnedWindows.OfType<InputStringMessageBox>());
    }

    private static string CreateWave(string directory, string filename, float peak, int durationSeconds = 3)
    {
        var path = Path.Combine(directory, filename);
        var samples = new float[durationSeconds * SpeakerWaveFile.SAMPLE_RATE];
        samples[16] = peak;
        SpeakerWaveFile.Write(path, samples);
        return path;
    }
}

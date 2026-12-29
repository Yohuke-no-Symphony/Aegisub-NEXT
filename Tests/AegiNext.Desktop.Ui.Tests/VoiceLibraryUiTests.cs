using System.Security.Cryptography;
using Avalonia;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Application.Tasks;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.EffectLibrary.Voices;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Settings.SpeechAnalysis;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using AegiNext.Media.Audio;
using AegiNext.Media.Probing;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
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
            var voicesView = UiTestActions.Find<VoiceLibraryView>(window, "VoicesView");
            Assert.True(voicesView.IsEffectivelyVisible);
            var createButton = UiTestActions.Find<Button>(voicesView, "VoiceCreateRole");
            var sampleButton = UiTestActions.Find<Button>(voicesView, "VoiceAddSample");
            var browser = UiTestActions.Find<LibraryBrowser>(voicesView, "Browser");
            var sampleCount = UiTestActions.Find<TextBlock>(voicesView, "VoiceSampleCount");
            Assert.Equal("2", sampleCount.Text);
            Assert.Equal("0", UiTestActions.Find<TextBlock>(voicesView, "VoiceModelCount").Text);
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
            Assert.False(model.AddSampleCommand.CanExecute(SpeakerVoiceOriginKind.RANGE));
            Assert.False(model.AddSampleCommand.CanExecute(SpeakerVoiceOriginKind.UTTERANCE));

            dialogs.ConfirmVoiceDeletion = true;
            await model.RemoveSampleCommand.ExecuteAsync(model.Samples[0]);
            var last = Assert.Single(model.Samples);
            Assert.Equal("1", sampleCount.Text);
            Assert.Equal("EffectLibrary.VoiceRemoveSampleConfirm", dialogs.VoiceDeletionMessageKey);
            dialogs.ConfirmVoiceDeletion = false;
            await model.RemoveSampleCommand.ExecuteAsync(last);
            Assert.Single(model.Samples);
            Assert.Equal("EffectLibrary.VoiceRemoveSampleConfirm", dialogs.VoiceDeletionMessageKey);
            dialogs.ConfirmVoiceDeletion = true;
            await model.RemoveSampleCommand.ExecuteAsync(last);
            Assert.Equal(role, Assert.Single(context.EffectLibrary.Snapshot.Voices).Speaker);
            Assert.Empty(model.Samples);
            Assert.Equal("0", sampleCount.Text);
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
    public async Task VoiceRowsKeepTimecodesVisibleAndBindWaveformPlaybackAndSampleActions()
    {
        using var environment = new UiTestEnvironment();
        var path = CreateWave(environment.DirectoryPath, "source.wav", 0.5f, durationSeconds: 4);
        var origin = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.RANGE, new string('音', 80) + ".mkv",
            new(3723), new(3727));
        var clip = new SpeakerVoiceClip([.. File.ReadAllBytes(path)], DateTimeOffset.UtcNow, origin);
        var role = new ProjectSpeaker { Name = "Solo" };
        MediaTime? auditionStart = null;
        var model = new VoiceLibraryViewModel
        {
            Enroll = (_, _) => Task.CompletedTask,
            Audition = (row, start) =>
            {
                Assert.Same(clip, row.Clip);
                auditionStart = start;
                return Task.CompletedTask;
            }
        };
        model.UpdateSnapshot([new(role, [clip])]);
        var sample = Assert.Single(model.Samples);
        var view = new VoiceLibraryView { DataContext = model };
        var window = new Window { Width = 1100, Height = 480, Content = view };
        window.Show();
        try
        {
            await sample.Waveform.WaitAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            var wave = UiTestActions.Find<WaveformPreview>(view, "VoiceWaveform");
            var file = UiTestActions.Find<TextBlock>(view, "VoiceSourceName");
            var details = UiTestActions.Find<TextBlock>(view, "VoiceSourceDetails");
            var range = UiTestActions.Find<TextBlock>(view, "VoiceCompactSource");
            var duration = UiTestActions.Find<TextBlock>(view, "VoiceSampleDuration");
            var play = UiTestActions.Find<Button>(view, "VoicePlaySample");
            var actions = UiTestActions.Find<Button>(view, "VoiceSampleActions");
            Assert.Equal(origin.FileName, file.Text);
            Assert.Contains("Playback range", details.Text);
            Assert.True(details.IsEffectivelyVisible);
            Assert.False(range.IsEffectivelyVisible);
            Assert.True(wave.Peaks.Max() > 0.4f);
            Assert.Null(wave.Progress);

            var midpoint = wave.TranslatePoint(new(wave.Bounds.Width / 2, wave.Bounds.Height / 2), window)!.Value;
            window.MouseDown(midpoint, MouseButton.Left);
            window.MouseUp(midpoint, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(auditionStart);
            Assert.Equal(new MediaTime(2), auditionStart.Value);
            model.SetPlaying(clip.Sha256);
            model.SetPlaybackPosition(auditionStart.Value);
            Assert.Equal(0.5, wave.Progress);
            Localization.SetLanguage("zh-CN");
            model.RefreshLanguage();
            Assert.Contains("播放选区", details.Text);
            Assert.Equal(0.5, wave.Progress);
            Assert.Equal("4.000 秒", duration.Text);
            window.Width = 752;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(details.IsEffectivelyVisible);
            Assert.True(range.IsEffectivelyVisible);
            Assert.Equal("01:02:03.000 – 01:02:07.000", range.Text);
            Assert.True(range.Bounds.Width >= range.TextLayout.Width - 1);
            Assert.True(file.Bounds.Width > 40);
            Assert.Equal(32, play.Bounds.Width);
            Assert.Equal(play.Bounds.Size, actions.Bounds.Size);
            Assert.Equal(play.TranslatePoint(default, view)!.Value.Y, actions.TranslatePoint(default, view)!.Value.Y);
            Assert.True(wave.Bounds.Width > 350);
            Assert.True(wave.TranslatePoint(default, view)!.Value.Y >= file.TranslatePoint(default, view)!.Value.Y + file.Bounds.Height);
            model.SetPlaying(null);
            Assert.Null(wave.Progress);

            UiTestActions.Click(window, actions);
            Dispatcher.UIThread.RunJobs();
            var menu = Assert.IsType<MenuFlyout>(actions.Flyout);
            Assert.True(menu.IsOpen);
            var metadata = Assert.IsType<StackPanel>(Assert.IsType<MenuItem>(menu.Items[0]).Header);
            Assert.Equal(sample.AddedAt, UiTestActions.Find<TextBlock>(metadata, "VoiceAddedAt").Text);
            var export = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Command == model.ExportSampleCommand);
            Assert.Same(sample, export.CommandParameter);
            var remove = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Command == model.RemoveSampleCommand);
            Assert.Same(model.RemoveSampleCommand, remove.Command);
            Assert.Same(sample, remove.CommandParameter);
            Assert.True(remove.IsEffectivelyEnabled);
            menu.Hide();
        }
        finally
        {
            window.Close();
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
            await model.AddSampleCommand.ExecuteAsync(SpeakerVoiceOriginKind.FILE).WaitAsync(token);
            Assert.Same(created, Assert.Single(context.EffectLibrary.Snapshot.Voices));
            dialogs.OpenPath = shortPath;
            await model.AddSampleCommand.ExecuteAsync(SpeakerVoiceOriginKind.FILE).WaitAsync(token);
            Assert.Contains(Localization.Get("Speaker.SampleLength"), model.Error, StringComparison.Ordinal);
            Assert.Empty(Assert.Single(context.EffectLibrary.Snapshot.Voices).Samples);

            dialogs.OpenPath = path;
            await model.AddSampleCommand.ExecuteAsync(SpeakerVoiceOriginKind.FILE).WaitAsync(token);
            Assert.Null(model.Error);
            var saved = Assert.Single(context.EffectLibrary.Snapshot.Voices);
            Assert.Equal(created.Speaker, saved.Speaker);
            Assert.Equal(new MediaTime(4), Assert.Single(saved.Samples).Duration);
            var row = Assert.Single(model.Samples);
            Assert.Equal("solo.wav", row.SourceName);
            Assert.Equal("External file", row.SourceDetails);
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
            var item = Assert.Single(flyout.Items.OfType<MenuItem>(), item => Equals(item.CommandParameter, SpeakerVoiceOriginKind.RANGE));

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
            Assert.False(model.AddSampleCommand.CanExecute(SpeakerVoiceOriginKind.RANGE));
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

    [AvaloniaFact]
    public async Task TrainingSelectionSurvivesReorderingAndRoleChangesAndUsesTheSampleAuditionCommand()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        SpeakerVoiceClip Clip(string name, float peak, int duration) =>
            new([.. File.ReadAllBytes(CreateWave(environment.DirectoryPath, name, peak, duration))],
                DateTimeOffset.UtcNow, new(SpeakerVoiceOriginKind.FILE, name));

        var first = Clip("first.wav", 0.21f, 4);
        var second = Clip("second.wav", 0.33f, 5);
        var shortClip = Clip("short.wav", 0.47f, 3);
        var alpha = new SpeakerVoiceProfile(new() { Name = "Alpha" }, [first, second, shortClip]) { LastModelVersion = 2 };
        var beta = new SpeakerVoiceProfile(new() { Name = "Beta" }, [first]);
        VoiceSampleRow? played = null;
        var model = new VoiceLibraryViewModel
        {
            Enroll = (_, _) => Task.CompletedTask,
            Audition = (row, _) =>
            {
                played = row;
                return Task.CompletedTask;
            }
        };
        model.UpdateSnapshot([alpha, beta]);
        Assert.True(model.IsSamplesTab);
        model.SelectedTab = 1;
        var training = model.Models.Training;
        var window = new VoiceTrainingWindow(training);
        try
        {
            window.Show();
            var list = UiTestActions.Find<ListBox>(window, "VoiceTrainingSamples");
            Assert.Equal(3, list.ItemCount);
            Assert.Equal(2, training.SelectedCount);
            Assert.Contains("v3", training.BaseModel);
            Assert.False(training.Samples.Single(item => item.Sample.Clip == shortClip).CanSelect);
            UiTestActions.Click(window, "VoiceTrainingAudition");
            Assert.Same(model.Samples[0], played);
            UiTestActions.Click(window, "VoiceSelectNone");
            Assert.False(training.StartCommand.CanExecute(null));
            Assert.Equal(0, training.SelectedCount);
            UiTestActions.Click(window, "VoiceSelectAll");
            Assert.Equal(2, training.SelectedCount);
            training.Samples.Single(item => item.Sample.Clip == first).IsSelected = false;
            Assert.True(training.IsSingleSample);
            Assert.Contains("00:00:05", training.Summary);
            model.SelectedRole = beta;
            await model.SelectionCompletion;
            Assert.Equal("Beta", training.Name);
            Assert.True(Assert.Single(training.Samples).IsSelected);
            var replacement = new SpeakerVoiceClip(first.WavData, first.AddedAtUtc.AddMinutes(2), first.Origin);
            model.UpdateSnapshot([alpha with { Samples = [second, replacement, shortClip] }, beta], alpha.Speaker.Id);
            Assert.Equal(1, model.SelectedTab);
            Assert.False(training.Samples.Single(item => item.Sample.Clip == replacement).IsSelected);
            Assert.Equal(second, Assert.Single(training.Samples, item => item.IsSelected).Sample.Clip);
            var height = list.Bounds.Height;
            window.Height += 160;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(list.Bounds.Height > height);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModelsTabImportsAndRepairsExtractorAndConfirmsDeletionOfAppliedVersion()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var token = TestContext.Current.CancellationToken;
        var role = new ProjectSpeaker { Name = "Speaker" };
        var wav = CreateWave(environment.DirectoryPath, "registered.wav", 0.25f, durationSeconds: 4);
        await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RegisterVoiceSampleAsync(role, wav, cancellationToken: token));
        var samples = Assert.Single(context.EffectLibrary.Snapshot.Voices).Samples;
        var bytes = new byte[] { 1, 3, 5, 7 };
        var package = TestExtractor("campplus-zh-en", bytes);
        var store = new SpeakerModelStore(environment.DirectoryPath, catalog: [package]);
        var file = Path.Combine(environment.DirectoryPath, "first.onnx");
        await File.WriteAllBytesAsync(file, bytes, token);
        var vector = new float[192];
        vector[0] = 1;
        var compatibility = new SpeakerVoiceModelCompatibility(package.Id, package.Files[0].Sha256, vector.Length);
        var version = SpeakerVoiceModel.Create(role.Id, 1, compatibility, samples, [vector]);
        await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.AddVoiceModelAsync(version, token));
        var dialogs = new StartupTestDialogService();
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            var library = window.ViewModel.Voices;
            var models = library.Models;
            var extractor = models.Extractor;
            extractor.Attach(store);
            extractor.ChooseFile = () => Task.FromResult<string?>(file);
            var tabs = UiTestActions.Find<TabControl>(window, "VoiceDetailTabs");
            Assert.Equal(0, tabs.SelectedIndex);
            tabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            await extractor.Completion.WaitAsync(token);
            Assert.Equal(1, UiTestActions.Find<ListBox>(window, "VoiceModels").ItemCount);
            Assert.True(UiTestActions.Find<Button>(window, "VoiceDownloadExtractor").IsEffectivelyVisible);
            Assert.False(Directory.Exists(store.DirectoryPath));
            Assert.True(models.HasIncompatible);
            var incompatible = Assert.Single(models.Rows);
            Assert.False(incompatible.ApplyCommand.CanExecute(incompatible));
            Assert.False(UiTestActions.Find<Button>(window, "VoiceApplyModel").IsEffectivelyVisible);
            var switchExtractor = UiTestActions.Find<Button>(window, "VoiceSwitchExtractor");
            Assert.True(switchExtractor.IsEffectivelyVisible && switchExtractor.IsEffectivelyEnabled);
            Assert.Same(extractor.ManageCommand, switchExtractor.Command);
            await extractor.ImportCommand.ExecuteAsync(null);
            Assert.Same(package, extractor.VerifiedPackage);
            Assert.True(models.OpenTrainingCommand.CanExecute(null));
            var voicesView = UiTestActions.Find<VoiceLibraryView>(window, "VoicesView");
            Assert.False(UiTestActions.Find<Button>(voicesView, "VoiceAddSample").IsEffectivelyVisible);
            var train = UiTestActions.Find<Button>(voicesView, "VoiceTrainModel");
            Assert.True(train.IsEffectivelyVisible);
            Assert.Same(models.OpenTrainingCommand, train.Command);
            UiTestActions.Click(window, train);
            var dialogTask = models.OpenTrainingCommand.ExecutionTask!;
            var training = Assert.Single(window.OwnedWindows.OfType<VoiceTrainingWindow>());
            Assert.True(UiTestActions.Find<Button>(training, "VoiceStartTraining").IsEffectivelyEnabled);
            training.Close();
            await dialogTask.WaitAsync(token);
            await File.WriteAllBytesAsync(Path.Combine(store.DirectoryPath, package.Id, package.Files[0].Name), [0, 0, 0, 0], token);
            await extractor.RefreshAsync();
            Assert.True(extractor.HasError);
            Assert.True(extractor.CanInstall);
            Assert.Null(extractor.VerifiedPackage);
            await extractor.ImportCommand.ExecuteAsync(null);
            Assert.False(extractor.HasError);
            var row = Assert.Single(models.Rows);
            Assert.True(row.IsCompatible);
            Assert.False(row.SamplesChanged);
            Assert.Contains(package.Files[0].Sha256, row.Details);
            Assert.Contains(Localization.Get("EffectLibrary.VoiceSingleSample"), row.Details);
            Assert.False(UiTestActions.Find<Button>(window, "VoiceSwitchExtractor").IsEffectivelyVisible);
            var apply = UiTestActions.Find<Button>(window, "VoiceApplyModel");
            Assert.True(apply.IsEffectivelyVisible);
            Assert.Equal(Localization.Get("EffectLibrary.VoiceApply"), apply.Content);
            Assert.Same(row, apply.CommandParameter);
            UiTestActions.Click(window, apply);
            await row.ApplyCommand.ExecutionTask!.WaitAsync(token);
            await extractor.Completion;
            Assert.Equal(version.Id, Assert.Single(context.EffectLibrary.Snapshot.Voices).ActiveModelId);
            row = Assert.Single(models.Rows);
            Assert.True(row.IsActive);
            window.RequestedThemeVariant = ThemeVariant.Dark;
            Localization.SetLanguage("zh-CN");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            row = Assert.Single(models.Rows);
            var viewDetails = UiTestActions.Find<Button>(window, "VoiceVersionDetails");
            UiTestActions.Click(window, viewDetails);
            var details = Assert.Single(window.OwnedWindows.OfType<VoiceModelDetailsWindow>());
            Assert.Same(row, details.DataContext);
            details.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Localization.Get("EffectLibrary.VoiceUnapply"), UiTestActions.Find<Button>(window, "VoiceApplyModel").Content);
            await row.RemoveCommand.ExecuteAsync(row);
            Assert.Equal("EffectLibrary.VoiceRemoveAppliedModelConfirm", dialogs.VoiceDeletionMessageKey);
            Assert.True(models.HasModels);
            dialogs.ConfirmVoiceDeletion = true;
            await row.RemoveCommand.ExecuteAsync(row);
            Assert.False(models.HasModels);
            Assert.Equal("0", UiTestActions.Find<TextBlock>(window, "VoiceModelCount").Text);
            Assert.Equal("1", UiTestActions.Find<TextBlock>(window, "VoiceSampleCount").Text);
            var saved = Assert.Single(context.EffectLibrary.Snapshot.Voices);
            Assert.Null(saved.ActiveModelId);
            Assert.Single(saved.Samples);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task SwitchingExtractorsWarnsOnlyAboutAppliedModelsWhichLoseCompatibility()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var token = TestContext.Current.CancellationToken;
        var bytes = new byte[] { 10, 20 };
        var first = TestExtractor("campplus-zh-en", bytes);
        var other = TestExtractor("other-extractor", bytes);
        var path = Path.Combine(environment.DirectoryPath, "fixture.onnx");
        await File.WriteAllBytesAsync(path, bytes, token);
        var store = new SpeakerModelStore(environment.DirectoryPath, catalog: [first, other]);
        await store.ImportAsync(first, [path], null, token);
        await store.ImportAsync(other, [path], null, token);
        var file = CreateWave(environment.DirectoryPath, "audio.wav", 0.25f, durationSeconds: 4);
        var clip = new SpeakerVoiceClip([.. File.ReadAllBytes(file)], DateTimeOffset.UtcNow);
        var role = new ProjectSpeaker { Name = "Affected" };
        var vector = new float[192];
        vector[0] = 1;
        var version = SpeakerVoiceModel.Create(role.Id, 1, new(first.Id, first.Files[0].Sha256, 192), [clip], [vector]);
        var profile = new SpeakerVoiceProfile(role, [clip]) { Models = [version], ActiveModelId = version.Id };
        var changes = 0;
        using var manager = new SpeechModelManagerViewModel(new(environment.DirectoryPath), store,
            () => [profile, new(new() { Name = "Untrained" }, [clip])], () => changes++);
        Assert.True(manager.TryOpenDialog());
        manager.SelectedCategory = manager.Categories.Single(category => category.SpeakerKind == SpeakerModelKind.EMBEDDING);
        var inactive = Assert.Single(manager.VisibleModels, model => !model.IsActive);
        Assert.Empty(manager.AffectedRoles(inactive, removing: true));
        Assert.Equal(role.Name, Assert.Single(manager.AffectedRoles(inactive, removing: false)));
        Assert.Equal(role.Name, Assert.Single(manager.AffectedRoles(manager.VisibleModels.Single(item => item.IsActive), removing: true)));
        Assert.True(await manager.ActivateAsync(inactive));
        Assert.Equal(1, changes);
        Assert.Same(other, store.ReadActive(SpeakerModelKind.EMBEDDING));
        Assert.Empty(manager.AffectedRoles(manager.VisibleModels.Single(item => !item.IsActive), removing: false));
        manager.CloseDialog();
    }

    [AvaloniaFact]
    public void ModelDetailsShowTheLowestConsistencyFirstAndRetainOriginalVectorNumbersWithoutRecordings()
    {
        using var environment = new UiTestEnvironment();
        var speaker = new ProjectSpeaker { Name = "Character" };
        SpeakerVoiceClip Clip(string name, float peak) =>
            new([.. File.ReadAllBytes(CreateWave(environment.DirectoryPath, name, peak, 4))],
                DateTimeOffset.UtcNow, new(SpeakerVoiceOriginKind.FILE, name));

        var first = Clip("first.wav", 0.1f);
        var second = Clip("second.wav", 0.4f);
        var third = Clip("different.wav", 0.8f);
        var compatibility = new SpeakerVoiceModelCompatibility("fixture", new string('1', 64), 2);
        var older = SpeakerVoiceModel.Create(speaker.Id, 1, compatibility, [first], [[1f, 0f]]);
        var trained = SpeakerVoiceModel.Create(speaker.Id, 2, compatibility, [first, second, third],
            [[1f, 0f], [1f, 0f], [0f, 1f]]);
        var role = new SpeakerVoiceProfile(speaker, [first, third]) { Models = [older, trained], LastModelVersion = 2 };
        var library = new VoiceLibraryViewModel();
        library.UpdateSnapshot([role]);
        Assert.Equal(["v2", "v1"], library.Models.Rows.Select(row => row.Version));
        var row = library.Models.Rows[0];
        Assert.True(row.SamplesChanged);
        var dialog = new VoiceModelDetailsWindow(row);
        try
        {
            dialog.Show();
            var list = UiTestActions.Find<ListBox>(dialog, "VoiceValidationSamples");
            var evidence = list.Items.Cast<VoiceModelEvidence>().ToArray();
            Assert.Equal(3, evidence.Length);
            Assert.Equal(3, evidence[0].Position);
            Assert.Equal("different.wav", evidence[0].Source);
            Assert.Equal(0d, evidence[0].Score);
            Assert.Equal(evidence[0].ScoreText, UiTestActions.Find<TextBlock>(dialog, "VoiceValidationScore").Text);
            Assert.Equal(second.Sha256, Assert.Single(evidence, item => item.Recording is null).Sha256);
            Assert.Contains(row.Consistency, UiTestActions.Find<SelectableTextBlock>(dialog, "VoiceModelSummary").Text);
        }
        finally
        {
            dialog.Close();
        }
        library.UpdateSnapshot([role with { Samples = [] }]);
        Assert.All(library.Models.Rows[0].Evidence, item =>
        {
            Assert.Null(item.Recording);
            Assert.Equal(trained.Content.PeerScores[item.Position - 1], item.Score);
            Assert.Equal(trained.Content.SampleHashes[item.Position - 1], item.Sha256);
        });
    }

    [AvaloniaFact]
    public async Task ReopeningTrainingRecoversTheQueuedJobAndCancelsWithoutCreatingAModel()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var token = TestContext.Current.CancellationToken;
        var speaker = new ProjectSpeaker { Name = "Background" };
        foreach (var peak in new[] { 0.2f, 0.4f })
        {
            var wav = CreateWave(environment.DirectoryPath, $"registered-{peak}.wav", peak, 4);
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RegisterVoiceSampleAsync(speaker, wav, cancellationToken: token));
        }
        var role = Assert.Single(context.EffectLibrary.Snapshot.Voices);
        var selected = role.Samples[1];
        context.Tasks.MaximumConcurrentTasks = 1;
        var gate = new TaskCenterTestTask("Tasks.OpenProject");
        var gateHandle = context.Tasks.Submit(gate);
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => new StartupTestDialogService());
        var owner = new Window();
        owner.Show();
        try
        {
            await gate.Started.Task.WaitAsync(token);
            var package = SpeakerModelCatalog.Packages.First(item => item.Kind == SpeakerModelKind.EMBEDDING);
            context.VoiceTraining.Start(role, [selected], package);
            Assert.Equal(AegiTaskState.Queued, context.VoiceTraining.Status(speaker.Id)!.State);
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            var library = window.ViewModel.Voices;
            library.SelectedTab = 1;
            var models = library.Models;
            Assert.True(models.OpenTrainingCommand.CanExecute(null));
            var opening = models.OpenTrainingCommand.ExecuteAsync(null);
            var first = Assert.Single(window.OwnedWindows.OfType<VoiceTrainingWindow>());
            Assert.Equal(Localization.Get("Tasks.Queued"), UiTestActions.Find<TextBlock>(first, "VoiceTrainingStage").Text);
            Assert.All(models.Training.Samples, item => Assert.False(item.CanSelect));
            Assert.Equal(selected.Sha256, Assert.Single(models.Training.Samples, item => item.IsSelected).Sample.Clip.Sha256);
            first.Close();
            await opening.WaitAsync(token);
            Assert.False(context.VoiceTraining.Status(speaker.Id)!.IsFinished);
            var reopening = models.OpenTrainingCommand.ExecuteAsync(null);
            var second = Assert.Single(window.OwnedWindows.OfType<VoiceTrainingWindow>());
            UiTestActions.Click(second, "VoiceCancelTraining");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(AegiTaskState.Cancelled, context.VoiceTraining.Status(speaker.Id)!.State);
            Assert.False(models.Training.IsRunning);
            Assert.Empty(Assert.Single(context.EffectLibrary.Snapshot.Voices).Models);
            second.Close();
            await reopening.WaitAsync(token);
        }
        finally
        {
            context.VoiceTraining.Cancel(speaker.Id);
            gate.Finish.TrySetResult();
            gate.Cleanup.TrySetResult();
            await gateHandle.Completion.WaitAsync(token);
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModelsReflowWhenResizedAndTabCountsFollowTheSelectedRole()
    {
        using var environment = new UiTestEnvironment();
        var speaker = new ProjectSpeaker { Name = "Model only" };
        var file = CreateWave(environment.DirectoryPath, "sample.wav", 0.3f, 4);
        var clip = new SpeakerVoiceClip([.. File.ReadAllBytes(file)], DateTimeOffset.UtcNow);
        var compatibility = new SpeakerVoiceModelCompatibility("fixture", new string('1', 64), 2);
        var version = SpeakerVoiceModel.Create(speaker.Id, 1, compatibility, [clip], [[1f, 0f]]);
        var modelOnly = new SpeakerVoiceProfile(speaker, [])
        {
            Models = [version],
            ActiveModelId = version.Id,
            LastModelVersion = 1
        };
        var samplesOnly = new SpeakerVoiceProfile(new() { Name = "Samples only" }, [clip]);
        var library = new VoiceLibraryViewModel();
        library.UpdateSnapshot([modelOnly, samplesOnly]);
        var window = new Window { Width = 1200, Height = 620, Content = new VoiceLibraryView { DataContext = library } };
        window.Show();
        try
        {
            var tabs = UiTestActions.Find<TabControl>(window, "VoiceDetailTabs");
            tabs.SelectedIndex = 1;
            var roles = UiTestActions.Find<ListBox>(window, "VoiceRoles");
            var sampleCount = UiTestActions.Find<TextBlock>(window, "VoiceSampleCount");
            var modelCount = UiTestActions.Find<TextBlock>(window, "VoiceModelCount");
            Assert.Equal("0", sampleCount.Text);
            Assert.Equal("1", modelCount.Text);
            Assert.True(library.Models.HasPausedModel);
            AssertModelLayout(window, wide: true);

            window.Width = 820;
            AssertModelLayout(window, wide: false);
            Localization.SetLanguage("ja-JP");
            library.RefreshLanguage();
            AssertModelLayout(window, wide: false);
            roles.SelectedItem = samplesOnly;
            await library.SelectionCompletion;
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.Equal("1", sampleCount.Text);
            Assert.Equal("0", modelCount.Text);
            Assert.False(UiTestActions.Find<ListBox>(window, "VoiceModels").IsEffectivelyVisible);
            Assert.False(library.Models.HasPausedModel);
            roles.SelectedItem = modelOnly;
            await library.SelectionCompletion;
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.Equal("0", sampleCount.Text);
            Assert.Equal("1", modelCount.Text);
            AssertModelLayout(window, wide: false);

            window.RequestedThemeVariant = ThemeVariant.Dark;
            Localization.SetLanguage("zh-CN");
            library.RefreshLanguage();
            window.Width = 1200;
            AssertModelLayout(window, wide: true);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertModelLayout(Window window, bool wide)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var list = UiTestActions.Find<ListBox>(window, "VoiceModels");
        Assert.True(list.IsEffectivelyVisible);
        Assert.Equal(wide, UiTestActions.Find<Control>(window, "VoiceModelsHeader").IsEffectivelyVisible);
        var row = Assert.Single(list.GetRealizedContainers());
        Assert.Equal(Localization.Get("EffectLibrary.VoicePaused"), UiTestActions.Find<TextBlock>(row, "VoiceVersionStatus").Text);
        Assert.Equal(wide, UiTestActions.Find<Control>(row, "VoiceModelWide").IsEffectivelyVisible);
        Assert.Equal(!wide, UiTestActions.Find<Control>(row, "VoiceModelCompact").IsEffectivelyVisible);
        var apply = UiTestActions.Find<Button>(row, "VoiceApplyModel");
        var actions = UiTestActions.Find<Button>(row, "VoiceModelActions");
        Assert.True(apply.IsEffectivelyVisible && actions.IsEffectivelyVisible);
        Assert.Equal(Localization.Get("EffectLibrary.VoiceUnapply"), apply.Content);
        var applyLeft = apply.TranslatePoint(new(0, apply.Bounds.Height / 2), list)!.Value;
        var actionsLeft = actions.TranslatePoint(new(0, actions.Bounds.Height / 2), list)!.Value;
        Assert.InRange(applyLeft.X, 0, actionsLeft.X - apply.Bounds.Width);
        Assert.True(actionsLeft.X + actions.Bounds.Width <= list.Bounds.Width);
        Assert.InRange(Math.Abs(applyLeft.Y - actionsLeft.Y), 0, 1);
        if (wide)
        {
            var version = UiTestActions.Find<Button>(row, "VoiceVersionDetails");
            var fields = UiTestActions.Find<Grid>(row, "VoiceModelWide");
            Assert.InRange(Math.Abs(version.TranslatePoint(new(0, version.Bounds.Height / 2), list)!.Value.Y - applyLeft.Y), 0, 1);
            Assert.InRange(Math.Abs(fields.TranslatePoint(new(0, fields.Bounds.Height / 2), list)!.Value.Y - applyLeft.Y), 0, 1);
        }
    }

    [AvaloniaFact]
    public void LongVersionListsVirtualizeAndUseAvailableHeight()
    {
        using var environment = new UiTestEnvironment();
        var speaker = new ProjectSpeaker { Name = "Character" };
        var file = CreateWave(environment.DirectoryPath, "sample.wav", 0.3f, 4);
        var clip = new SpeakerVoiceClip([.. File.ReadAllBytes(file)], DateTimeOffset.UtcNow);
        var compatibility = new SpeakerVoiceModelCompatibility("fixture", new string('1', 64), 2);
        var role = new SpeakerVoiceProfile(speaker, [clip])
        {
            Models = [.. Enumerable.Range(1, 120).Select(index =>
                SpeakerVoiceModel.Create(speaker.Id, index, compatibility, [clip], [[1f, 0f]]))],
            LastModelVersion = 120
        };
        var library = new VoiceLibraryViewModel();
        library.UpdateSnapshot([role]);
        library.SelectedTab = 1;
        var window = new Window { Width = 900, Height = 500, Content = new VoiceLibraryView { DataContext = library } };
        window.Show();
        try
        {
            var list = UiTestActions.Find<ListBox>(window, "VoiceModels");
            Assert.Equal(120, list.ItemCount);
            Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 119);
            var height = list.Bounds.Height;
            window.Height += 200;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(list.Bounds.Height > height);
            window.Height -= 200;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(height, list.Bounds.Height, 1);
        }
        finally
        {
            window.Close();
        }
    }

    private static SpeakerModelPackage TestExtractor(string id, byte[] bytes) =>
        new(SpeakerModelKind.EMBEDDING, id, id,
            new SpeakerModelFile("embedding.onnx", "https://example.test/embedding.onnx", bytes.Length,
                Convert.ToHexStringLower(SHA256.HashData(bytes))));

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

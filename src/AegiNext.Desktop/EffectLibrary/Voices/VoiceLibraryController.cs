using System.ComponentModel;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Settings.SpeechAnalysis;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectLibrary.Voices;

internal sealed class VoiceLibraryController : IDisposable
{
    private readonly VoiceLibraryViewModel model;
    private readonly EffectLibraryWindow owner;
    private readonly Action<Window>? registerWindow;
    private readonly SpeakerModelStore speakerModels;
    private readonly DesktopApplicationContext context;
    private readonly IWorkbenchDialogService dialogs;
    private readonly WorkbenchSession? session;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? auditionCancellation;
    private Guid? auditionRole;
    private Task operation = Task.CompletedTask;
    private Task audition = Task.CompletedTask;
    private bool disposed;

    internal VoiceLibraryController(EffectLibraryWindow owner, DesktopApplicationContext context,
        IWorkbenchDialogService dialogs, WorkbenchSession? session, Action<Window>? registerWindow,
        Func<Guid, string?, Guid?, Task> export)
    {
        this.owner = owner;
        this.registerWindow = registerWindow;
        model = owner.ViewModel.Voices;
        speakerModels = new(context.PreferencesStore.DirectoryPath);
        this.context = context;
        this.dialogs = dialogs;
        this.session = session;
        model.ConfirmLeaveAsync = ConfirmLeaveAsync;
        model.Create = () => RunAsync(CreateAsync);
        model.Rename = (roleId, name) => RunAsync(token => RenameAsync(roleId, name, token));
        model.EditColor = speaker => RunAsync(token => EditRoleColorAsync(speaker, token));
        model.Enroll = (source, role) => RunAsync(token => EnrollAsync(source, role, token));
        model.Remove = (role, sample) => RunAsync(token => RemoveAsync(role, sample, token));
        model.Audition = ToggleAuditionAsync;
        model.Export = (roleId, sampleHash, modelId) => RunAsync(_ => export(roleId, sampleHash, modelId));
        model.Models.Apply = row => RunAsync(token => ApplyModelAsync(row, token));
        model.Models.Remove = row => RunAsync(token => RemoveModelAsync(row, token));
        model.Models.Training.Service = context.VoiceTraining;
        model.Models.OpenTraining = ShowTrainingAsync;
        model.Models.Extractor.ChooseFile = () => dialogs.OpenFileAsync("VoiceExtractorFile", "VoiceExtractorOnnx", ["*.onnx"]);
        model.Models.Extractor.Manage = ShowManagerAsync;
        model.Models.Extractor.Installed = context.NotifySpeakerModelChanged;
        model.Models.Extractor.Attach(speakerModels);
        context.Tasks.Changed += OnTasksChanged;
        model.PropertyChanged += OnRoleSelectionChanged;
        context.SpeakerLibraryChanged += OnLibraryChanged;
        context.SpeakerModelChanged += OnSpeakerModelChanged;
        context.BusyChanged += OnAvailabilityChanged;
        if (session is { } active)
        {
            active.SpeakerPreviewChanged += OnAvailabilityChanged;
            active.ViewModel.Timeline.PropertyChanged += OnSourceChanged;
            active.ViewModel.Timeline.SpeakerReview.PropertyChanged += OnSourceChanged;
            active.ViewModel.Preview.PropertyChanged += OnSourceChanged;
        }
        model.UpdateSnapshot(context.EffectLibrary.Snapshot.Voices);
        RefreshAvailability();
    }

    internal Task Completion => Task.WhenAll(operation, audition, model.Models.Extractor.Completion,
        model.Models.Extractor.ManageCommand.ExecutionTask ?? Task.CompletedTask,
        model.Models.OpenTrainingCommand.ExecutionTask ?? Task.CompletedTask);

    private void OnTasksChanged(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposed)
            {
                model.Models.RefreshStatus();
            }
        });
    }

    private async Task ShowTrainingAsync()
    {
        StopAudition();
        model.Models.RefreshStatus();
        var dialog = new VoiceTrainingWindow(model.Models.Training) { RequestedThemeVariant = owner.ActualThemeVariant };
        registerWindow?.Invoke(dialog);
        try
        {
            await dialog.ShowDialog(owner);
        }
        finally
        {
            StopAudition();
        }
    }

    private async Task ShowManagerAsync()
    {
        using var manager = new SpeechModelManagerViewModel(new(context.PreferencesStore.DirectoryPath), speakerModels,
            () => context.EffectLibrary.Snapshot.Voices, context.NotifySpeakerModelChanged);
        if (!manager.TryOpenDialog())
        {
            return;
        }
        try
        {
            manager.SelectedCategory = manager.Categories.First(item => item.SpeakerKind == SpeakerModelKind.EMBEDDING);
            var dialog = new SpeechModelManagerWindow(manager) { RequestedThemeVariant = owner.ActualThemeVariant };
            registerWindow?.Invoke(dialog);
            await dialog.ShowDialog(owner);
        }
        finally
        {
            manager.CloseDialog();
            await manager.Completion;
        }
    }

    private Task ApplyModelAsync(VoiceModelRow row, CancellationToken token)
    {
        return context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.ApplyVoiceModelAsync(
            row.Model.SpeakerId, row.IsActive ? null : row.Model.Id, token), reportError: false);
    }

    private async Task RemoveModelAsync(VoiceModelRow row, CancellationToken token)
    {
        var key = row.IsActive ? "EffectLibrary.VoiceRemoveAppliedModelConfirm" : "EffectLibrary.VoiceRemoveModelConfirm";
        if (await dialogs.ConfirmVoiceDeletionAsync(key, $"{model.SelectedName} · {row.Version}", token))
        {
            token.ThrowIfCancellationRequested();
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RemoveVoiceModelAsync(
                row.Model.SpeakerId, row.Model.Id, token), reportError: false);
        }
    }

    private void RefreshAvailability()
    {
        var active = session is { CanAnalyzeSpeakers: true } available ? available : null;
        model.SetAvailability(context.StylesBusy || context.EffectsBusy,
            active?.ViewModel.Timeline.PlaybackRange is not null,
            active?.ViewModel.Timeline.SpeakerReview.SelectedIndependentTurnId.HasValue == true,
            context.VoiceLibraryMigrationError);
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is "PlaybackRange" or "SelectedIndependentTurnId" or "CanSeek")
        {
            OnAvailabilityChanged(sender, EventArgs.Empty);
        }
    }

    private void OnAvailabilityChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnAvailabilityChanged(sender, args));
        }
        else if (!disposed)
        {
            RefreshAvailability();
        }
    }

    private void OnLibraryChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnLibraryChanged(sender, args));
        }
        else if (!disposed)
        {
            model.UpdateSnapshot(context.EffectLibrary.Snapshot.Voices);
        }
    }

    private void OnSpeakerModelChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSpeakerModelChanged(sender, args));
        }
        else if (!disposed && !model.IsSamplesTab)
        {
            model.Models.RefreshExtractor();
        }
    }

    private void OnRoleSelectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(model.IsSamplesTab) ||
            args.PropertyName == nameof(model.Samples) && auditionRole.HasValue &&
            (auditionRole != model.CurrentRole?.Speaker.Id || model.PlayingSample is null))
        {
            StopAudition();
        }
    }

    private async Task<int> ConfirmLeaveAsync()
    {
        var token = lifetime.Token;
        try
        {
            return await dialogs.ConfirmVoiceRenameAsync().WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return 2;
        }
        catch (Exception error)
        {
            await PresentErrorAsync(error, token);
            return 2;
        }
    }

    private async Task CreateAsync(CancellationToken token)
    {
        IEnumerable<string> CurrentNames() =>
            context.EffectLibrary.Snapshot.Voices.Select(voice => voice.Speaker.Name);

        var suggestedName = LibraryEntryName.Suggest(Localization.Get("EffectLibrary.VoiceDefaultRoleName"), CurrentNames());
        var input = await dialogs.PromptLibraryNameAsync("EffectLibrary.VoiceNewRole", "Workbench.SpeakerName", suggestedName,
            name => LibraryEntryName.IsAvailable(name, CurrentNames()), token);
        if (input is null || LibraryEntryName.Normalize(input) is not { } name)
        {
            return;
        }

        var created = await context.VoiceLibrary.CreateRoleAsync(name, token);
        if (!disposed)
        {
            model.UpdateSnapshot(context.EffectLibrary.Snapshot.Voices, created.Id);
        }
    }

    private async Task RenameAsync(Guid roleId, string name, CancellationToken token)
    {
        await context.VoiceLibrary.RenameRoleAsync(roleId, name, token);
        if (!disposed)
        {
            model.UpdateSnapshot(context.EffectLibrary.Snapshot.Voices);
            model.EndRename(roleId);
        }
    }

    private async Task EditRoleColorAsync(ProjectSpeaker speaker, CancellationToken token)
    {
        if (!ColorHexCodec.TryParse(speaker.Color, 1, false, out var initial))
        {
            throw new InvalidDataException(Localization.Get("Settings.HexValidation"));
        }
        var chosen = await dialogs.PromptColorAsync("EffectLibrary.VoiceRoleColor", speaker.Name, initial,
            context.ColorPalette, isAlphaEnabled: false, token);
        if (chosen is not { } color)
        {
            return;
        }
        token.ThrowIfCancellationRequested();
        var hex = ColorHexCodec.Format(color, includeAlpha: false);
        if (!string.Equals(hex, speaker.Color, StringComparison.OrdinalIgnoreCase))
        {
            await context.VoiceLibrary.SetRoleColorAsync(speaker.Id, hex, token);
        }
        await context.ColorPalette.RememberAsync(color);
    }

    private async Task EnrollAsync(SpeakerVoiceOriginKind source, SpeakerVoiceProfile role, CancellationToken token)
    {
        var speakerId = role.Speaker.Id;
        ProjectSpeaker? saved;
        switch (source)
        {
            case SpeakerVoiceOriginKind.FILE:
                var path = await dialogs.OpenFileAsync("SpeakerEnrollFile", "VoiceAudioFiles",
                    ["*.wav", "*.flac", "*.mp3", "*.m4a", "*.aac", "*.ogg", "*.opus", "*.aif", "*.aiff", "*.wma", "*.mka", "*.webm", "*.mp4", "*.mkv"]).WaitAsync(token);
                if (path is null)
                {
                    return;
                }
                token.ThrowIfCancellationRequested();
                saved = await context.VoiceLibrary.RegisterFileAsync(role.Speaker, path, requireExisting: true, token);
                break;
            case SpeakerVoiceOriginKind.RANGE when session is { CanAnalyzeSpeakers: true } &&
                session.ViewModel.Timeline.PlaybackRange is { } range:
                saved = await session.RegisterSpeakerRangeSampleAsync(string.Empty, speakerId, range, token, requireExistingProfile: true);
                break;
            case SpeakerVoiceOriginKind.UTTERANCE when session is { CanAnalyzeSpeakers: true } &&
                session.ViewModel.Timeline.SpeakerReview.SelectedIndependentTurnId is { } turn:
                saved = await session.RegisterSpeakerSampleAsync(string.Empty, speakerId, turn, null, token, requireExistingProfile: true);
                break;
            default:
                throw new InvalidOperationException(Localization.Get("EffectLibrary.VoiceSourceUnavailable"));
        }
        if (!disposed)
        {
            model.UpdateSnapshot(context.EffectLibrary.Snapshot.Voices, saved.Id);
        }
    }

    private async Task RemoveAsync(SpeakerVoiceProfile role, VoiceSampleRow? sample, CancellationToken token)
    {
        var key = sample is null ? "EffectLibrary.VoiceRemoveRoleConfirm" : "EffectLibrary.VoiceRemoveSampleConfirm";
        if (!await dialogs.ConfirmVoiceDeletionAsync(key, role.Speaker.Name, token))
        {
            return;
        }
        token.ThrowIfCancellationRequested();
        if (sample is null)
        {
            await context.VoiceLibrary.RemoveRoleAsync(role.Speaker.Id, token);
        }
        else
        {
            await context.VoiceLibrary.RemoveSampleAsync(role.Speaker.Id, sample.Clip.Sha256, token);
        }
    }

    private Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (disposed || model.IsBusy)
        {
            return Task.CompletedTask;
        }
        model.SetBusy(true);
        model.ShowError(null);
        StopAudition();
        operation = ExecuteAsync(action, lifetime.Token);
        return operation;
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken token)
    {
        try
        {
            await audition;
            await context.Initialization.WaitAsync(token);
            await action(token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            await PresentErrorAsync(error, token);
        }
        finally
        {
            if (!disposed)
            {
                model.SetBusy(false);
            }
        }
    }

    private Task ToggleAuditionAsync(VoiceSampleRow sample, MediaTime? start)
    {
        if (disposed || model.CurrentRole is not { } role)
        {
            return Task.CompletedTask;
        }
        var shouldStop = sample.IsPlaying && start is null;
        StopAudition();
        if (shouldStop)
        {
            return audition;
        }
        var current = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        auditionCancellation = current;
        auditionRole = role.Speaker.Id;
        model.ShowError(null);
        model.SetPlaying(sample.Clip.Sha256);
        var position = start ?? MediaTime.Zero;
        model.SetPlaybackPosition(position);
        audition = PlayAsync(audition, sample.Clip, position, current);
        return audition;
    }

    private async Task PlayAsync(Task previous, SpeakerVoiceClip clip, MediaTime start, CancellationTokenSource current)
    {
        try
        {
            await previous;
            var token = current.Token;
            token.ThrowIfCancellationRequested();
            if (session is { IsClosing: false } active)
            {
                await active.PauseForSpeakerLibraryAuditionAsync();
            }
            token.ThrowIfCancellationRequested();
            await context.VoiceLibrary.AuditionAsync(clip, token, start, position =>
            {
                if (ReferenceEquals(auditionCancellation, current))
                {
                    model.SetPlaybackPosition(position);
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            await PresentErrorAsync(error, current.Token);
        }
        finally
        {
            if (ReferenceEquals(auditionCancellation, current))
            {
                auditionCancellation = null;
                auditionRole = null;
                if (!disposed)
                {
                    model.SetPlaying(null);
                }
            }
            current.Dispose();
        }
    }

    internal void StopAudition()
    {
        auditionCancellation?.Cancel();
        auditionCancellation = null;
        auditionRole = null;
        model.SetPlaying(null);
    }

    private async Task PresentErrorAsync(Exception error, CancellationToken token)
    {
        if (disposed || token.IsCancellationRequested)
        {
            return;
        }

        var message = Localization.Format("EffectLibrary.VoiceOperationFailed", error.Message);
        model.ShowError(message);
        if (session is { IsClosing: false } active)
        {
            active.LogError("Voice library", error);
        }
        try
        {
            await dialogs.ShowOperationErrorAsync("EffectLibrary.Voices", message, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        StopAudition();
        lifetime.Cancel();
        lifetime.Dispose();
        context.Tasks.Changed -= OnTasksChanged;
        context.SpeakerLibraryChanged -= OnLibraryChanged;
        context.SpeakerModelChanged -= OnSpeakerModelChanged;
        context.BusyChanged -= OnAvailabilityChanged;
        if (session is { } active)
        {
            active.SpeakerPreviewChanged -= OnAvailabilityChanged;
            active.ViewModel.Timeline.PropertyChanged -= OnSourceChanged;
            active.ViewModel.Timeline.SpeakerReview.PropertyChanged -= OnSourceChanged;
            active.ViewModel.Preview.PropertyChanged -= OnSourceChanged;
        }
        model.PropertyChanged -= OnRoleSelectionChanged;
        model.Enroll = null;
        model.Create = null;
        model.ConfirmLeaveAsync = null;
        model.Rename = null;
        model.EditColor = null;
        model.Remove = null;
        model.Audition = null;
        model.Export = null;
        model.Models.Extractor.Dispose();
        model.Models.OpenTraining = null;
        model.Models.Apply = null;
        model.Models.Remove = null;
        model.Models.Training.Service = null;
    }
}

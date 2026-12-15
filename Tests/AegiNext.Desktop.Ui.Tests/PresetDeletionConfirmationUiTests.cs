using System.Collections.Immutable;
using System.Windows.Input;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class PresetDeletionConfirmationUiTests
{
    [AvaloniaTheory]
    [InlineData(PresetDeletionTestPage.STYLES, false)]
    [InlineData(PresetDeletionTestPage.STYLES, true)]
    [InlineData(PresetDeletionTestPage.EFFECTS, false)]
    [InlineData(PresetDeletionTestPage.EFFECTS, true)]
    [InlineData(PresetDeletionTestPage.EXPORT_PRESETS, false)]
    [InlineData(PresetDeletionTestPage.EXPORT_PRESETS, true)]
    public async Task BatchDeletionWaitsForConfirmationAndCancellingPreservesLibraryAndSelection(PresetDeletionTestPage page, bool accepted)
    {
        await WithLibraryAsync(page, async (context, coordinator, window, dialogs, ids) =>
        {
            Assert.True(await SelectAsync(window, page, ids[0], [ids[0], ids[1]]));
            var snapshot = context.EffectLibrary.Snapshot;
            var bytes = await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath);
            var selection = SelectedIds(window, page);

            var delete = DeleteCommand(window, page);
            Assert.True(delete.CanExecute(null));
            delete.Execute(null);
            var completion = coordinator.DeletionCompletion;
            var request = await dialogs.DeletionShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(request.IsDraftOnly);
            Assert.Equal(2, request.Names.Length);
            Assert.Equal("First", request.Names[0]);
            Assert.Equal("Second", request.Names[1]);
            Assert.False(completion.IsCompleted);
            Assert.Same(snapshot, context.EffectLibrary.Snapshot);
            Assert.Equal(ids, LibraryIds(context.EffectLibrary.Snapshot, page));
            Assert.True(IsBusy(window, page));
            Assert.False(delete.CanExecute(null));
            dialogs.PendingDeletion.TrySetResult(accepted);
            await completion.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1, dialogs.DeletionRequests);
            Assert.False(IsBusy(window, page));
            if (accepted)
            {
                Assert.Equal(new[] { ids[2] }, LibraryIds(context.EffectLibrary.Snapshot, page));
                Assert.Equal(new[] { ids[2] }, await PersistedIdsAsync(context, page));
                Assert.DoesNotContain(DraftId(window, page), ids.Take(2).Select(id => (Guid?)id));
                await RenameRemainingAsync(context, page);
                Assert.Equal(new[] { ids[2] }, LibraryIds(context.EffectLibrary.Snapshot, page));
                Assert.DoesNotContain(DraftId(window, page), ids.Take(2).Select(id => (Guid?)id));
                Assert.False(IsDirty(window, page));
            }
            else
            {
                Assert.Same(snapshot, context.EffectLibrary.Snapshot);
                Assert.Equal(bytes, await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath));
                Assert.Equal(selection, SelectedIds(window, page));
            }
        });
    }

    [AvaloniaTheory]
    [InlineData(PresetDeletionTestPage.STYLES, false)]
    [InlineData(PresetDeletionTestPage.STYLES, true)]
    [InlineData(PresetDeletionTestPage.EFFECTS, false)]
    [InlineData(PresetDeletionTestPage.EFFECTS, true)]
    [InlineData(PresetDeletionTestPage.EXPORT_PRESETS, false)]
    [InlineData(PresetDeletionTestPage.EXPORT_PRESETS, true)]
    public async Task DirtySavedPresetDeletionPreservesInvalidDraftOnCancelAndCannotResurrectDeletedIdentity(PresetDeletionTestPage page, bool accepted)
    {
        await WithLibraryAsync(page, async (context, coordinator, window, dialogs, ids) =>
        {
            Assert.True(await SelectAsync(window, page, ids[0], [ids[0]]));
            SetInvalidDraft(window, page);
            var snapshot = context.EffectLibrary.Snapshot;
            var bytes = await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath);
            var draftId = DraftId(window, page);
            Assert.True(IsDirty(window, page));

            var delete = DeleteCommand(window, page);
            Assert.True(delete.CanExecute(null));
            delete.Execute(null);
            var completion = coordinator.DeletionCompletion;
            var request = await dialogs.DeletionShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("First", Assert.Single(request.Names));
            Assert.Same(snapshot, context.EffectLibrary.Snapshot);
            Assert.Equal(draftId, DraftId(window, page));
            Assert.Equal("7e-", InvalidText(window, page));
            dialogs.PendingDeletion.TrySetResult(accepted);
            await completion.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();

            if (accepted)
            {
                Assert.Equal(ids.Skip(1), LibraryIds(context.EffectLibrary.Snapshot, page));
                Assert.NotEqual(draftId, DraftId(window, page));
                Assert.False(IsDirty(window, page));
                await RenameRemainingAsync(context, page);
                Assert.NotEqual(draftId, DraftId(window, page));
                Assert.DoesNotContain(ids[0], LibraryIds(context.EffectLibrary.Snapshot, page));
                Assert.DoesNotContain(ids[0], await PersistedIdsAsync(context, page));
                Assert.False(IsDirty(window, page));
            }
            else
            {
                Assert.Same(snapshot, context.EffectLibrary.Snapshot);
                Assert.Equal(bytes, await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath));
                Assert.Equal(draftId, DraftId(window, page));
                Assert.Equal("Unsaved name", DraftName(window, page));
                Assert.Equal("7e-", InvalidText(window, page));
                Assert.True(IsDirty(window, page));
            }
        });
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CapturedEncodingDraftDiscardRequiresConfirmationAndNeverChangesPersonalLibrary(bool accepted)
    {
        const PresetDeletionTestPage page = PresetDeletionTestPage.EXPORT_PRESETS;
        await WithLibraryAsync(page, async (context, coordinator, window, dialogs, _) =>
        {
            window.ViewModel.ExportPresets.CaptureFromSettings(new());
            SetInvalidDraft(window, page);
            var draftId = DraftId(window, page);
            var snapshot = context.EffectLibrary.Snapshot;
            var bytes = await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath);
            Assert.NotNull(draftId);
            Assert.Empty(SelectedIds(window, page));

            var delete = DeleteCommand(window, page);
            Assert.True(delete.CanExecute(null));
            delete.Execute(null);
            var completion = coordinator.DeletionCompletion;
            var request = await dialogs.DeletionShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(request.IsDraftOnly);
            Assert.Equal("Unsaved name", Assert.Single(request.Names));
            Assert.Equal(draftId, DraftId(window, page));
            Assert.Equal("7e-", InvalidText(window, page));
            dialogs.PendingDeletion.TrySetResult(accepted);
            await completion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Same(snapshot, context.EffectLibrary.Snapshot);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath));
            if (accepted)
            {
                Assert.Null(DraftId(window, page));
                Assert.False(IsDirty(window, page));
            }
            else
            {
                Assert.Equal(draftId, DraftId(window, page));
                Assert.Equal("Unsaved name", DraftName(window, page));
                Assert.Equal("7e-", InvalidText(window, page));
                Assert.True(IsDirty(window, page));
            }
        });
    }

    [AvaloniaTheory]
    [InlineData(PresetDeletionTestPage.STYLES)]
    [InlineData(PresetDeletionTestPage.EFFECTS)]
    [InlineData(PresetDeletionTestPage.EXPORT_PRESETS)]
    public async Task ClosingPendingConfirmationRejectsLateAcceptanceAndDoesNotChangeReopenedWindow(PresetDeletionTestPage page)
    {
        await WithLibraryAsync(page, async (context, coordinator, window, dialogs, ids) =>
        {
            Assert.True(await SelectAsync(window, page, ids[0], [ids[0], ids[1]]));
            var snapshot = context.EffectLibrary.Snapshot;
            var bytes = await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath);
            var delete = DeleteCommand(window, page);
            Assert.True(delete.CanExecute(null));
            delete.Execute(null);
            var completion = coordinator.DeletionCompletion;
            await dialogs.DeletionShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var owner = Assert.IsType<Window>(window.Owner);

            window.Close();
            await window.CloseCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            await completion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Null(coordinator.Window);
            Assert.False(window.IsVisible);
            Assert.True(dialogs.DeletionToken.IsCancellationRequested);
            Assert.False(dialogs.PendingDeletion.Task.IsCompleted);
            await coordinator.OpenAsync(owner, page: page);
            var reopened = Assert.IsType<EffectLibraryWindow>(coordinator.Window);
            Assert.NotSame(window, reopened);
            Assert.True(await SelectAsync(reopened, page, ids[0], [ids[0]]));
            SetInvalidDraft(reopened, page);
            dialogs.PendingDeletion.TrySetResult(true);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(snapshot, context.EffectLibrary.Snapshot);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath));
            Assert.Equal(ids, LibraryIds(context.EffectLibrary.Snapshot, page));
            Assert.Equal("Unsaved name", DraftName(reopened, page));
            Assert.Equal("7e-", InvalidText(reopened, page));
            Assert.False(IsBusy(reopened, page));
        });
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DialogDefaultsToCancelAndRefreshesLocalizedTextWhileKeepingNames(bool isDraftOnly)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        var request = new PresetDeletionRequest(["字幕 ABC", "Second 123"], isDraftOnly);
        owner.Show();
        var completion = new WindowWorkbenchDialogService(owner).ConfirmPresetDeletionAsync(request);
        var dialog = Assert.Single(owner.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            Dispatcher.UIThread.RunJobs();
            var cancel = UiTestActions.Find<Button>(dialog, "MessageBoxCancelButton");
            var delete = UiTestActions.Find<Button>(dialog, "MessageBoxOkButton");
            var message = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage");
            var names = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxDetail");
            Assert.True(cancel.IsFocused);
            var englishMessage = message.Text;
            Assert.Equal(Localization.Get("Settings.Delete"), dialog.Title);
            Assert.Equal(Localization.Get("Workbench.Cancel"), cancel.Content);
            CaptureDialog(dialog, isDraftOnly, "en-US");

            Localization.SetLanguage("zh-CN");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(Localization.Get("Settings.Delete"), dialog.Title);
            Assert.Equal(Localization.Get("Workbench.Cancel"), cancel.Content);
            Assert.Equal(Localization.Get("Settings.Delete"), delete.Content);
            Assert.Equal(isDraftOnly ? Localization.Get("Settings.DiscardPresetDraftConfirmation")
                : Localization.Format("Settings.DeletePresetsConfirmation", request.Names.Length), message.Text);
            Assert.NotEqual(englishMessage, message.Text);
            Assert.Equal(string.Join(Environment.NewLine, request.Names), names.Text);
            CaptureDialog(dialog, isDraftOnly, "zh-CN");
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.False(await completion.WaitAsync(TimeSpan.FromSeconds(5)));
            owner.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.False(dialog.IsVisible);
        }
        finally
        {
            dialog.Close();
            await completion.WaitAsync(TimeSpan.FromSeconds(5));
            owner.Close();
        }
    }

    private static void CaptureDialog(Window dialog, bool isDraftOnly, string languageId)
    {
        var directory = Environment.GetEnvironmentVariable("AEGINEXT_UI_CAPTURE_DIRECTORY");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }
        if (!Path.IsPathFullyQualified(directory))
        {
            throw new InvalidOperationException("Headless capture directory must be an absolute isolated artifacts path.");
        }

        Directory.CreateDirectory(directory);
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("The headless Skia renderer did not produce a frame.");
        var kind = isDraftOnly ? "draft" : "batch";
        frame.Save(Path.Combine(directory, $"headless-preset-deletion-{kind}-{languageId}.png"), PngBitmapEncoderOptions.Default);
    }

    private static async Task WithLibraryAsync(PresetDeletionTestPage page,
        Func<DesktopApplicationContext, PresetDeletionTestHost, EffectLibraryWindow, PresetDeletionDialogStub, Guid[], Task> test)
    {
        using var environment = new UiTestEnvironment();
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var names = new[] { "First", "Second", "Remaining" };
        for (var index = 0; index < ids.Length; index++)
        {
            var id = ids[index];
            var name = names[index];
            if (page == PresetDeletionTestPage.STYLES)
            {
                await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new SubtitleStylePreset(id, name, new())));
            }
            else if (page == PresetDeletionTestPage.EFFECTS)
            {
                var source = BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", $"\"custom-{id:N}\"", StringComparison.Ordinal);
                await context.RunEffectOperationAsync(() => context.EffectScriptLibrary.UpsertAsync(new(id, name, source)));
            }
            else
            {
                await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(new(id, name, new())));
            }
        }
        var dialogs = new PresetDeletionDialogStub();
        using var coordinator = new PresetDeletionTestHost(context, dialogs);
        var owner = new Window();
        try
        {
            owner.Show();
            await coordinator.OpenAsync(owner, page: page);
            await test(context, coordinator, coordinator.Window!, dialogs, ids);
        }
        finally
        {
            var completion = coordinator.DeletionCompletion;
            coordinator.Dispose();
            dialogs.PendingDeletion.TrySetResult(false);
            await Task.WhenAll(completion, coordinator.DisposalCompletion).WaitAsync(TimeSpan.FromSeconds(5));
            owner.Close();
        }
    }

    private static ICommand DeleteCommand(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.DeleteCommand,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.DeleteCommand,
        _ => window.ViewModel.ExportPresets.DeleteCommand
    };

    private static Guid[] LibraryIds(EffectLibrarySnapshot snapshot, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => snapshot.Styles.Presets.Select(preset => preset.Id).ToArray(),
        PresetDeletionTestPage.EFFECTS => snapshot.Effects.Presets.Select(preset => preset.Id).ToArray(),
        _ => snapshot.ExportPresets.Presets.Select(preset => preset.Id).ToArray()
    };

    private static async Task<Guid[]> PersistedIdsAsync(DesktopApplicationContext context, PresetDeletionTestPage page)
    {
        using var repository = new EffectLibraryRepository(context.EffectLibrary.DirectoryPath);
        await repository.LoadAsync();
        return LibraryIds(repository.Snapshot, page);
    }

    private static Task<bool> SelectAsync(EffectLibraryWindow window, PresetDeletionTestPage page, Guid primaryId, Guid[] ids) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.SelectStylesAsync(primaryId, ids),
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.SelectEffectsAsync(primaryId, ids),
        _ => window.ViewModel.ExportPresets.SelectPresetsAsync(primaryId, ids)
    };

    private static ImmutableArray<Guid> SelectedIds(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.SelectedIds,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.SelectedIds,
        _ => window.ViewModel.ExportPresets.SelectedIds
    };

    private static Guid? DraftId(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.Draft?.Id,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.Draft?.Id,
        _ => window.ViewModel.ExportPresets.Draft?.Id
    };

    private static string DraftName(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.Name,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.Name,
        _ => window.ViewModel.ExportPresets.Name
    };

    private static string InvalidText(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.FontSizeText,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.Source,
        _ => window.ViewModel.ExportPresets.QualityText
    };

    private static bool IsDirty(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.IsDirty,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.IsDirty,
        _ => window.ViewModel.ExportPresets.IsDirty
    };

    private static bool IsBusy(EffectLibraryWindow window, PresetDeletionTestPage page) => page switch
    {
        PresetDeletionTestPage.STYLES => window.ViewModel.Styles.IsBusy,
        PresetDeletionTestPage.EFFECTS => window.ViewModel.Effects.IsBusy,
        _ => window.ViewModel.ExportPresets.IsBusy
    };

    private static void SetInvalidDraft(EffectLibraryWindow window, PresetDeletionTestPage page)
    {
        var nameInput = page switch
        {
            PresetDeletionTestPage.STYLES => "StyleNameInput",
            PresetDeletionTestPage.EFFECTS => "EffectScriptNameInput",
            _ => "ExportPresetNameInput"
        };
        UiTestActions.SetText(UiTestActions.Find<TextBox>(window, nameInput), "Unsaved name");
        if (page == PresetDeletionTestPage.STYLES)
        {
            UiTestActions.Find<NumericDraftInput>(window, "FontSizeInput").RawText = "7e-";
        }
        else if (page == PresetDeletionTestPage.EFFECTS)
        {
            window.ViewModel.Effects.Source = "7e-";
            window.ViewModel.Effects.ValidateCommand.Execute(null);
        }
        else
        {
            UiTestActions.Find<NumericDraftInput>(window, "QualityInput").RawText = "7e-";
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static Task RenameRemainingAsync(DesktopApplicationContext context, PresetDeletionTestPage page)
    {
        if (page == PresetDeletionTestPage.STYLES)
        {
            var preset = context.StyleLibrary.Snapshot.Presets[0];
            return context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(preset with { Name = "Changed remaining" }));
        }
        if (page == PresetDeletionTestPage.EFFECTS)
        {
            var preset = context.EffectScriptLibrary.Snapshot.Presets[0];
            return context.RunEffectOperationAsync(() => context.EffectScriptLibrary.UpsertAsync(preset with { Name = "Changed remaining" }));
        }
        var exportPreset = context.ExportPresetLibrary.Snapshot.Presets[0];
        return context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(exportPreset with { Name = "Changed remaining" }));
    }
}

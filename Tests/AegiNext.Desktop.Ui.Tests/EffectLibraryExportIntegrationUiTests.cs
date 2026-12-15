using Avalonia.VisualTree;
using System.Collections.Immutable;
using System.Security.Cryptography;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;
using AegiNext.Core.Timing;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using AegiNext.Export.Presets;
using AegiNext.Rendering.Fonts;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectLibraryExportIntegrationUiTests
{
    [AvaloniaTheory]
    [InlineData(EffectLibraryExportFormat.PACKAGE, 1)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, 1)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, 2)]
    public async Task MetadataOnlyExportDoesNotWaitForFontLoadingAndKeepsUnavailableFontNames(EffectLibraryExportFormat format, int styleCount)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var fontLoads = 0;
        var loaded = new TaskCompletionSource<SystemFontCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fonts = new SubtitleFontSelectionService(() =>
        {
            fontLoads++;
            return loaded.Task;
        });
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false }, fonts);
        await context.Initialization;
        var styles = Enumerable.Range(0, styleCount).Select(index => new SubtitleStylePreset(Guid.NewGuid(), $"Style {index}",
            new()
            {
                FontFamily = "Unavailable Font Family", FontSize = 42,
                FontVariant = new() { Name = "Heavy", Weight = 900, PostScriptName = "UnavailableFont-Heavy" }
            }, new TimingPostProcessorOptions())).ToImmutableArray();
        foreach (var style in styles)
        {
            await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(style));
        }
        var before = context.EffectLibrary.Snapshot;
        var output = Path.Combine(environment.DirectoryPath, "output");
        var singlePath = Path.Combine(output, format == EffectLibraryExportFormat.PACKAGE ? "styles.aegilibrary" : "style.aegistyles");
        var dialogs = new StartupTestDialogService { SavePath = singlePath, FolderPath = output };
        dialogs.ExportDialogHandler = (snapshot, exportAsync, token) => exportAsync(new(
            snapshot.Styles.Presets, [], format, IncludeFonts: false), dialogs, token);
        using var model = new EffectLibraryTransferViewModel();
        using var coordinator = new EffectLibraryTransferCoordinator(context, model, dialogs, () => Task.FromResult(true));

        try
        {
            await coordinator.ExportDialogAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Null(model.Error);
            Assert.Null(context.LastError);
            Assert.Equal(1, dialogs.ExportDialogRequests);
            Assert.Equal(1, fontLoads);
            Assert.False(loaded.Task.IsCompleted);
            Assert.Null(fonts.LoadedCatalog);
            Assert.Same(before, context.EffectLibrary.Snapshot);
            if (format == EffectLibraryExportFormat.PACKAGE)
            {
                var package = await EffectLibraryPackageStore.LoadAsync(singlePath);
                Assert.False(package.IncludesFonts);
                Assert.Empty(package.FontFamilies);
                Assert.Equal(styles.ToArray(), package.Styles.Presets.ToArray());
            }
            else
            {
                var packages = await Task.WhenAll(Directory.GetFiles(output, "*.aegistyles").Select(path => SubtitleStylePresetStore.LoadAsync(path)));
                Assert.Equal(styleCount, packages.Length);
                Assert.All(packages, package =>
                {
                    Assert.False(package.IncludesFonts);
                    Assert.Empty(package.FontFamilies);
                });
                Assert.Equal(styles.OrderBy(preset => preset.Id), packages.SelectMany(package => package.Styles.Presets).OrderBy(preset => preset.Id));
            }
            Assert.Empty(Directory.GetDirectories(output));
        }
        finally
        {
            loaded.TrySetResult(SystemFontCatalog.Empty);
            await fonts.EnsureLoadedAsync();
        }
    }

    [AvaloniaFact]
    public async Task DeferredFontLoadingKeepsTheApplicationFontsFrozenBeforeOpeningTheDialog()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var loaded = new TaskCompletionSource<SystemFontCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fonts = new SubtitleFontSelectionService(() => loaded.Task);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false }, fonts);
        await context.Initialization;
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Frozen style", new() { FontFamily = "Noto Sans" });
        var family = StyleExchangeUiTestFonts.Family;
        await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new CapturedSubtitleStyle(style, [family])));
        var before = context.EffectLibrary.Snapshot;
        var path = Path.Combine(environment.DirectoryPath, "frozen.aegistyles");
        var dialogs = new StartupTestDialogService { SavePath = path };
        dialogs.ExportDialogHandler = async (snapshot, exportAsync, token) =>
        {
            Assert.Same(before, snapshot);
            Assert.Null(fonts.LoadedCatalog);
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.UpdateAsync(context.EffectLibrary.Snapshot.Revision,
                current => current with
                {
                    Styles = new() { Presets = [style with { Name = "Changed after opening" }] }, FontFamilies = []
                }));
            loaded.TrySetResult(SystemFontCatalog.Empty);
            return await exportAsync(new(snapshot.Styles.Presets, [], EffectLibraryExportFormat.INDEPENDENT), dialogs, token);
        };
        using var model = new EffectLibraryTransferViewModel();
        using var coordinator = new EffectLibraryTransferCoordinator(context, model, dialogs, () => Task.FromResult(true));
        try
        {
            await coordinator.ExportDialogAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Null(model.Error);
            var exported = await SubtitleStylePresetStore.LoadAsync(path);
            Assert.True(exported.IncludesFonts);
            Assert.Equal(style, Assert.Single(exported.Styles.Presets));
            Assert.Equal(family.Files[0].Data, Assert.Single(Assert.Single(exported.FontFamilies).Files).Data);
            Assert.Empty(context.EffectLibrary.Snapshot.FontFamilies);
        }
        finally
        {
            loaded.TrySetResult(SystemFontCatalog.Empty);
            await fonts.EnsureLoadedAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(EffectLibraryPage.STYLES)]
    [InlineData(EffectLibraryPage.EFFECTS)]
    [InlineData(EffectLibraryPage.VOICES)]
    [InlineData(EffectLibraryPage.EXPORT_PRESETS)]
    [InlineData(EffectLibraryPage.TRANSFER)]
    public async Task OnlyTheTransferTabOffersExportAndOpensTheSavedLibraryWithoutChangingDrafts(EffectLibraryPage page)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false });
        await context.Initialization;
        await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new SubtitleStylePreset(Guid.NewGuid(), "Saved style", new())));
        await context.RunEffectOperationAsync(() => context.EffectScriptLibrary.UpsertAsync(Effect("saved-effect")));
        var before = context.EffectLibrary.Snapshot;
        var dialogs = new StartupTestDialogService();
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: page);
            var window = coordinator.Window!;
            Assert.Equal(page, window.CurrentPage);
            window.UpdateLayout();
            var visibleButtons = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible).Select(button => button.Name).ToArray();
            Assert.Equal(page == EffectLibraryPage.TRANSFER, visibleButtons.Contains("ExportEffectLibraryButton"));
            Assert.Equal(page == EffectLibraryPage.TRANSFER, visibleButtons.Contains("ImportEffectLibraryButton"));
            foreach (var removed in new[] { "ImportStylesButton", "ExportStylesButton", "ImportEffectScriptButton", "ExportEffectScriptButton",
                         "ExportVoicesButton", "ImportExportPresetsButton", "ExportExportPresetsButton" })
            {
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), control => control.Name == removed);
            }
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            window.ViewModel.Styles.FontSizeText = "7e-";
            var scriptId = Assert.Single(before.Effects.Presets).Id;
            window.ViewModel.Effects.SelectEffects(scriptId, [scriptId]);
            window.ViewModel.Effects.Source = "effect broken";
            var styleDraft = window.ViewModel.Styles.Draft;
            var effectDraft = window.ViewModel.Effects.Draft;
            Assert.Equal(Assert.Single(before.Styles.Presets).Id, Assert.Single(window.ViewModel.Styles.SelectedIds));
            Assert.Equal(scriptId, Assert.Single(window.ViewModel.Effects.SelectedIds));

            UiTestActions.Click(window, "ExportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(1, dialogs.ExportDialogRequests);
            Assert.Same(before, dialogs.ExportDialogSnapshot);
            Assert.Same(before, context.EffectLibrary.Snapshot);
            Assert.Equal(EffectLibraryPage.TRANSFER, window.CurrentPage);
            Assert.Equal(styleDraft, window.ViewModel.Styles.Draft);
            Assert.Equal(effectDraft, window.ViewModel.Effects.Draft);
            Assert.Equal("7e-", window.ViewModel.Styles.FontSizeText);
            Assert.Equal("effect broken", window.ViewModel.Effects.Source);
            Assert.True(window.ViewModel.Styles.IsDirty);
            Assert.True(window.ViewModel.Effects.IsDirty);
            Assert.Equal(0, dialogs.PresetConfirmationRequests);
            Assert.Equal(0, dialogs.SaveCount);
            Assert.DoesNotContain(dialogs.ExportDialogSnapshot!.Effects.Presets,
                preset => BuiltinEffectScripts.Templates.Any(template => template.Source == preset.Source));
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.TransferCompletion;
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(EffectLibraryExportFormat.PACKAGE, 1, 2)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, 1, 2)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, 1, 0)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, 0, 1)]
    [InlineData(EffectLibraryExportFormat.SOURCE, 0, 1)]
    [InlineData(EffectLibraryExportFormat.SOURCE, 0, 2)]
    public async Task DialogRequestsPublishTheSelectedFormatAndRetainCompleteMetadata(EffectLibraryExportFormat format,
        int styleCount, int effectCount)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false });
        await context.Initialization;
        var fontBytes = (await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "NotoSans.ttf"), TestContext.Current.CancellationToken)).ToImmutableArray();
        var font = new EmbeddedSubtitleFont("NotoSans.ttf", Convert.ToHexStringLower(SHA256.HashData(fontBytes.AsSpan())), fontBytes);
        var family = new FontFamilyBundle("Noto Sans", [font]);
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Portable style", new() { FontFamily = "Noto Sans" },
            new TimingPostProcessorOptions());
        ImmutableArray<SubtitleStylePreset> styles = styleCount == 0 ? [] : [style];
        var effects = Enumerable.Range(0, effectCount).Select(index => Effect($"selected-{index}")).ToImmutableArray();
        await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.UpdateAsync(context.EffectLibrary.Snapshot.Revision,
            current => current with { Styles = new() { Presets = styles }, Effects = new() { Presets = effects }, FontFamilies = styleCount == 0 ? [] : [family] }));
        var before = context.EffectLibrary.Snapshot;
        var output = Path.Combine(environment.DirectoryPath, "output");
        Directory.CreateDirectory(output);
        var singleExtension = format == EffectLibraryExportFormat.PACKAGE ? ".aegilibrary" :
            format == EffectLibraryExportFormat.SOURCE ? ".aegifx" : styleCount == 1 ? ".aegistyles" : ".aegieffect";
        var singlePath = Path.Combine(output, "selected" + singleExtension);
        var dialogs = new StartupTestDialogService { SavePath = singlePath, FolderPath = output };
        dialogs.ExportDialogHandler = (snapshot, exportAsync, token) => exportAsync(new(
            snapshot.Styles.Presets, snapshot.Effects.Presets, format), dialogs, token);
        using var model = new EffectLibraryTransferViewModel();
        using var coordinator = new EffectLibraryTransferCoordinator(context, model, dialogs,
            () => throw new InvalidOperationException("Export should not process drafts."));

        await coordinator.ExportDialogAsync();

        Assert.Null(model.Error);
        Assert.Null(context.LastError);
        Assert.Same(before, context.EffectLibrary.Snapshot);
        Assert.Equal(1, dialogs.ExportDialogRequests);
        Assert.Equal(format != EffectLibraryExportFormat.PACKAGE && styleCount + effectCount > 1 ? 1 : 0, dialogs.FolderRequests);
        Assert.Equal(dialogs.FolderRequests == 0 ? 1 : 0, dialogs.SaveCount);
        if (format == EffectLibraryExportFormat.PACKAGE)
        {
            var package = await EffectLibraryPackageStore.LoadAsync(singlePath);
            AssertStyleEqual(style, Assert.Single(package.Styles.Presets));
            Assert.Equal(font.Data, Assert.Single(Assert.Single(package.FontFamilies).Files).Data);
            Assert.Equal(effects, package.Effects.Presets);
        }
        else if (format == EffectLibraryExportFormat.SOURCE)
        {
            var paths = Directory.GetFiles(output, "*.aegifx");
            Assert.Equal(effectCount, paths.Length);
            var sources = await Task.WhenAll(paths.Select(path => File.ReadAllTextAsync(path)));
            Assert.Equal(effects.Select(preset => preset.Source).Order(), sources.Order());
        }
        else
        {
            var stylePaths = Directory.GetFiles(output, "*.aegistyles");
            var effectPaths = Directory.GetFiles(output, "*.aegieffect");
            Assert.Equal(styleCount, stylePaths.Length);
            Assert.Equal(effectCount, effectPaths.Length);
            if (styleCount > 0)
            {
                var package = await SubtitleStylePresetStore.LoadAsync(stylePaths.Single());
                AssertStyleEqual(style, Assert.Single(package.Styles.Presets));
                Assert.Equal(font.Data, Assert.Single(Assert.Single(package.FontFamilies).Files).Data);
            }
            var exportedEffects = await Task.WhenAll(effectPaths.Select(path => EffectScriptPresetStore.ReadPresetAsync(path)));
            Assert.Equal(effects.OrderBy(preset => preset.Id), exportedEffects.OrderBy(preset => preset.Id));
        }
        Assert.Empty(Directory.EnumerateDirectories(output));
    }

    [AvaloniaTheory]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT, ".aegiexports")]
    [InlineData(EffectLibraryExportFormat.PACKAGE, ".aegilibrary")]
    public async Task SingleEncodingPresetUsesTheChosenFileTypeAndTheSavedSnapshot(EffectLibraryExportFormat format,
        string extension)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false });
        await context.Initialization;
        var preset = new VideoExportPreset(Guid.NewGuid(), "Saved", new() { Quality = 19 });
        await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.UpdateAsync(context.EffectLibrary.Snapshot.Revision,
            current => current with { ExportPresets = new() { Presets = [preset] } }));
        var path = Path.Combine(environment.DirectoryPath, "selected" + extension);
        var dialogs = new StartupTestDialogService { SavePath = path };
        dialogs.ExportDialogHandler = async (snapshot, exportAsync, token) =>
        {
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.UpdateAsync(snapshot.Revision,
                current => current with { ExportPresets = new() { Presets = [preset with { Name = "Changed" }] } }));
            return await exportAsync(new([], [], format) { ExportPresets = snapshot.ExportPresets.Presets }, dialogs, token);
        };
        using var model = new EffectLibraryTransferViewModel();
        using var coordinator = new EffectLibraryTransferCoordinator(context, model, dialogs,
            () => throw new InvalidOperationException("Export should not process drafts."));

        await coordinator.ExportDialogAsync();

        Assert.Null(model.Error);
        Assert.Equal(0, dialogs.FolderRequests);
        Assert.Equal(extension, dialogs.SaveExtension);
        Assert.EndsWith(extension, dialogs.SuggestedSaveName, StringComparison.Ordinal);
        var exported = format == EffectLibraryExportFormat.PACKAGE
            ? (await EffectLibraryPackageStore.LoadAsync(path)).ExportPresets
            : await VideoExportPresetStore.LoadAsync(path);
        Assert.Equal(preset, Assert.Single(exported.Presets));
        Assert.Equal("Changed", Assert.Single(context.EffectLibrary.Snapshot.ExportPresets.Presets).Name);
    }

    [AvaloniaFact]
    public async Task PickerCancellationAndManagedPathFailureCanRetryInTheSameDialogWithoutGlobalErrors()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false });
        await context.Initialization;
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Saved", new() { FontFamily = "Noto Sans" });
        await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new CapturedSubtitleStyle(style,
            [StyleExchangeUiTestFonts.Family])));
        var before = context.EffectLibrary.Snapshot;
        var bytes = await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath);
        var output = Path.Combine(environment.DirectoryPath, "retry.aegistyles");
        var dialogs = new StartupTestDialogService();
        dialogs.ExportDialogHandler = async (snapshot, exportAsync, token) =>
        {
            var request = new EffectLibraryExportRequest(snapshot.Styles.Presets, [], EffectLibraryExportFormat.INDEPENDENT);
            Assert.False(await exportAsync(request, dialogs, token));
            dialogs.SavePath = context.EffectLibrary.ManifestPath;
            await Assert.ThrowsAsync<InvalidDataException>(() => exportAsync(request, dialogs, token));
            Assert.Null(context.LastError);
            Assert.Same(before, context.EffectLibrary.Snapshot);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath, token));
            dialogs.SavePath = output;
            return await exportAsync(request, dialogs, token);
        };
        using var model = new EffectLibraryTransferViewModel();
        using var coordinator = new EffectLibraryTransferCoordinator(context, model, dialogs, () => Task.FromResult(true));

        await coordinator.ExportDialogAsync();

        Assert.Equal(1, dialogs.ExportDialogRequests);
        Assert.Equal(3, dialogs.SaveCount);
        Assert.Equal(style, Assert.Single((await SubtitleStylePresetStore.LoadAsync(output)).Styles.Presets));
        Assert.Null(context.LastError);
        Assert.Null(model.Error);
    }

    [AvaloniaFact]
    public async Task TransferHasOnlySharedActionsAndExportsSavedAndBuiltinSourcesThroughTheSameDialog()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { AutoCheckUpdates = false });
        await context.Initialization;
        var personal = Effect("saved-script");
        await context.RunEffectOperationAsync(() => context.EffectScriptLibrary.UpsertAsync(personal));
        await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(new(Guid.NewGuid(), "Daily", new())));
        var dialogs = new StartupTestDialogService { SavePath = context.EffectLibrary.ManifestPath };
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.TRANSFER);
            var window = coordinator.Window!;
            var view = UiTestActions.Find<EffectLibraryTransferView>(window, "TransferView");
            window.ViewModel.Effects.Source = "effect broken";
            window.UpdateLayout();
            Assert.Equal(new[] { "ImportEffectLibraryButton", "ExportEffectLibraryButton" },
                view.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Name));

            var builtin = window.ViewModel.Effects.Effects.First(item => item.IsBuiltin).Preset;
            var selected = personal;
            dialogs.ExportDialogHandler = async (snapshot, export, token) =>
            {
                await using var picker = new EffectLibraryExportDialogViewModel(snapshot,
                    (request, requestToken) => export(request, dialogs, requestToken), token);
                Assert.Equal(personal, Assert.Single(picker.EffectRoot.Children).Effect);
                picker.SelectedFormat = EffectLibraryExportFormat.SOURCE;
                var script = Assert.Single(picker.Roots.SelectMany(root => root.Children), node => node.Effect == selected);
                script.IsChecked = true;
                Assert.Equal(1, picker.SelectedCount);
                await picker.ExportSelectedCommand.ExecuteAsync(null);
                Assert.Equal(dialogs.SavePath == context.EffectLibrary.ManifestPath, picker.HasError);
                Assert.Equal(!picker.HasError, picker.WasExported);
                return picker.WasExported;
            };
            var original = await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath);
            UiTestActions.Click(window, "ExportEffectLibraryButton");
            await coordinator.TransferCompletion;
            Assert.Equal(original, await File.ReadAllBytesAsync(context.EffectLibrary.ManifestPath));
            Assert.Null(context.LastError);

            foreach (var preset in new[] { personal, builtin })
            {
                selected = preset;
                var output = Path.Combine(environment.DirectoryPath, $"{preset.Id}.aegifx");
                dialogs.SavePath = output;
                UiTestActions.Click(window, "ExportEffectLibraryButton");
                await coordinator.TransferCompletion;
                Assert.Equal(".aegifx", dialogs.SaveExtension);
                Assert.Equal(preset.Source, await File.ReadAllTextAsync(output));
                Assert.False(window.ViewModel.HasError);
            }
            Assert.Equal(3, dialogs.ExportDialogRequests);
            Assert.Equal(0, dialogs.PresetConfirmationRequests);
            Assert.Equal(EffectLibraryPage.TRANSFER, window.CurrentPage);
            Assert.Equal("effect broken", window.ViewModel.Effects.Source);
            Assert.True(window.ViewModel.Effects.IsDirty);
            Assert.Equal(personal, Assert.Single(context.EffectScriptLibrary.Snapshot.Presets));
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.TransferCompletion;
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task NativeExportDialogOwnsItsScopedDialogsAndClosingWaitsForExportCleanup()
    {
        using var environment = new UiTestEnvironment();
        var windows = new List<Window>();
        var owner = new Window();
        owner.Show();
        using var cancellation = new CancellationTokenSource();
        var cleanup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new WindowWorkbenchDialogService(owner, registerWindow: windows.Add);
        var snapshot = new EffectLibrarySnapshot { Styles = new() { Presets = [new(Guid.NewGuid(), "Saved", new())] } };
        var operation = service.ShowEffectLibraryExportAsync(snapshot, async (_, scopedDialogs, token) =>
        {
            Assert.NotSame(service, scopedDialogs);
            await scopedDialogs.ConfirmSettingsRestartAsync(token);
            enteredCleanup.TrySetResult();
            return await cleanup.Task;
        }, cancellation.Token);
        try
        {
            var dialog = Assert.IsType<EffectLibraryExportDialog>(Assert.Single(windows));
            Assert.Same(owner, dialog.Owner);
            var model = Assert.IsType<EffectLibraryExportDialogViewModel>(dialog.DataContext);
            Assert.Equal(0, model.SelectedCount);
            model.SelectAllCommand.Execute(null);
            var export = model.ExportSelectedCommand.ExecuteAsync(null);
            Assert.Equal(2, windows.Count);
            Assert.Same(dialog, windows[1].Owner);
            windows[1].Close();
            await enteredCleanup.Task.WaitAsync(TimeSpan.FromSeconds(5));

            cancellation.Cancel();
            Dispatcher.UIThread.RunJobs();
            Assert.False(operation.IsCompleted);
            cleanup.TrySetResult(true);

            Assert.False(await operation.WaitAsync(TimeSpan.FromSeconds(5)));
            await export;
            Assert.True(model.Completion.IsCompletedSuccessfully);
            Assert.True(model.DisposalCompletion.IsCompletedSuccessfully);
            Assert.All(windows, window => Assert.False(window.IsVisible));
        }
        finally
        {
            cleanup.TrySetResult(false);
            cancellation.Cancel();
            Dispatcher.UIThread.RunJobs();
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            foreach (var window in windows.Where(window => window.IsVisible))
            {
                window.Close();
            }
            owner.Close();
        }
    }

    private static EffectScriptPreset Effect(string id)
    {
        return new(Guid.NewGuid(), "Display " + id,
            BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", $"\"{id}\"", StringComparison.Ordinal));
    }

    private static void AssertStyleEqual(SubtitleStylePreset expected, SubtitleStylePreset actual)
    {
        Assert.Equal(expected, actual);
    }
}

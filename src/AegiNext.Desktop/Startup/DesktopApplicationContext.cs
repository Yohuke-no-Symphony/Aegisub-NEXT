using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application.ColorTags;
using AegiNext.Application.Workspace;
using AegiNext.Application.Presets;
using AegiNext.Core.Projects;
using AegiNext.Export.Presets;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Rendering;
using AegiNext.Desktop.Layouts;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.AudioAnalysis;
using AegiNext.Desktop.Settings.Colors;
using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Updates;
using AegiNext.Desktop.Workspace;
using AegiNext.Media.Analysis;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.SubtitleFormats;
using Avalonia.Styling;

namespace AegiNext.Desktop.Startup;

internal sealed class DesktopApplicationContext : IAsyncDisposable
{
    private readonly Lock lifetime = new();
    private readonly SubtitleFontSelectionService fonts;
    private readonly WorkbenchPreferences? initialPreferences;
    private readonly WorkspaceStateStore<DesktopGlobalWorkspaceState> globalWorkspace;
    private DesktopWorkspacePreferences? savedWorkspacePreferences;
    private readonly HttpClient updateHttpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private WorkbenchPreferences preferences;
    private Task? disposeTask;
    private int queuedStyles;
    private int queuedEffects;
    private int queuedExports;
    private int queuedColorTags;
    private bool closing;
    private Exception? preferencesLoadError;
    private Exception? workspaceLoadError;
    private readonly Dictionary<PersonalLibraryKind, Exception> libraryLoadErrors = [];

    internal DesktopApplicationContext(WorkbenchPreferencesStore? preferencesStore = null,
        WorkbenchPreferences? initialPreferences = null, SubtitleFontSelectionService? fontSelectionService = null,
        IUpdateReleaseSource? updateReleaseSource = null)
    {
        PreferencesStore = preferencesStore ?? new(Environment.GetEnvironmentVariable("AEGINEXT_PREFERENCES_DIRECTORY"));
        globalWorkspace = DesktopGlobalWorkspaceState.Open(PreferencesStore.DirectoryPath);
        ColorPalette = new(globalWorkspace);
        AudioTrackHeights = new(PreferencesStore.DirectoryPath);
        LibraryPaths = new(PreferencesStore.DirectoryPath);
        this.initialPreferences = initialPreferences;
        preferences = initialPreferences ?? new();
        Tasks = new();
        Tasks.MaximumConcurrentTasks = preferences.MaximumConcurrentTasks;
        Updates = new(Tasks, updateReleaseSource ?? new ManifestReleaseSource(updateHttpClient),
            ApplicationVersion.Current, ApplicationVersion.CurrentIdentity);
        fonts = fontSelectionService ?? new(Tasks);
        FontNamePreviews = new(FontNamePreviewCache.GetDirectoryPath(PreferencesStore.DirectoryPath),
            new SystemFontNamePreviewRenderer(() => fonts.Catalog));
        fonts.PreviewProvider = FontNamePreviews;
        preferences.Validate();
        AudioAnalysisBudget = new(preferences.AudioAnalysis.Execution.MaximumWorkers);
        preferencesLoadError = PreferencesStore.LoadError;
        SettingsRestore = new(PreferencesStore.DirectoryPath);
        EffectLibrary = new(LibraryPaths.EffectLibraryDirectory, LibraryPaths.FontsDirectory);
        VoiceLibrary = new(this);
        VoiceTraining = new(this);
        SpeakerEmbeddings = new(PreferencesStore.DirectoryPath, EffectLibrary);
        FontSource = new FontFamilySource(() => fonts.Catalog);
        EffectLibraryTransfer = new(EffectLibrary, FontSource, new FontFamilyValidator());
        StyleLibrary = new(EffectLibrary);
        EffectScriptLibrary = new(EffectLibrary);
        ExportPresetLibrary = new(EffectLibrary);
        ColorTagLibrary = new(LibraryPaths.ColorTagFile);
        RecentProjects = new(PreferencesStore.DirectoryPath, Tasks, deferLoad: true);
        RecentProjects.ErrorChanged += OnRecentProjectsError;
        if (initialPreferences is not null)
        {
            ApplyAppearance(preferences);
        }
        Initialization = InitializeAndLoadFontsAsync(Tasks.Submit(new ApplicationInitializationTask(this)).Completion);
    }

    internal event EventHandler? PreferencesChanged;
    internal event Func<AudioAnalysisOptions, Task>? AudioAnalysisRebuildRequested;
    internal event EventHandler? StylesChanged;
    internal event EventHandler? EffectsChanged;
    internal event EventHandler? ExportPresetsChanged;
    internal event EventHandler? ColorTagsChanged;
    internal event EventHandler? SpeakerLibraryChanged;
    internal event EventHandler? SpeakerModelChanged;
    internal event EventHandler? BusyChanged;
    internal event EventHandler? EffectLibraryLoadErrorChanged;
    internal event EventHandler? ErrorChanged;
    internal event Action<PersonalLibraryKind, Exception>? LibraryOperationFailed;
    internal WorkbenchPreferencesStore PreferencesStore { get; }
    internal ColorPaletteStore ColorPalette { get; }
    internal TimelineAudioTrackHeightStore AudioTrackHeights { get; }
    internal AegiNext.Desktop.Automation.McpDesktopAutomation? McpAutomation { get; set; }
    internal PersonalLibraryPaths LibraryPaths { get; }
    internal EffectLibraryRepository EffectLibrary { get; }
    internal SpeakerVoiceLibraryService VoiceLibrary { get; }
    internal SpeakerVoiceTrainingService VoiceTraining { get; }
    internal SpeakerEmbeddingCache SpeakerEmbeddings { get; }
    internal Exception? VoiceLibraryMigrationError { get; private set; }
    internal EffectLibraryTransferService EffectLibraryTransfer { get; }
    internal FontFamilySource FontSource { get; }
    internal SubtitleStylePresetLibrary StyleLibrary { get; }
    internal EffectScriptPresetLibrary EffectScriptLibrary { get; }
    internal VideoExportPresetLibrary ExportPresetLibrary { get; }
    internal SubtitleColorTagLibrary ColorTagLibrary { get; }
    internal UserSettingsRestoreService SettingsRestore { get; }
    internal RecentProjectService RecentProjects { get; }
    internal AegiTaskService Tasks { get; }
    internal UpdateCheckService Updates { get; }
    internal AudioAnalysisWorkerBudget AudioAnalysisBudget { get; }
    internal SubtitleFontSelectionService Fonts => fonts;
    internal FontNamePreviewCache FontNamePreviews { get; }
    internal IReadOnlyCollection<AegiTaskResource> SettingsResources =>
    [
        AegiTaskResource.DeferredStoragePath(Path.Combine(PreferencesStore.DirectoryPath, "preferences.json")),
        GetLibraryResource(PersonalLibraryKind.COLOR_TAG),
        AegiTaskResource.DeferredStoragePath(Path.Combine(PreferencesStore.DirectoryPath, "recent-projects.json")),
        AegiTaskResource.DeferredStoragePath(Path.Combine(PreferencesStore.DirectoryPath, "layouts.json")),
        AegiTaskResource.Named("settings-restore:" + PreferencesStore.DirectoryPath)
    ];
    internal IReadOnlyCollection<AegiTaskResource> EffectLibraryResources =>
        [GetLibraryResource(PersonalLibraryKind.EFFECT_LIBRARY)];
    internal IReadOnlyCollection<AegiTaskResource> InitializationResources =>
    [
        .. SettingsResources, .. EffectLibraryResources,
        AegiTaskResource.DeferredStoragePath(LibraryPaths.LegacyStyleFile),
        AegiTaskResource.DeferredStoragePath(LibraryPaths.LegacyEffectFile)
    ];
    internal Task Initialization { get; }
    internal WorkspaceLayoutFile InitialLayout { get; private set; } = new();
    internal Exception? LastError { get; private set; }
    internal Exception? SettingsLoadError
    {
        get
        {
            lock (lifetime)
            {
                return preferencesLoadError ?? workspaceLoadError
                    ?? libraryLoadErrors.GetValueOrDefault(PersonalLibraryKind.COLOR_TAG);
            }
        }
    }
    internal Exception? EffectLibraryLoadError
    {
        get
        {
            lock (lifetime)
            {
                return libraryLoadErrors.GetValueOrDefault(PersonalLibraryKind.EFFECT_LIBRARY)
                    ?? libraryLoadErrors.GetValueOrDefault(PersonalLibraryKind.STYLE)
                    ?? libraryLoadErrors.GetValueOrDefault(PersonalLibraryKind.EFFECT)
                    ?? libraryLoadErrors.GetValueOrDefault(PersonalLibraryKind.EXPORT);
            }
        }
    }

    internal WorkbenchPreferences Preferences
    {
        get
        {
            lock (lifetime)
            {
                return preferences;
            }
        }
    }

    internal Task Completion => Tasks.DrainAsync();

    internal bool StylesBusy => Volatile.Read(ref queuedStyles) > 0;
    internal bool EffectsBusy => Volatile.Read(ref queuedEffects) > 0;
    internal bool ExportPresetsBusy => Volatile.Read(ref queuedExports) > 0;
    internal bool ColorTagsBusy => Volatile.Read(ref queuedColorTags) > 0;

    internal void UpdatePreferences(Func<WorkbenchPreferences, WorkbenchPreferences> update) =>
        _ = UpdatePreferencesAsync(update, reportError: true);

    internal Task UpdatePreferencesAsync(Func<WorkbenchPreferences, WorkbenchPreferences> update, bool reportError)
    {
        ArgumentNullException.ThrowIfNull(update);
        WorkbenchPreferences value;
        WorkbenchPreferences previous;
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            value = update(preferences);
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            if (preferences == value)
            {
                return Task.CompletedTask;
            }

            previous = preferences;
            preferences = value;
        }

        Task save;
        try
        {
            Tasks.MaximumConcurrentTasks = value.MaximumConcurrentTasks;
            AudioAnalysisBudget.UpdateMaximumWorkers(value.AudioAnalysis.Execution.MaximumWorkers);
            ApplyAppearance(value, previous);
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            if (AegiTaskExecutionContext.Current is { } stage)
            {
                save = stage.RunStageAsync("Tasks.PreferencesSave", _ => SavePreferencesAsync(value, reportError),
                    [AegiTaskResource.DeferredStoragePath(Path.Combine(PreferencesStore.DirectoryPath, "preferences.json"))]);
            }
            else
            {
                save = Tasks.Submit(new PreferencesWriteTask(this, value, reportError)).Completion;
            }
        }
        return save;
    }

    internal Task RebuildAudioAnalysisAsync(AudioAnalysisPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        UpdatePreferences(current => current with { AudioAnalysis = value });
        var options = new AudioAnalysisOptions { Recipe = value.Recipe, Execution = value.Execution };
        var subscribers = AudioAnalysisRebuildRequested?.GetInvocationList()
            .Cast<Func<AudioAnalysisOptions, Task>>().ToArray() ?? [];
        return Task.WhenAll(subscribers.Select(subscriber => subscriber(options)));
    }

    internal Task RunStyleOperationAsync(Func<Task> operation, bool reportError = true)
    {
        return EnqueueLibraryOperation(operation, PersonalLibraryKind.STYLE, reportError);
    }

    internal Task RunEffectOperationAsync(Func<Task> operation, bool reportError = true)
    {
        return EnqueueLibraryOperation(operation, PersonalLibraryKind.EFFECT, reportError);
    }

    internal Task SaveEffectScriptAsync(EffectScriptPreset preset, EffectScriptPreset? expected)
    {
        return RunEffectOperationAsync(() => EffectLibrary.UpdateEffectsAsync(library =>
        {
            var current = library.Presets.FirstOrDefault(item => item.Id == preset.Id);
            if (current != expected && current != preset)
            {
                throw new InvalidOperationException(Localization.Get("EffectDesigner.ChangedPreset"));
            }
            var others = library.Presets.Where(item => item.Id != preset.Id).Select(item => item.Name);
            if (!LibraryEntryName.IsAvailable(preset.Name, others))
            {
                throw new InvalidOperationException(Localization.Get("Settings.LibraryNameInvalid"));
            }
            return library with
            {
                Presets = current == null ? library.Presets.Add(preset) : library.Presets.Replace(current, preset)
            };
        }), reportError: false);
    }

    internal async Task<EffectLibraryImportPlan> AnalyzeEffectLibraryImportAsync(IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        using var fontSizes = new AssFontSizeResolver(catalog: fonts.Catalog);
        return await EffectLibraryTransfer.AnalyzeImportAsync(paths, cancellationToken, fontSizes).ConfigureAwait(false);
    }

    internal void NotifySpeakerModelChanged()
    {
        SpeakerModelChanged?.Invoke(this, EventArgs.Empty);
        SpeakerLibraryChanged?.Invoke(this, EventArgs.Empty);
    }

    internal Task CommitVoiceModelAsync(AegiNext.Application.Speakers.SpeakerVoiceModel model, AegiTaskExecutionContext task)
    {
        task.EnterCommit();
        return ExecuteLibraryOperationAsync(() => EffectLibrary.AddVoiceModelAsync(model, task.CancellationToken),
            PersonalLibraryKind.EFFECT_LIBRARY, propagateFailure: true, reportError: false);
    }

    internal Task RunEffectLibraryOperationAsync(Func<Task> operation, bool reportError = true)
    {
        return EnqueueLibraryOperation(operation, PersonalLibraryKind.EFFECT_LIBRARY, reportError);
    }

    internal Task RunBackgroundEffectLibraryOperationAsync(Func<Task> operation)
    {
        return EnqueueLibraryOperation(operation, PersonalLibraryKind.EFFECT_LIBRARY, reportError: false, markBusy: false);
    }

    internal Task RunExportPresetOperationAsync(Func<Task> operation, bool reportError = true)
    {
        return EnqueueLibraryOperation(operation, PersonalLibraryKind.EXPORT, reportError);
    }

    internal Task RunColorTagOperationAsync(Func<Task> operation, bool reportError = true)
    {
        return EnqueueLibraryOperation(operation, PersonalLibraryKind.COLOR_TAG, reportError);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (lifetime)
        {
            closing = true;
            disposeTask ??= DisposeCoreAsync();
            return new(disposeTask);
        }
    }

    private Task EnqueueLibraryOperation(Func<Task> operation, PersonalLibraryKind kind, bool reportError, bool markBusy = true)
    {
        ArgumentNullException.ThrowIfNull(operation);
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(closing, this);
        }
        Task ExecuteAsync() => ExecuteLibraryOperationAsync(operation, kind, propagateFailure: true, reportError, markBusy);

        if (AegiTaskExecutionContext.Current is { } parent)
        {
            return parent.RunStageAsync("Tasks.LibraryOperation", _ => ExecuteAsync(), [GetLibraryResource(kind)]);
        }
        return Tasks.Submit(new PersonalLibraryTask(this, kind, ExecuteAsync)).Completion;
    }

    internal AegiTaskResource GetLibraryResource(PersonalLibraryKind kind)
    {
        return AegiTaskResource.DeferredStoragePath(LibraryPaths.GetLibraryPath(kind));
    }

    internal AegiTaskResource GetCanonicalLibraryResource(PersonalLibraryKind kind)
    {
        return AegiTaskResource.StoragePath(LibraryPaths.GetLibraryPath(kind));
    }

    private async Task InitializeAndLoadFontsAsync(Task initialization)
    {
        try
        {
            await initialization;
        }
        catch (ApplicationInitializationRecoveryException)
        {
        }
        if (!closing)
        {
            _ = ObserveFontsAsync();
        }
    }

    private async Task ObserveFontsAsync()
    {
        try
        {
            await fonts.EnsureLoadedAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            ReportError(error);
        }
    }

    internal async Task InitializeAsync(AegiTaskExecutionContext context)
    {
        var systemIsLight = WorkbenchThemeColors.IsSystemLight;
        await context.RunStageAsync("Tasks.SettingsRestore", async _ =>
        {
            await Task.Run(() => SettingsRestoreStartup.ApplyOnce(PreferencesStore.DirectoryPath, systemIsLight));
        });
        var loaded = initialPreferences ?? await Task.Run(() => PreferencesStore.Load(systemIsLight));
        loaded.Validate();
        loaded = await InitializeGlobalWorkspaceAsync(loaded);
        lock (lifetime)
        {
            preferences = loaded;
            preferencesLoadError = PreferencesStore.LoadError;
        }
        Tasks.MaximumConcurrentTasks = loaded.MaximumConcurrentTasks;
        AudioAnalysisBudget.UpdateMaximumWorkers(loaded.AudioAnalysis.Execution.MaximumWorkers);
        ApplyAppearance(loaded);
        PreferencesChanged?.Invoke(this, EventArgs.Empty);
        await RecentProjects.InitializeAsync();
        InitialLayout = await Task.Run(() =>
        {
            using var layoutStore = new WorkspaceLayoutStore(PreferencesStore.DirectoryPath);
            return layoutStore.Load();
        });
        LastError = SettingsRestoreStartup.GetError(PreferencesStore.DirectoryPath) ?? PreferencesStore.LoadError ??
            workspaceLoadError ?? RecentProjects.LastError;
        await context.RunStageAsync("Tasks.EffectLibrary", _ => ExecuteLibraryOperationAsync(async () =>
        {
            await EffectLibrary.LoadAsync();
            try
            {
                await EffectLibrary.MigrateLegacyVoicesAsync(LibraryPaths.LegacyVoiceDirectory, context.CancellationToken);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                VoiceLibraryMigrationError = error;
            }
        }, PersonalLibraryKind.EFFECT_LIBRARY, false));
        await context.RunStageAsync("Tasks.ColorTagLibrary", _ => ExecuteLibraryOperationAsync(
            () => ColorTagLibrary.LoadAsync(CreateDefaultColorTags()), PersonalLibraryKind.COLOR_TAG, false));
        var recoveryErrors = new List<Exception>();
        foreach (var error in new[] { SettingsRestoreStartup.GetError(PreferencesStore.DirectoryPath), preferencesLoadError,
                     workspaceLoadError, RecentProjects.LastError })
        {
            if (error is not null)
            {
                recoveryErrors.Add(error);
            }
        }
        lock (lifetime)
        {
            recoveryErrors.AddRange(libraryLoadErrors.Values);
        }
        if (VoiceLibraryMigrationError is { } voiceError)
        {
            recoveryErrors.Add(new InvalidDataException(Localization.Format("EffectLibrary.VoiceMigrationFailed", voiceError.Message), voiceError));
        }
        if (recoveryErrors.Count > 0)
        {
            throw new ApplicationInitializationRecoveryException(recoveryErrors);
        }
    }

    private async Task ExecuteLibraryOperationAsync(Func<Task> operation, PersonalLibraryKind kind, bool propagateFailure,
        bool reportError = true, bool markBusy = true)
    {
        if (markBusy)
        {
            IncrementLibraryOperations(kind, 1);
            BusyChanged?.Invoke(this, EventArgs.Empty);
        }
        var before = LibrarySnapshot(kind);
        var previousSharedLibrary = kind is PersonalLibraryKind.STYLE or PersonalLibraryKind.EFFECT or PersonalLibraryKind.EFFECT_LIBRARY or PersonalLibraryKind.EXPORT
            ? EffectLibrary.Snapshot : null;
        try
        {
            await operation();
            var after = LibrarySnapshot(kind);
            if (!propagateFailure || !ReferenceEquals(before, after))
            {
                SetLibraryLoadError(kind, null);
                if (previousSharedLibrary is not null)
                {
                    SetLibraryLoadError(PersonalLibraryKind.EFFECT_LIBRARY, null);
                }
            }
            if (previousSharedLibrary is null && !ReferenceEquals(before, after))
            {
                switch (kind)
                {
                    case PersonalLibraryKind.COLOR_TAG:
                        ColorTagsChanged?.Invoke(this, EventArgs.Empty);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (propagateFailure)
            {
                throw;
            }
        }
        catch (Exception error)
        {
            if (!propagateFailure)
            {
                SetLibraryLoadError(kind, error);
            }
            if (reportError)
            {
                LibraryOperationFailed?.Invoke(kind, error);
                ReportError(error);
            }
            if (propagateFailure)
            {
                throw;
            }
        }
        finally
        {
            try
            {
                if (previousSharedLibrary is { } previous && EffectLibrary.Snapshot is { } current && !ReferenceEquals(previous, current))
                {
                    fonts.SetApplicationFonts(current.FontFamilies);
                    if (!ReferenceEquals(previous.Styles, current.Styles))
                    {
                        StylesChanged?.Invoke(this, EventArgs.Empty);
                    }
                    if (!ReferenceEquals(previous.Effects, current.Effects) || previous.Blocks != current.Blocks)
                    {
                        EffectsChanged?.Invoke(this, EventArgs.Empty);
                    }
                    if (!ReferenceEquals(previous.ExportPresets, current.ExportPresets))
                    {
                        ExportPresetsChanged?.Invoke(this, EventArgs.Empty);
                    }
                    if (previous.Voices != current.Voices)
                    {
                        SpeakerLibraryChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
            }
            finally
            {
                if (markBusy)
                {
                    IncrementLibraryOperations(kind, -1);
                    BusyChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }
    }

    private void IncrementLibraryOperations(PersonalLibraryKind kind, int change)
    {
        switch (kind)
        {
            case PersonalLibraryKind.EFFECT_LIBRARY:
                Interlocked.Add(ref queuedExports, change);
                Interlocked.Add(ref queuedStyles, change);
                Interlocked.Add(ref queuedEffects, change);
                break;
            case PersonalLibraryKind.STYLE:
                Interlocked.Add(ref queuedStyles, change);
                break;
            case PersonalLibraryKind.EFFECT:
                Interlocked.Add(ref queuedEffects, change);
                break;
            case PersonalLibraryKind.EXPORT:
                Interlocked.Add(ref queuedExports, change);
                break;
            case PersonalLibraryKind.COLOR_TAG:
                Interlocked.Add(ref queuedColorTags, change);
                break;
        }
    }

    private object LibrarySnapshot(PersonalLibraryKind kind)
    {
        return kind switch
        {
            PersonalLibraryKind.EFFECT_LIBRARY => EffectLibrary.Snapshot,
            PersonalLibraryKind.STYLE => StyleLibrary.Snapshot,
            PersonalLibraryKind.EFFECT => EffectScriptLibrary.Snapshot,
            PersonalLibraryKind.EXPORT => ExportPresetLibrary.Snapshot,
            PersonalLibraryKind.COLOR_TAG => ColorTagLibrary.Snapshot,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private async Task<WorkbenchPreferences> InitializeGlobalWorkspaceAsync(WorkbenchPreferences loaded)
    {
        try
        {
            if ((await globalWorkspace.ReadAsync())?.Preferences is { } stored)
            {
                var effective = stored.Apply(loaded);
                effective.Validate();
                savedWorkspacePreferences = stored;
                if (PreferencesStore.MigratedColors && initialPreferences is null)
                {
                    await PreferencesStore.SaveFormalPreferencesAsync(loaded);
                }
                return effective;
            }

            var workspace = DesktopWorkspacePreferences.Capture(loaded);
            var saved = await globalWorkspace.UpdateAsync(state => state.Preferences is null
                ? state with { Preferences = workspace } : state);
            var applied = (saved.Preferences ?? workspace).Apply(loaded);
            applied.Validate();
            savedWorkspacePreferences = saved.Preferences;
            if (File.Exists(Path.Combine(PreferencesStore.DirectoryPath, "preferences.json")) &&
                PreferencesStore.LoadError is null)
            {
                await PreferencesStore.SaveFormalPreferencesAsync(loaded);
            }
            return applied;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            lock (lifetime)
            {
                workspaceLoadError = error;
            }
            return loaded;
        }
    }

    internal async Task SavePreferencesAsync(WorkbenchPreferences value, bool reportError = true)
    {
        try
        {
            var workspace = DesktopWorkspacePreferences.Capture(value);
            if (workspace != savedWorkspacePreferences)
            {
                try
                {
                    await globalWorkspace.UpdateAsync(state => state with { Preferences = workspace });
                    savedWorkspacePreferences = workspace;
                    lock (lifetime)
                    {
                        workspaceLoadError = null;
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                {
                    lock (lifetime)
                    {
                        workspaceLoadError = error;
                    }
                    await PreferencesStore.SaveAsync(value);
                    if (!reportError)
                    {
                        throw;
                    }
                    ReportError(error);
                    return;
                }
            }
            await PreferencesStore.SaveFormalPreferencesAsync(value);
            lock (lifetime)
            {
                preferencesLoadError = null;
            }
        }
        catch (Exception error) when (reportError)
        {
            ReportError(error);
            throw;
        }
    }

    private void SetLibraryLoadError(PersonalLibraryKind kind, Exception? error)
    {
        lock (lifetime)
        {
            if (ReferenceEquals(libraryLoadErrors.GetValueOrDefault(kind), error))
            {
                return;
            }
            if (error is null)
            {
                libraryLoadErrors.Remove(kind);
            }
            else
            {
                libraryLoadErrors[kind] = error;
            }
        }
        if (kind != PersonalLibraryKind.COLOR_TAG)
        {
            EffectLibraryLoadErrorChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ReportError(Exception error)
    {
        LastError = error;
        ErrorChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRecentProjectsError(object? sender, EventArgs e)
    {
        if (RecentProjects.LastError is { } error)
        {
            ReportError(error);
        }
    }

    private static void ApplyAppearance(WorkbenchPreferences value, WorkbenchPreferences? previous = null)
    {
        if (!string.Equals(value.Language, previous?.Language, StringComparison.OrdinalIgnoreCase))
        {
            WorkbenchCompositionRoot.ApplyLanguagePreference(value.Language);
        }
        if (Avalonia.Application.Current is not { } application)
        {
            return;
        }

        application.RequestedThemeVariant = value.Theme switch
        {
            WorkbenchTheme.LIGHT => ThemeVariant.Light,
            WorkbenchTheme.DARK => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        if (previous is null || previous.AccentColor != value.AccentColor || previous.LightAccentColor != value.LightAccentColor ||
            previous.LightPalette != value.LightPalette || previous.DarkPalette != value.DarkPalette)
        {
            WorkbenchThemeColors.Apply(application, value.LightAccentColor, value.LightPalette, value.AccentColor, value.DarkPalette);
        }
    }

    private static ImmutableArray<SubtitleColorTag> CreateDefaultColorTags()
    {
        return
        [
            new() { Name = Localization.Get("Settings.ColorTagDefault.Red"), ColorHex = "#FF3B30" },
            new() { Name = Localization.Get("Settings.ColorTagDefault.Orange"), ColorHex = "#FF9500" },
            new() { Name = Localization.Get("Settings.ColorTagDefault.Yellow"), ColorHex = "#FFCC00" },
            new() { Name = Localization.Get("Settings.ColorTagDefault.Green"), ColorHex = "#34C759" },
            new() { Name = Localization.Get("Settings.ColorTagDefault.Blue"), ColorHex = "#007AFF" },
            new() { Name = Localization.Get("Settings.ColorTagDefault.Purple"), ColorHex = "#AF52DE" },
            new() { Name = Localization.Get("Settings.ColorTagDefault.Gray"), ColorHex = "#8E8E93" }
        ];
    }

    private async Task DisposeCoreAsync()
    {
        await Updates.DisposeAsync();
        updateHttpClient.Dispose();
        foreach (var task in Tasks.GetSnapshots().Where(value => !value.IsFinished && value.CanCancel))
        {
            Tasks.RequestCancel(task.Id);
        }
        await Tasks.DisposeAsync();
        await FontNamePreviews.DisposeAsync();
        await SpeakerEmbeddings.DisposeAsync();
        AudioAnalysisBudget.Dispose();
        RecentProjects.ErrorChanged -= OnRecentProjectsError;
        await RecentProjects.DisposeAsync();
        StyleLibrary.Dispose();
        EffectScriptLibrary.Dispose();
        EffectLibrary.Dispose();
        ExportPresetLibrary.Dispose();
        ColorTagLibrary.Dispose();
        SettingsRestore.Dispose();
        AudioTrackHeights.Dispose();
        PreferencesStore.Dispose();
        PreferencesChanged = null;
        AudioAnalysisRebuildRequested = null;
        StylesChanged = null;
        EffectsChanged = null;
        SpeakerLibraryChanged = null;
        SpeakerModelChanged = null;
        ExportPresetsChanged = null;
        ColorTagsChanged = null;
        BusyChanged = null;
        EffectLibraryLoadErrorChanged = null;
        ErrorChanged = null;
        LibraryOperationFailed = null;
    }
}

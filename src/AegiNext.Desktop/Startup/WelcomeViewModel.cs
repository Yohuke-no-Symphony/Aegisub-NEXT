using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Startup;

internal sealed class WelcomeViewModel : ObservableObject, IDisposable
{
    private readonly RecentProjectService history;
    private string searchText = string.Empty;
    private RecentProjectListItem[] projects = [];
    private WelcomeListItem[] items = [];
    private RecentProjectListItem? selectedProject;
    private WelcomePhase phase;
    private string? error;
    private string title = Localization.Get("Welcome.Title");

    internal WelcomeViewModel(RecentProjectService history, Func<Task> createProject,
        Func<string?, Task> openProject, Func<Task> openSettings, Func<EffectLibraryPage, Task>? openEffectLibrary = null,
        Action? openAbout = null, Func<Task>? checkUpdates = null, Func<Task>? openEffectDesigner = null)
    {
        this.history = history;
        NewProjectCommand = new(createProject, CanStart);
        OpenProjectCommand = new(() => openProject(null), CanStart);
        OpenSelectedProjectCommand = new(() => openProject(SelectedProject!.Path),
            () => CanStart() && SelectedProject is { IsUnavailable: false });
        SettingsCommand = new(openSettings, CanStart);
        AboutCommand = new(() => openAbout?.Invoke(), () => CanStart() && openAbout is not null);
        CheckUpdatesCommand = new(() => checkUpdates?.Invoke() ?? Task.CompletedTask, () => CanStart() && checkUpdates is not null);
        EffectDesignerCommand = new(() => openEffectDesigner!(), () => CanStart() && openEffectDesigner is not null);
        StyleLibraryCommand = new(() => openEffectLibrary!(EffectLibraryPage.STYLES), () => CanStart() && openEffectLibrary is not null);
        EffectScriptsCommand = new(() => openEffectLibrary!(EffectLibraryPage.EFFECTS), () => CanStart() && openEffectLibrary is not null);
        VoiceLibraryCommand = new(() => openEffectLibrary!(EffectLibraryPage.VOICES), () => CanStart() && openEffectLibrary is not null);
        ExportPresetLibraryCommand = new(() => openEffectLibrary!(EffectLibraryPage.EXPORT_PRESETS), () => CanStart() && openEffectLibrary is not null);
        EffectLibraryTransferCommand = new(() => openEffectLibrary!(EffectLibraryPage.TRANSFER), () => CanStart() && openEffectLibrary is not null);
        RemoveProjectCommand = new(async item =>
        {
            if (item is not null)
            {
                await history.RemoveAsync(item.Path);
            }
        }, item => CanStart() && item is not null);
        ToggleProjectPinCommand = new(async item =>
        {
            if (item is not null)
            {
                await history.SetPinnedAsync(item.Path, !item.IsPinned);
            }
        }, item => CanStart() && item is not null);
        history.Changed += OnHistoryChanged;
        Localization.LanguageChanged += OnLanguageChanged;
        RefreshProjects();
    }

    public AsyncRelayCommand NewProjectCommand { get; }
    public AsyncRelayCommand OpenProjectCommand { get; }
    public AsyncRelayCommand OpenSelectedProjectCommand { get; }
    public AsyncRelayCommand SettingsCommand { get; }
    public RelayCommand AboutCommand { get; }
    public AsyncRelayCommand CheckUpdatesCommand { get; }
    public AsyncRelayCommand EffectDesignerCommand { get; }
    public AsyncRelayCommand StyleLibraryCommand { get; }
    public AsyncRelayCommand EffectScriptsCommand { get; }
    public AsyncRelayCommand VoiceLibraryCommand { get; }
    public AsyncRelayCommand ExportPresetLibraryCommand { get; }
    public AsyncRelayCommand EffectLibraryTransferCommand { get; }
    public AsyncRelayCommand<RecentProjectListItem> RemoveProjectCommand { get; }
    public AsyncRelayCommand<RecentProjectListItem> ToggleProjectPinCommand { get; }
    public IReadOnlyList<RecentProjectListItem> Projects => projects;
    public IReadOnlyList<WelcomeListItem> Items => items;
    public bool HasProjects => !IsInitializing && projects.Length > 0;
    public bool IsEmpty => !IsInitializing && projects.Length == 0;
    public string Title => title;
    public string EmptyTitle => Localization.Get(string.IsNullOrWhiteSpace(SearchText)
        ? "Welcome.NoRecentProjects" : "Welcome.NoMatchingProjects");
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public bool IsBusy => Phase != WelcomePhase.READY;
    public bool CanInteract => !IsBusy;
    public bool IsInitializing => Phase == WelcomePhase.INITIALIZING;
    public bool IsLoading => Phase is WelcomePhase.INITIALIZING or WelcomePhase.OPENING_PROJECT or WelcomePhase.CREATING_PROJECT;
    public string LoadingMessage => Phase switch
    {
        WelcomePhase.INITIALIZING => Localization.Get("Welcome.Initializing"),
        WelcomePhase.OPENING_PROJECT => Localization.Get("Welcome.OpeningProject"),
        WelcomePhase.CREATING_PROJECT => Localization.Get("Welcome.CreatingProject"),
        _ => string.Empty
    };

    public string SearchText
    {
        get => searchText;
        set
        {
            if (SetProperty(ref searchText, value ?? string.Empty))
            {
                RefreshProjects();
            }
        }
    }

    public RecentProjectListItem? SelectedProject
    {
        get => selectedProject;
        set
        {
            if (SetProperty(ref selectedProject, value))
            {
                OnPropertyChanged(nameof(SelectedItem));
                OpenSelectedProjectCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public WelcomeListItem? SelectedItem
    {
        get => SelectedProject;
        set
        {
            if (value is null or RecentProjectListItem)
            {
                SelectedProject = value as RecentProjectListItem;
            }
            else
            {
                OnPropertyChanged(nameof(SelectedItem));
            }
        }
    }

    internal WelcomePhase Phase
    {
        get => phase;
        set
        {
            var wasBusy = IsBusy;
            if (!SetProperty(ref phase, value))
            {
                return;
            }

            OnPropertyChanged(nameof(LoadingMessage));
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(IsInitializing));
            OnPropertyChanged(nameof(HasProjects));
            OnPropertyChanged(nameof(IsEmpty));
            if (wasBusy != IsBusy)
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(CanInteract));
                NewProjectCommand.NotifyCanExecuteChanged();
                OpenProjectCommand.NotifyCanExecuteChanged();
                OpenSelectedProjectCommand.NotifyCanExecuteChanged();
                SettingsCommand.NotifyCanExecuteChanged();
                AboutCommand.NotifyCanExecuteChanged();
                CheckUpdatesCommand.NotifyCanExecuteChanged();
                EffectDesignerCommand.NotifyCanExecuteChanged();
                StyleLibraryCommand.NotifyCanExecuteChanged();
                EffectScriptsCommand.NotifyCanExecuteChanged();
                VoiceLibraryCommand.NotifyCanExecuteChanged();
                ExportPresetLibraryCommand.NotifyCanExecuteChanged();
                EffectLibraryTransferCommand.NotifyCanExecuteChanged();
                RemoveProjectCommand.NotifyCanExecuteChanged();
                ToggleProjectPinCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? Error
    {
        get => error;
        internal set
        {
            if (SetProperty(ref error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    internal void RefreshAvailability()
    {
        if (IsInitializing)
        {
            return;
        }
        foreach (var project in projects)
        {
            project.Refresh();
        }
        OpenSelectedProjectCommand.NotifyCanExecuteChanged();
    }

    private bool CanStart() => !IsBusy;
    private void OnHistoryChanged(object? sender, EventArgs e) => RefreshProjects();

    internal void RefreshProjects()
    {
        var selectedPath = SelectedProject?.Path;
        var query = SearchText.Trim();
        projects = history.Entries.Where(entry => query.Length == 0 ||
                entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(entry => new RecentProjectListItem(entry)).ToArray();
        var rows = new List<WelcomeListItem>(projects.Length + 2);
        AppendSection(rows, "Welcome.PinnedProjects", projects.Where(project => project.IsPinned).ToArray());
        AppendSection(rows, "Welcome.RecentProjects", projects.Where(project => !project.IsPinned).ToArray());
        items = rows.ToArray();
        OnPropertyChanged(nameof(Projects));
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyTitle));
        SelectedProject = projects.FirstOrDefault(item => item.Path == selectedPath) ?? projects.FirstOrDefault();
    }

    private static void AppendSection(List<WelcomeListItem> rows, string titleKey, RecentProjectListItem[] section)
    {
        if (section.Length == 0)
        {
            return;
        }

        rows.Add(new WelcomeProjectSection(titleKey));
        rows.AddRange(section);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        title = Localization.Get("Welcome.Title");
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(LoadingMessage));
        foreach (var section in items.OfType<WelcomeProjectSection>())
        {
            section.RefreshLanguage();
        }
        RefreshAvailability();
    }

    public void Dispose()
    {
        history.Changed -= OnHistoryChanged;
        Localization.LanguageChanged -= OnLanguageChanged;
    }
}

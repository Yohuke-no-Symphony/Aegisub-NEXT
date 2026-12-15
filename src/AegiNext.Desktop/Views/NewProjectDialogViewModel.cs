using AegiNext.Application;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Views;

internal sealed class NewProjectDialogViewModel : ObservableObject, IDisposable
{
    private readonly Func<ProjectCreationRequest, CancellationToken, Task<ProjectOpenResult>> create;
    private readonly Func<CancellationToken, Task<string?>> selectLocation;
    private readonly CancellationTokenSource cancellation;
    private string projectName = Localization.Get("Workbench.Untitled");
    private string projectLocation;
    private string? previewPath;
    private string? errorKey;
    private Exception? error;
    private bool isBusy;
    private bool isCreating;
    private bool disposed;

    internal NewProjectDialogViewModel(string workspaceRoot,
        Func<ProjectCreationRequest, CancellationToken, Task<ProjectOpenResult>> create,
        Func<CancellationToken, Task<string?>> selectLocation, CancellationToken cancellationToken = default)
    {
        this.create = create;
        this.selectLocation = selectLocation;
        projectLocation = workspaceRoot;
        cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CreateCommand = new(CreateAsync, CanStart);
        BrowseCommand = new(BrowseAsync, CanStart);
        Localization.LanguageChanged += OnLanguageChanged;
        RefreshPreview();
    }

    internal event EventHandler? Created;
    internal Func<string, CancellationToken, Task>? PresentOperationError { get; set; }
    internal bool WasCreated { get; private set; }
    internal Task Completion => Task.WhenAll(CreateCommand.ExecutionTask ?? Task.CompletedTask,
        BrowseCommand.ExecutionTask ?? Task.CompletedTask);

    /// <summary>Created the filled-in project. If it fails, keep entering the information as it is.</summary>
    public AsyncRelayCommand CreateCommand { get; }

    /// <summary>Select the parent directory of the project.</summary>
    public AsyncRelayCommand BrowseCommand { get; }

    /// <summary>The name of the item that the user has filled in.</summary>
    public string ProjectName
    {
        get => projectName;
        set
        {
            if (SetProperty(ref projectName, value ?? string.Empty))
            {
                RefreshPreview();
                SetError(null);
            }
        }
    }

    /// <summary>The draft input for the parent directory where the project is located.</summary>
    public string ProjectLocation
    {
        get => projectLocation;
        set
        {
            if (SetProperty(ref projectLocation, value ?? string.Empty))
            {
                RefreshPreview();
                SetError(null);
            }
        }
    }

    /// <summary>The final project path calculated based on the current input values.</summary>
    public string PathPreview => previewPath is null ? string.Empty
        : Localization.Format("Workbench.ProjectPathPreview", previewPath);

    /// <summary>Creating or selecting a directory is in progress.</summary>
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                OnPropertyChanged(nameof(CanInteract));
                CreateCommand.NotifyCanExecuteChanged();
                BrowseCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>The project creation request has been committed and is now waiting for results.</summary>
    public bool IsCreating
    {
        get => isCreating;
        private set => SetProperty(ref isCreating, value);
    }

    /// <summary>Allow editing the currently created draft.</summary>
    public bool CanInteract => !IsBusy && !disposed;

    /// <summary>There is a validation error or an issue with the creation.</summary>
    public string? Error => errorKey is null ? error?.Message : Localization.Get(errorKey);

    /// <summary>Is it necessary to display any fields or errors that occur during storage?</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    private bool CanStart() => !disposed && !IsBusy && !cancellation.IsCancellationRequested;

    private ProjectCreationRequest GetRequest() => new(ProjectName.Trim(), ProjectLocation.Trim());

    private void RefreshPreview()
    {
        try
        {
            previewPath = ProjectCreationService.GetProjectPath(GetRequest());
        }
        catch (Exception failure) when (failure is ArgumentException or IOException)
        {
            previewPath = null;
        }
        OnPropertyChanged(nameof(PathPreview));
    }

    private async Task CreateAsync()
    {
        if (!CanStart())
        {
            return;
        }
        var token = cancellation.Token;
        var request = GetRequest();
        try
        {
            ProjectCreationService.Validate(request);
        }
        catch (ArgumentException validationError)
        {
            SetError(validationError.ParamName == nameof(ProjectCreationRequest.Name)
                ? string.IsNullOrWhiteSpace(ProjectName) ? "Workbench.NewProjectNameRequired" : "Workbench.NewProjectNameInvalid"
                : string.IsNullOrWhiteSpace(ProjectLocation) ? "Workbench.NewProjectLocationRequired" : "Workbench.NewProjectLocationInvalid");
            return;
        }
        catch (IOException)
        {
            SetError("Workbench.NewProjectDirectoryExists");
            return;
        }
        IsBusy = true;
        SetError(null);
        IsCreating = true;
        Exception? failure = null;
        var creationFailed = false;
        try
        {
            var result = await create(request, token);
            WasCreated = result.Status == ProjectOpenStatus.OPENED;
            if (disposed || token.IsCancellationRequested)
            {
                return;
            }
            if (result.Status == ProjectOpenStatus.OPENED)
            {
                Created?.Invoke(this, EventArgs.Empty);
            }
            else if (result.Status == ProjectOpenStatus.FAILED)
            {
                creationFailed = true;
                failure = result.Error;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            creationFailed = true;
            failure = exception;
        }
        finally
        {
            IsCreating = false;
            if (!disposed)
            {
                IsBusy = false;
            }
        }
        if (creationFailed)
        {
            await PresentFailureAsync(failure, token);
        }
    }

    private async Task BrowseAsync()
    {
        if (!CanStart())
        {
            return;
        }
        var token = cancellation.Token;
        IsBusy = true;
        Exception? failure = null;
        try
        {
            var selected = await selectLocation(token);
            if (!disposed && !token.IsCancellationRequested && selected is not null)
            {
                ProjectLocation = selected;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            if (!disposed)
            {
                IsBusy = false;
            }
        }
        if (failure is not null)
        {
            await PresentFailureAsync(failure, token);
        }
    }

    private Task PresentFailureAsync(Exception? failure, CancellationToken cancellationToken)
    {
        if (disposed || cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }
        if (PresentOperationError is { } present)
        {
            return present(failure?.Message ?? Localization.Get("Workbench.NewProjectFailed"), cancellationToken);
        }
        SetError(failure is null ? "Workbench.NewProjectFailed" : null, failure);
        return Task.CompletedTask;
    }

    private void SetError(string? key, Exception? failure = null)
    {
        errorKey = key;
        error = failure;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PathPreview));
        OnPropertyChanged(nameof(Error));
    }

    /// <summary>Cancel the incomplete creation process and release the language subscriptions.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        Localization.LanguageChanged -= OnLanguageChanged;
        cancellation.Cancel();
        cancellation.Dispose();
    }
}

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

    /// <summary>创建已填写的项目，失败后保持输入。</summary>
    public AsyncRelayCommand CreateCommand { get; }

    /// <summary>选择项目的父目录。</summary>
    public AsyncRelayCommand BrowseCommand { get; }

    /// <summary>用户填写的项目名称。</summary>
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

    /// <summary>项目所在父目录的输入草稿。</summary>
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

    /// <summary>按当前输入计算的最终项目路径。</summary>
    public string PathPreview => previewPath is null ? string.Empty
        : Localization.Format("Workbench.ProjectPathPreview", previewPath);

    /// <summary>创建或目录选择正在进行。</summary>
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

    /// <summary>项目创建请求已提交并在等待结果。</summary>
    public bool IsCreating
    {
        get => isCreating;
        private set => SetProperty(ref isCreating, value);
    }

    /// <summary>允许编辑当前创建草稿。</summary>
    public bool CanInteract => !IsBusy && !disposed;

    /// <summary>当前校验或创建错误。</summary>
    public string? Error => errorKey is null ? error?.Message : Localization.Get(errorKey);

    /// <summary>是否需要显示字段或存储错误。</summary>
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

    /// <summary>取消未完成创建并释放语言订阅。</summary>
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

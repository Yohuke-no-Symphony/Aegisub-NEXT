using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Colors;
using AegiNext.Desktop.Views;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WindowWorkbenchDialogService : IWorkbenchDialogService
{
    private readonly Func<Window> ownerProvider;
    private readonly Func<IStorageProvider>? storageProvider;
    private readonly Action<Window>? registerWindow;

    /// <summary>重命名项目素材项；取消或关闭返回空值。</summary>
    public Task<string?> RenameAssetItemAsync(string name, CancellationToken cancellationToken = default)
    {
        return RenameAssetAsync(name, "Workbench.RenameAsset", "Workbench.AssetName", cancellationToken);
    }

    /// <summary>重命名项目素材分类；取消或关闭返回空值。</summary>
    public Task<string?> RenameAssetFolderAsync(string name, CancellationToken cancellationToken = default)
    {
        return RenameAssetAsync(name, "Workbench.RenameAssetFolder", "Workbench.AssetFolderName", cancellationToken);
    }

    /// <summary>确认删除素材分类，保留子文件夹和源文件。</summary>
    public Task<bool> ConfirmAssetFolderDeletionAsync(string name, CancellationToken cancellationToken = default)
    {
        return ConfirmAsync(CreateCommonArgs("Workbench.RemoveAssetFolder",
            () => Localization.Format("Workbench.AssetFolderDeletionConfirmation", name), cancellationToken) with
        {
            IconKind = MessageBoxIcon.WARN,
            DefaultAction = MessageBoxAction.CANCEL,
            OkButtonTextProvider = () => Localization.Get("Workbench.Delete")
        });
    }

    internal WindowWorkbenchDialogService(Window owner, Func<IStorageProvider>? storageProvider = null,
        Action<Window>? registerWindow = null) : this(() => owner, storageProvider, registerWindow)
    {
    }

    internal WindowWorkbenchDialogService(Func<Window> ownerProvider, Func<IStorageProvider>? storageProvider = null,
        Action<Window>? registerWindow = null)
    {
        this.ownerProvider = ownerProvider;
        this.storageProvider = storageProvider;
        this.registerWindow = registerWindow;
    }
    /// <summary>在所属窗口选择本地文件；取消时返回空路径。</summary>
    public async Task<string?> OpenFileAsync(string title, string typeName, string[] patterns)
    {
        var files = await (storageProvider?.Invoke() ?? ownerProvider().StorageProvider).OpenFilePickerAsync(new()
        {
            Title = Localization.Get("Workbench." + (title)), AllowMultiple = false,
            FileTypeFilter = [new(Localization.Get("Workbench." + (typeName))) { Patterns = patterns }]
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath() ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
    }

    /// <summary>选择多个本地文件，取消时返回空集合。</summary>
    public async Task<IReadOnlyList<string>> OpenFilesAsync(string title, string typeName, string[] patterns)
    {
        var files = await (storageProvider?.Invoke() ?? ownerProvider().StorageProvider).OpenFilePickerAsync(new()
        {
            Title = Localization.Get("Workbench." + title), AllowMultiple = true,
            FileTypeFilter = [new(Localization.Get("Workbench." + typeName)) { Patterns = patterns }]
        });
        return files.Select(file => file.TryGetLocalPath() ??
            throw new NotSupportedException(Localization.Get("Preview.LocalFile"))).ToArray();
    }

    /// <summary>选择批量导出的本地目标目录。</summary>
    public async Task<string?> OpenFolderAsync(string title)
    {
        var folders = await (storageProvider?.Invoke() ?? ownerProvider().StorageProvider).OpenFolderPickerAsync(new()
        {
            Title = Localization.Get("Workbench." + title), AllowMultiple = false
        });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath() ??
            throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
    }

    /// <summary>输入并确认指定范围的整数；取消请求会关闭窗口。</summary>
    public async Task<int?> ShowIntegerInputAsync(IntegerInputRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TitleKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LabelKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.HintKey);
        var result = await ShowMessageBox.InputNumber(new()
        {
            Owner = ownerProvider(),
            RegisterWindow = registerWindow,
            CancellationToken = cancellationToken,
            TitleProvider = () => Localization.Get(request.TitleKey),
            LabelProvider = () => Localization.Get(request.LabelKey),
            HintProvider = () => Localization.Get(request.HintKey),
            IsInt = true,
            Value = request.InitialValue,
            Minimum = request.Minimum,
            Maximum = request.Maximum,
            EnableLabelDrag = true
        });
        return result.Value is { } value ? checked((int)value) : null;
    }

    /// <summary>询问个人样式或脚本草稿：保存、恢复或取消切换。</summary>
    public Task<int> ConfirmPresetChangesAsync(bool effects)
    {
        return ConfirmPresetChangesAsync(effects ? "Settings.UnsavedEffectText" : "Settings.UnsavedStyleText");
    }

    /// <summary>询问压制预设草稿：保存、恢复或取消切换。</summary>
    public Task<int> ConfirmExportPresetChangesAsync()
    {
        return ConfirmPresetChangesAsync("Settings.UnsavedExportPresetText");
    }

    /// <summary>询问个人颜色标签草稿：保存、恢复或取消切换。</summary>
    public Task<int> ConfirmColorTagChangesAsync()
    {
        return ConfirmPresetChangesAsync("Settings.UnsavedColorTagsText");
    }

    /// <summary>提示下次启动恢复个人设置；取消请求会关闭确认窗口。</summary>
    public Task<bool> ConfirmSettingsRestartAsync(CancellationToken cancellationToken = default)
    {
        return ConfirmAsync(CreateCommonArgs("Settings.TransferRestartTitle",
            () => Localization.Get("Settings.TransferRestartMessage"), cancellationToken) with
        {
            CancelButtonTextProvider = () => Localization.Get("Settings.TransferLater"),
            OkButtonTextProvider = () => Localization.Get("Settings.TransferCloseNow")
        });
    }

    /// <summary>确认用随包的 AegiNext Skill 替换目标文件。</summary>
    public Task<bool> ConfirmMcpSkillReplacementAsync(string targetPath, CancellationToken cancellationToken)
    {
        return ConfirmAsync(CreateCommonArgs("Settings.McpSkillReplaceTitle",
            () => Localization.Get("Settings.McpSkillReplacePrompt"), cancellationToken) with
        {
            Detail = targetPath,
            IconKind = MessageBoxIcon.WARN,
            DefaultAction = MessageBoxAction.CANCEL,
            OkButtonTextProvider = () => Localization.Get("Settings.McpSkillReplace")
        });
    }

    /// <summary>选择带指定扩展名的本地保存路径，并由系统确认覆盖。</summary>
    public async Task<string?> SaveFileAsync(string title, string typeName, string[] patterns, string extension, string suggestedName,
        string? suggestedDirectory = null)
    {
        var provider = storageProvider?.Invoke() ?? ownerProvider().StorageProvider;
        var startLocation = suggestedDirectory is null ? null : await provider.TryGetFolderFromPathAsync(suggestedDirectory);
        var file = await provider.SaveFilePickerAsync(new()
        {
            Title = Localization.Get("Workbench." + title),
            SuggestedStartLocation = startLocation,
            SuggestedFileName = suggestedName.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? suggestedName[..^extension.Length] : suggestedName,
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = [new(Localization.Get("Workbench." + typeName)) { Patterns = patterns }], ShowOverwritePrompt = true
        });
        return file is null ? null : file.TryGetLocalPath() ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
    }

    /// <summary>显示可复制的错误原因；所属工程关闭时取消等待并关闭提示。</summary>
    public Task ShowErrorAsync(string titleKey, string message, CancellationToken cancellationToken = default) =>
        ShowErrorCoreAsync(titleKey, message, true, cancellationToken);

    /// <summary>显示本次操作的可复制错误。</summary>
    public Task ShowOperationErrorAsync(string titleKey, string message, CancellationToken cancellationToken = default) =>
        ShowErrorCoreAsync(titleKey, message, false, cancellationToken);

    private Task ShowErrorCoreAsync(string titleKey, string message, bool logged, CancellationToken cancellationToken)
    {
        return ShowMessageBox.Common(CreateCommonArgs(titleKey, cancellationToken: cancellationToken) with
        {
            Detail = message,
            FooterProvider = logged ? () => Localization.Get("Workbench.ErrorDetailsLogged") : null,
            IconKind = MessageBoxIcon.ERROR
        });
    }

    /// <summary>填写项目创建信息，等待用户通过创建窗口完成或取消。</summary>
    public async Task<bool> ShowNewProjectAsync(string workspaceRoot,
        Func<ProjectCreationRequest, CancellationToken, Task<ProjectOpenResult>> create,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        NewProjectDialog? dialog = null;
        using var model = new NewProjectDialogViewModel(workspaceRoot, create, async token =>
        {
            token.ThrowIfCancellationRequested();
            var folders = await (storageProvider?.Invoke() ?? dialog!.StorageProvider).OpenFolderPickerAsync(new()
            {
                Title = Localization.Get("Workbench.BrowseProjectLocation"), AllowMultiple = false
            });
            token.ThrowIfCancellationRequested();
            return folders.Count == 0 ? null : folders[0].TryGetLocalPath()
                ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
        }, cancellationToken);
        dialog = new(model);
        registerWindow?.Invoke(dialog);
        var answer = dialog.ShowDialog<bool>(ownerProvider());
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close(false)));
        var accepted = false;
        try
        {
            accepted = await answer;
        }
        finally
        {
            model.Dispose();
            await model.Completion;
        }
        return accepted || model.WasCreated;
    }

    /// <summary>展示具体字幕转换损失；取消请求会关闭确认窗口。</summary>
    public Task<bool> ConfirmSubtitleConversionAsync(SubtitleConversionReview review, CancellationToken cancellationToken = default)
    {
        return ConfirmAsync(CreateCommonArgs("Workbench.SubtitleConversionTitle",
            () => $"{Localization.Get("Workbench.SubtitleConversionText")}{Environment.NewLine}{Environment.NewLine}{review.FormatSummary()}",
            cancellationToken) with
        {
            DetailProvider = review.FormatDetails,
            IconKind = MessageBoxIcon.WARN,
            OkButtonTextProvider = () => Localization.Get("Workbench.ContinueConversion")
        });
    }

    /// <summary>等待用户决定如何处理项目的未保存修改。</summary>
    public async Task<int> ConfirmUnsavedAsync()
    {
        var result = await ShowUnsavedChangesAsync("Workbench.UnsavedText");
        return result.Action switch
        {
            MessageBoxAction.OK => 1,
            MessageBoxAction.THIRD => 2,
            _ => 0
        };
    }

    public async Task<ProjectOpenMode> ChooseProjectOpenModeAsync(CancellationToken cancellationToken = default)
    {
        var result = await ShowMessageBox.Common(CreateCommonArgs("Workbench.OpenProject", cancellationToken: cancellationToken) with
        {
            IconKind = MessageBoxIcon.NONE,
            ShowCancel = true,
            ShowThird = true,
            OkButtonTextProvider = () => Localization.Get("Workbench.OpenProjectInCurrentWindow"),
            ThirdButtonTextProvider = () => Localization.Get("Workbench.OpenProjectInNewWindow")
        });
        return result.Action switch
        {
            MessageBoxAction.OK => ProjectOpenMode.CURRENT,
            MessageBoxAction.THIRD => ProjectOpenMode.NEW,
            _ => ProjectOpenMode.CANCEL
        };
    }

    /// <summary>确认是否在媒体不可用时继续打开项目；取消请求会关闭确认窗口。</summary>
    public Task<bool> ConfirmUnavailableMediaAsync(string mediaPath, string reason, CancellationToken cancellationToken)
    {
        return ConfirmAsync(CreateCommonArgs("Workbench.UnavailableMediaTitle",
            () => Localization.Format("Workbench.UnavailableMediaText", Localization.Get("Workbench.File"), Localization.Get("Workbench.Open")),
            cancellationToken) with
        {
            Detail = mediaPath + Environment.NewLine + reason,
            IconKind = MessageBoxIcon.WARN,
            DefaultAction = MessageBoxAction.CANCEL,
            OkButtonTextProvider = () => Localization.Get("Workbench.ContinueOpening")
        });
    }

    /// <summary>决定是否将更换的轨道预设同步到现有片段；默认仅更新后续创建样式。</summary>
    public async Task<TrackStyleUpdateDecision> ConfirmTrackStyleChangeAsync(string trackName, string presetName, int subtitleCount)
    {
        var result = await ShowMessageBox.Common(CreateCommonArgs("Workbench.TrackStyleChangeTitle",
            () => Localization.Format("Workbench.TrackStyleChangeText", trackName, presetName, subtitleCount)) with
        {
            DefaultAction = MessageBoxAction.THIRD,
            ShowCancel = true,
            ShowThird = true,
            OkButtonTextProvider = () => Localization.Get("Workbench.Yes"),
            ThirdButtonTextProvider = () => Localization.Get("Workbench.No")
        });
        return result.Action switch
        {
            MessageBoxAction.OK => TrackStyleUpdateDecision.UPDATE_EXISTING,
            MessageBoxAction.THIRD => TrackStyleUpdateDecision.DEFAULT_ONLY,
            _ => TrackStyleUpdateDecision.CANCEL
        };
    }

    /// <summary>确认删除冻结的预设选择或未保存草稿；关闭时默认取消。</summary>
    public Task<bool> ConfirmPresetDeletionAsync(PresetDeletionRequest request, CancellationToken cancellationToken = default)
    {
        return ConfirmLibraryDeletionAsync(() => request.IsDraftOnly
                ? Localization.Get("Settings.DiscardPresetDraftConfirmation")
                : Localization.Format("Settings.DeletePresetsConfirmation", request.Names.Length),
            string.Join(Environment.NewLine, request.Names), cancellationToken);
    }

    public Task<bool> ConfirmVoiceDeletionAsync(string messageKey, string speakerName, CancellationToken cancellationToken)
    {
        return ConfirmLibraryDeletionAsync(() => Localization.Get(messageKey), speakerName, cancellationToken);
    }

    /// <summary>确认删除字幕轨道及全部内容；取消请求会关闭窗口，默认选择取消。</summary>
    public Task<bool> ConfirmTrackDeletionAsync(string trackName, int subtitleCount, CancellationToken cancellationToken)
    {
        return ConfirmAsync(CreateCommonArgs("Workbench.DeleteTrack",
            () => Localization.Format("Workbench.DeleteTrackConfirmation", trackName, subtitleCount), cancellationToken) with
        {
            IconKind = MessageBoxIcon.WARN,
            DefaultAction = MessageBoxAction.CANCEL,
            OkButtonTextProvider = () => Localization.Get("Workbench.Delete")
        });
    }

    internal static CommonMessageBoxArgs CreateUnsavedChangesArgs(Window owner, string messageKey = "Workbench.UnsavedText")
    {
        return new()
        {
            Owner = owner,
            TitleProvider = () => Localization.Get("Workbench.UnsavedTitle"),
            MessageProvider = () => Localization.Get(messageKey),
            IconKind = MessageBoxIcon.QUESTION,
            ShowCancel = true,
            ShowThird = true,
            DefaultAction = MessageBoxAction.CANCEL,
            OkButtonTextProvider = () => Localization.Get("Workbench.Save"),
            ThirdButtonTextProvider = () => Localization.Get("Workbench.Discard")
        };
    }

    private CommonMessageBoxArgs CreateCommonArgs(string titleKey, Func<string>? messageProvider = null,
        CancellationToken cancellationToken = default)
    {
        return new()
        {
            Owner = ownerProvider(),
            RegisterWindow = registerWindow,
            CancellationToken = cancellationToken,
            TitleProvider = () => Localization.Get(titleKey),
            MessageProvider = messageProvider,
            IconKind = MessageBoxIcon.QUESTION
        };
    }

    internal static void AttachColorPicker(Window owner, ColorPaletteStore palette, Action<Window>? registerWindow)
    {
        var dialogs = new WindowWorkbenchDialogService(owner, registerWindow: registerWindow);
        owner.SetValue(ColorDraftInput.OpenPickerProperty, async (value, alphaEnabled, token) =>
        {
            SceneColor? selected = null;
            try
            {
                selected = await dialogs.PromptColorAsync("ColorPicker.Title", string.Empty, value, palette, alphaEnabled, token);
                if (selected is { } color && !token.IsCancellationRequested)
                {
                    await palette.RememberAsync(color);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                if (!token.IsCancellationRequested)
                {
                    await dialogs.ShowErrorAsync("ColorPicker.Title", error.Message, token);
                }
            }
            return selected;
        });
    }

    /// <summary>打开使用本地共享色板的颜色输入窗口。</summary>
    public async Task<SceneColor?> PromptColorAsync(string titleKey, string label, SceneColor value, ColorPaletteStore palette,
        bool isAlphaEnabled, CancellationToken cancellationToken = default)
    {
        var colors = await palette.ReadAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await ShowMessageBox.InputColor(new()
        {
            Owner = ownerProvider(),
            RegisterWindow = registerWindow,
            CancellationToken = cancellationToken,
            TitleProvider = () => Localization.Get(titleKey),
            Label = label,
            Value = value,
            IsAlphaEnabled = isAlphaEnabled,
            Palette = colors,
            SaveSlotAsync = palette.SaveSlotAsync
        });
        return result.Value;
    }

    /// <summary>确认新增素材或预设的名称，取消时返回空值。</summary>
    public async Task<string?> PromptLibraryNameAsync(string titleKey, string labelKey, string suggestedName,
        Func<string, bool> isNameAvailable, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var result = await ShowMessageBox.InputString(new()
        {
            Owner = ownerProvider(),
            RegisterWindow = registerWindow,
            CancellationToken = cancellationToken,
            TitleProvider = () => Localization.Get(titleKey),
            LabelProvider = () => Localization.Get(labelKey),
            Value = suggestedName,
            Trim = true,
            RejectBlank = true,
            RejectControlCharacters = true,
            OnValidation = isNameAvailable,
            ValidationErrorKey = "Settings.LibraryNameInvalid"
        });
        return result.Value;
    }

    private async Task<string?> RenameAssetAsync(string name, string titleKey, string placeholderKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await ShowMessageBox.InputString(new()
        {
            Owner = ownerProvider(),
            RegisterWindow = registerWindow,
            CancellationToken = cancellationToken,
            TitleProvider = () => Localization.Get(titleKey),
            LabelProvider = () => Localization.Get(placeholderKey),
            Value = name,
            MaxLength = 256,
            RejectBlank = true,
            RejectControlCharacters = true,
            Trim = true
        });
        return result.Value;
    }

    private static async Task<bool> ConfirmAsync(CommonMessageBoxArgs args)
    {
        var result = await ShowMessageBox.Common(args with { ShowCancel = true });
        return result.IsConfirmed;
    }

    private Task<bool> ConfirmLibraryDeletionAsync(Func<string> messageProvider, string detail, CancellationToken cancellationToken)
    {
        return ConfirmAsync(CreateCommonArgs("Settings.Delete", messageProvider, cancellationToken) with
        {
            Detail = detail,
            IconKind = MessageBoxIcon.WARN,
            DefaultAction = MessageBoxAction.CANCEL,
            OkButtonTextProvider = () => Localization.Get("Settings.Delete")
        });
    }

    private Task<CommonMessageBoxResult> ShowUnsavedChangesAsync(string messageKey)
    {
        return ShowMessageBox.Common(CreateUnsavedChangesArgs(ownerProvider(), messageKey) with { RegisterWindow = registerWindow });
    }

    private async Task<int> ConfirmPresetChangesAsync(string messageKey)
    {
        var result = await ShowUnsavedChangesAsync(messageKey);
        return result.Action switch
        {
            MessageBoxAction.OK => 0,
            MessageBoxAction.THIRD => 1,
            _ => 2
        };
    }
}

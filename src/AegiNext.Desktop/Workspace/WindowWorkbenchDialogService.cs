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

    /// <summary>Rename the project material items; cancel or disable them to return empty values.</summary>
    public Task<string?> RenameAssetItemAsync(string name, CancellationToken cancellationToken = default)
    {
        return RenameAssetAsync(name, "Workbench.RenameAsset", "Workbench.AssetName", cancellationToken);
    }

    /// <summary>Rename the project material categories; cancel or disable the setting to return to an empty value.</summary>
    public Task<string?> RenameAssetFolderAsync(string name, CancellationToken cancellationToken = default)
    {
        return RenameAssetAsync(name, "Workbench.RenameAssetFolder", "Workbench.AssetFolderName", cancellationToken);
    }

    /// <summary>Confirm to delete the material categories. Subfolders and source files will be retained.</summary>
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
    /// <summary>Select the local file in the associated window. If you cancel the selection, an empty path will be returned.</summary>
    public async Task<string?> OpenFileAsync(string title, string typeName, string[] patterns)
    {
        var files = await (storageProvider?.Invoke() ?? ownerProvider().StorageProvider).OpenFilePickerAsync(new()
        {
            Title = Localization.Get("Workbench." + (title)), AllowMultiple = false,
            FileTypeFilter = [new(Localization.Get("Workbench." + (typeName))) { Patterns = patterns }]
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath() ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
    }

    /// <summary>Select multiple local files. If you cancel the selection, an empty collection will be returned.</summary>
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

    /// <summary>Select the local target directory for batch export.</summary>
    public async Task<string?> OpenFolderAsync(string title)
    {
        var folders = await (storageProvider?.Invoke() ?? ownerProvider().StorageProvider).OpenFolderPickerAsync(new()
        {
            Title = Localization.Get("Workbench." + title), AllowMultiple = false
        });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath() ??
            throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
    }

    /// <summary>Enter and confirm the specified range of integers. Canceling the request will close the window.</summary>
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

    /// <summary>Ask for a personal style or script draft: save, restore, or cancel the switch.</summary>
    public Task<int> ConfirmPresetChangesAsync(bool effects)
    {
        return ConfirmPresetChangesAsync(effects ? "Settings.UnsavedEffectText" : "Settings.UnsavedStyleText");
    }

    /// <summary>Resolve a pending character name before changing the current selection.</summary>
    public Task<int> ConfirmVoiceRenameAsync() => ConfirmPresetChangesAsync("EffectLibrary.UnsavedVoiceName");

    /// <summary>Ask about the rendered video export preset: Save, restore, or cancel the switch.</summary>
    public Task<int> ConfirmExportPresetChangesAsync()
    {
        return ConfirmPresetChangesAsync("Settings.UnsavedExportPresetText");
    }

    /// <summary>Draft of the personal color label: Save, restore, or cancel the switch.</summary>
    public Task<int> ConfirmColorTagChangesAsync()
    {
        return ConfirmPresetChangesAsync("Settings.UnsavedColorTagsText");
    }

    /// <summary>Prompted to restore personal settings upon next startup. Canceling the request will close the confirmation window.</summary>
    public Task<bool> ConfirmSettingsRestartAsync(CancellationToken cancellationToken = default)
    {
        return ConfirmAsync(CreateCommonArgs("Settings.TransferRestartTitle",
            () => Localization.Get("Settings.TransferRestartMessage"), cancellationToken) with
        {
            CancelButtonTextProvider = () => Localization.Get("Settings.TransferLater"),
            OkButtonTextProvider = () => Localization.Get("Settings.TransferCloseNow")
        });
    }

    /// <summary>Confirm using the AegiNext skill of the accompanying package to replace the target file.</summary>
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

    /// <summary>Select a local storage path with the specified file extension, and have the system confirm the overwrite operation.</summary>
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

    /// <summary>Displays reproducible error causes; cancels waiting and closes the prompt when the associated project is closed.</summary>
    public Task ShowErrorAsync(string titleKey, string message, CancellationToken cancellationToken = default) =>
        ShowErrorCoreAsync(titleKey, message, true, cancellationToken);

    /// <summary>Displays the error messages related to this operation.</summary>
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

    /// <summary>Fill in the project creation details, and wait for users to complete or cancel the process through the creation window.</summary>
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

    /// <summary>Show the specific subtitle conversion losses; canceling the request will close the confirmation window.</summary>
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

    /// <summary>Wait for the user to decide how to handle any unsaved changes to the project.</summary>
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

    /// <summary>Confirm whether to continue opening the project when media is unavailable. Canceling the request will close the confirmation window.</summary>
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

    /// <summary>Decide whether to synchronize the preset of the replaced track with the existing clip; by default, only subsequent creations will be updated.</summary>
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

    /// <summary>Confirm whether to delete the preset that has been frozen or not save the draft; by default, it will be canceled when closing.</summary>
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

    /// <summary>Confirm to delete the subtitle track and all associated content; canceling the request will close the window. The default option is to cancel the operation.</summary>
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

    /// <summary>Open the color input window that allows you to use local shared color palettes.</summary>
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

    /// <summary>Confirm the name of the new material or preset. If canceled, return an empty value.</summary>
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

using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Export;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the feedback from rendered video export, default output settings, and session closure boundaries.</summary>
public sealed class ExportWorkflowFeedbackUiTests
{
    /// <summary>If the encoding fails, only a message will be displayed and recorded once. Then, the process can be resumed by allowing for retries.</summary>
    [AvaloniaFact]
    public async Task EncodingFailureShowsOneDialogAndLogAndRestoresCommands()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Dialogs.ResolveOutput(context.OutputPath);
        var session = context.Session;
        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var error = new InvalidOperationException("Encoder unavailable 中文");

        context.ExportService.Fail(error);
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();

        Assert.Equal(error.Message, Assert.Single(context.Dialogs.ErrorMessages));
        var entry = Assert.Single(session.Journal.Entries, value => value.Summary.Contains(error.Message, StringComparison.Ordinal));
        Assert.Contains(error.ToString(), entry.Details, StringComparison.Ordinal);
        Assert.Same(error, session.LastError);
        Assert.False(session.ViewModel.Export.IsRunning);
        Assert.False(session.ViewModel.Export.ProgressVisible);
        Assert.Contains(error.Message, session.ViewModel.Export.Status, StringComparison.Ordinal);
        Assert.True(session.ViewModel.GetCommand(WorkbenchCommand.EXPORT_VIDEO).CanExecute(null));
        Localization.SetLanguage("zh-CN");
        Assert.StartsWith("压制失败：", session.ViewModel.Export.Status, StringComparison.Ordinal);
        Assert.Contains(error.Message, session.ViewModel.Export.Status, StringComparison.Ordinal);
        var failedStatus = session.ViewModel.Export.Status;
        context.ExportService.Report(new(99, new(19), 0.95, "encoding", "late encoder"));
        context.Flush();
        Assert.Equal(failedStatus, session.ViewModel.Export.Status);
    }

    /// <summary>Even when the input validation fails, the reason is also displayed; correcting the input allows for successful rendering of the video export.</summary>
    [AvaloniaFact]
    public async Task InvalidInputShowsErrorAndCorrectedInputCanExport()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        var session = context.Session;
        session.ViewModel.Export.QualityText = "invalid";

        await session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Single(context.Dialogs.ErrorMessages);
        Assert.Equal(0, context.Dialogs.SaveRequests);
        Assert.Equal(0, context.ExportService.RequestCount);
        Assert.Equal("QualityInput", session.ViewModel.InvalidFieldKey);
        Assert.False(session.ViewModel.Export.ProgressVisible);
        session.ViewModel.Export.QualityText = "20";
        context.Dialogs.ResolveOutput(context.OutputPath);
        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(context.Dialogs.ErrorMessages);
        Assert.Equal(Localization.Get("Workbench.Exported"), session.ViewModel.Export.Status);
        Assert.Null(session.LastError);
    }

    /// <summary>Selecting the output option fails, but a prompt is given once. Then, the available state for rendering video export is restored.</summary>
    [AvaloniaFact]
    public async Task PickerFailureShowsErrorAndClearsChoosingState()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        var error = new IOException("Cannot choose output");
        context.Dialogs.PickerError = error;

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Equal(error.Message, Assert.Single(context.Dialogs.ErrorMessages));
        Assert.False(context.Session.Export.IsChoosingOutput);
        Assert.False(context.Session.ViewModel.Export.ProgressVisible);
        Assert.True(context.Session.ViewModel.GetCommand(WorkbenchCommand.EXPORT_VIDEO).CanExecute(null));
        Assert.Equal(0, context.ExportService.RequestCount);
    }

    /// <summary>Failed to prepare task resources. The system has reported an error, and no attempt has been made to implement error handling mechanisms.</summary>
    [AvaloniaFact]
    public async Task TaskSubmissionFailureShowsErrorWithoutStartingEncoding()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Dialogs.ResolveOutput("\0");

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Single(context.Dialogs.ErrorMessages);
        Assert.IsType<ArgumentException>(context.Session.LastError);
        Assert.False(context.Session.ViewModel.Export.IsRunning);
        Assert.False(context.Session.ViewModel.Export.ProgressVisible);
        Assert.True(context.Session.ViewModel.GetCommand(WorkbenchCommand.EXPORT_VIDEO).CanExecute(null));
        Assert.Equal(0, context.ExportService.RequestCount);
    }

    /// <summary>The rendered video export saves the project by default, and it is recommended to use file names with timestamps.</summary>
    [AvaloniaFact]
    public async Task SavedProjectSuggestsOutputDirectoryAndTimestampedProjectName()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        var directory = Path.GetDirectoryName(context.OutputPath)!;
        context.Session.SetProjectLocation(Path.Combine(directory, "项目.aeginext"), directory);
        context.Dialogs.ResolveOutput(null);

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Matches(@"^项目-\d{8}-\d{6}\.mp4$", context.Dialogs.SuggestedFileName);
        Assert.True(Directory.Exists(Path.Combine(directory, "output")));
        Assert.Equal(Path.Combine(directory, "output"), context.Dialogs.SuggestedDirectory);
        Assert.Empty(context.Dialogs.ErrorMessages);
        Assert.Equal(0, context.ExportService.RequestCount);
    }

    /// <summary>Failed to create the default output directory. No selector was opened, and encoding also failed to be initiated.</summary>
    [AvaloniaFact]
    public async Task OutputDirectoryCreationFailureIsReportedBeforeOpeningPicker()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        var directory = Path.GetDirectoryName(context.OutputPath)!;
        context.Session.SetProjectLocation(Path.Combine(directory, "项目.aeginext"), directory);
        var blockingPath = Path.Combine(directory, "output");
        await File.WriteAllTextAsync(blockingPath, "Keep this file");

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Single(context.Dialogs.ErrorMessages);
        Assert.IsAssignableFrom<IOException>(context.Session.LastError);
        Assert.Equal("Keep this file", await File.ReadAllTextAsync(blockingPath));
        Assert.Equal(0, context.Dialogs.SaveRequests);
        Assert.Equal(0, context.ExportService.RequestCount);
    }

    /// <summary>Projects that are not saved will be deleted from the temporary project directory, which is recommended to be closed.</summary>
    [AvaloniaFact]
    public async Task UnsavedProjectDoesNotSuggestScratchOutputDirectory()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Dialogs.ResolveOutput(null);

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Null(context.Dialogs.SuggestedDirectory);
        Assert.False(Directory.Exists(Path.Combine(context.Session.ScratchDirectory, "output")));
        Assert.Empty(context.Dialogs.ErrorMessages);
    }

    /// <summary>After selecting MKV, the panel will be saved to the directory and path confirmed by the user.</summary>
    [AvaloniaFact]
    public async Task ExplicitMkvOutputOverridesDefaultSuggestion()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        var directory = Path.GetDirectoryName(context.OutputPath)!;
        context.Session.SetProjectLocation(Path.Combine(directory, "项目.aeginext"), directory);
        context.Session.ViewModel.Export.SelectedContainer = VideoContainerFormat.MKV;
        var selected = Path.ChangeExtension(context.OutputPath, ".mkv");
        context.Dialogs.ResolveOutput(selected);

        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        var request = await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(selected, request.OutputPath);
        Assert.Equal(Path.Combine(directory, "output"), context.Dialogs.SuggestedDirectory);
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(context.Dialogs.ErrorMessages);
    }

    /// <summary>Neither selecting items nor actively canceling the encoding process will cause any error messages to be displayed.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDoesNotShowError(bool afterStarting)
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Dialogs.ResolveOutput(afterStarting ? context.OutputPath : null);
        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        if (afterStarting)
        {
            await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await context.Session.CancelExportAsync();
            await context.ExportService.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
            context.ExportService.Release();
        }
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(context.Dialogs.ErrorMessages);
        Assert.Null(context.Session.LastError);
    }

    /// <summary>Closing the project will close any error windows that are still pending confirmation, preventing resource blocking and freeing up resources.</summary>
    [AvaloniaFact]
    public async Task ClosingCancelsPendingErrorDialogAndDrainsExport()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Dialogs.PendingErrorAcknowledgement = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Dialogs.PickerError = new IOException("Picker failed");
        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.Dialogs.ErrorShown.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(operation.IsCompleted);
        Assert.True(await context.Session.RequestCloseAsync(context.Layouts.FlushAsync).WaitAsync(TimeSpan.FromSeconds(5)));
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, context.ExportService.DisposeCount);
    }
}

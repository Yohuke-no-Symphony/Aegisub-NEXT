using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Panels.Export;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the method of displaying subtitles independently, the retention of the draft, and the lifecycle of workbench tasks.</summary>
public sealed class SubtitleMuxUiTests
{
    /// <summary>For the method selection, hide the burning parameters. Keep selecting the language and layout refresh options, as well as the identity and original draft.</summary>
    [AvaloniaFact]
    public async Task MethodSelectionHidesEncodingControlsAndPreservesDraftsAcrossLanguageAndLayout()
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "字幕" });
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var model = context.Session.ViewModel.Export;
        var selector = view.FindControl<ComboBox>("ExportMethodCombo")!;
        var encoding = view.FindControl<Control>("BurnInSettings")!;
        var hint = view.FindControl<TextBlock>("SubtitleMuxHint")!;
        var choice = model.Methods.Single(value => value.Method == ExportMethod.SUBTITLE_MUX);
        var snapshot = context.Editor.Snapshot;
        UiTestActions.Find<NumericDraftInput>(view, "QualityInput").RawText = "unfinished quality";
        UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput").RawText = "unfinished bitrate";
        UiTestActions.Find<NumericDraftInput>(view, "AudioBitrateInput").RawText = "unfinished audio";
        Assert.True(encoding.IsEffectivelyVisible);
        Assert.False(hint.IsEffectivelyVisible);

        selector.SelectedItem = choice;
        context.Flush();

        Assert.Equal(ExportMethod.SUBTITLE_MUX, model.SelectedMethod);
        Assert.False(encoding.IsEffectivelyVisible);
        Assert.True(hint.IsEffectivelyVisible);
        var englishLabel = choice.Label;
        Localization.SetLanguage("zh-CN");
        context.Flush();

        Assert.Same(choice, selector.SelectedItem);
        Assert.Same(choice, model.SelectedMethodChoice);
        Assert.NotEqual(englishLabel, choice.Label);
        Assert.True(await context.Layouts.ApplyPresetAsync(WorkspaceLayoutPresets.TIMING));
        Assert.True(await context.Layouts.ApplyPresetAsync(WorkspaceLayoutPresets.ENCODE));
        context.Flush();
        Assert.Equal(ExportMethod.SUBTITLE_MUX, model.SelectedMethod);
        selector.SelectedItem = model.Methods.Single(value => value.Method == ExportMethod.BURN_IN);
        context.Flush();

        Assert.True(encoding.IsEffectivelyVisible);
        Assert.False(hint.IsEffectivelyVisible);
        Assert.Equal("unfinished quality", model.QualityText);
        Assert.Equal("unfinished bitrate", model.VideoBitrateText);
        Assert.Equal("unfinished audio", model.AudioBitrateText);
        Assert.Same(snapshot, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>Hiding the illegally burned draft does not prevent the mux from working properly. After burning, the original input still needs to be corrected.</summary>
    [AvaloniaFact]
    public async Task HiddenInvalidEncodingDraftsPermitMuxButStillBlockBurnIn()
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "字幕" });
        await context.InitializeAsync();
        var model = context.Session.ViewModel.Export;
        var snapshot = context.Editor.Snapshot;
        model.QualityText = "invalid quality";
        model.VideoBitrateText = "invalid bitrate";
        model.AudioMode = 1;
        model.AudioBitrateText = "invalid audio";
        model.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        context.Dialogs.ResolveOutput(Path.ChangeExtension(context.OutputPath, ".mkv"));

        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        var request = await context.ExportService.MuxEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(snapshot, request.Project);
        Assert.Equal(0, context.ExportService.RequestCount);
        Assert.Equal(1, context.ExportService.MuxRequestCount);
        Assert.Empty(context.Dialogs.ErrorMessages);
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        model.SelectedMethod = ExportMethod.BURN_IN;

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Equal("QualityInput", context.Session.ViewModel.InvalidFieldKey);
        Assert.Single(context.Dialogs.ErrorMessages);
        Assert.Equal(1, context.Dialogs.SaveRequests);
        Assert.Equal(0, context.ExportService.RequestCount);
        Assert.Equal("invalid quality", model.QualityText);
        Assert.Equal("invalid bitrate", model.VideoBitrateText);
        Assert.Equal("invalid audio", model.AudioBitrateText);
        Assert.Same(snapshot, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>Only two mux containers are provided, and by default, MKV is used. The method used during file selection does not affect the frozen requests.</summary>
    [AvaloniaTheory]
    [InlineData(".mkv")]
    [InlineData(".mp4")]
    public async Task MuxPickerUsesSupportedContainersAndFreezesMethodBeforeSelection(string extension)
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "字幕" });
        await context.InitializeAsync();
        var session = context.Session;
        session.ViewModel.Export.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        var snapshot = context.Editor.Snapshot;

        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.Dialogs.SaveShown.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(session.Export.IsChoosingOutput);
        Assert.False(session.ViewModel.Export.CanSelectMethod);
        Assert.Equal<string>(["*.mkv", "*.mp4"], context.Dialogs.Patterns);
        Assert.Equal(".mkv", context.Dialogs.DefaultExtension);
        Assert.EndsWith(".mkv", context.Dialogs.SuggestedFileName, StringComparison.Ordinal);
        session.ViewModel.Export.SelectedMethod = ExportMethod.BURN_IN;
        Assert.Equal(ExportMethod.SUBTITLE_MUX, session.ViewModel.Export.SelectedMethod);
        var output = Path.ChangeExtension(context.OutputPath, extension);
        context.Dialogs.ResolveOutput(output);
        var request = await context.ExportService.MuxEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(output, request.OutputPath);
        Assert.Same(snapshot, request.Project);
        Assert.Equal(session.ProjectDirectory, request.ProjectDirectory);
        Assert.Equal(0, context.ExportService.RequestCount);
        Assert.Equal(1, context.ExportService.MuxRequestCount);
        Assert.Equal(0, context.Dialogs.ConversionRequests);
        context.ExportService.CommitObserver = () =>
        {
            var task = Assert.Single(session.ApplicationContext.Tasks.GetSnapshots(),
                value => value.Name == "Tasks.SubtitleMuxExport");
            Assert.Equal(AegiTaskState.Committing, task.State);
            Assert.False(task.CanCancel);
        };
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();

        Assert.Equal(1, context.ExportService.BeforeCommitCount);
        Assert.False(session.ViewModel.Export.IsRunning);
        Assert.True(session.ViewModel.Export.CanSelectMethod);
        Assert.Equal(1, session.ViewModel.Export.Progress);
        Assert.Equal(Localization.Get("Workbench.Exported"), session.ViewModel.Export.Status);
        Assert.Equal(AegiTaskState.Succeeded, Assert.Single(session.ApplicationContext.Tasks.GetSnapshots(),
            value => value.Name == "Tasks.SubtitleMuxExport").State);
        Assert.Empty(context.Dialogs.ErrorMessages);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>The encapsulation progress supports unknown ratios. If this option is canceled, late progress will be rejected, and the service will be left idle.</summary>
    [AvaloniaFact]
    public async Task MuxProgressAndCancellationDrainWithoutCommittingOrReportingFailure()
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "字幕" });
        await context.InitializeAsync();
        var session = context.Session;
        var model = session.ViewModel.Export;
        model.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        context.Dialogs.ResolveOutput(Path.ChangeExtension(context.OutputPath, ".mkv"));
        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.ExportService.MuxEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(model.IsRunning);
        Assert.True(model.CanCancel);
        Assert.False(session.ViewModel.GetCommand(WorkbenchCommand.EXPORT_VIDEO).CanExecute(null));
        context.ExportService.ReportMux(new(new(5), null, "muxing"));
        context.Flush();
        Assert.True(model.ProgressVisible);
        Assert.True(model.ProgressIndeterminate);
        Assert.Equal(0, model.Progress);
        context.ExportService.ReportMux(new(new(8), 0.4, "muxing"));
        context.Flush();
        Assert.False(model.ProgressIndeterminate);
        Assert.Equal(0.4, model.Progress);

        await session.CancelExportAsync();
        await context.ExportService.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        context.ExportService.ReportMux(new(new(18), 0.9, "muxing"));
        context.Flush();

        Assert.False(operation.IsCompleted);
        Assert.True(model.IsRunning);
        Assert.False(model.CanCancel);
        Assert.Equal(0.4, model.Progress);
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();

        Assert.Equal(1, context.ExportService.CancellationCount);
        Assert.Equal(0, context.ExportService.BeforeCommitCount);
        Assert.False(model.IsRunning);
        Assert.False(model.ProgressVisible);
        Assert.True(session.ViewModel.GetCommand(WorkbenchCommand.EXPORT_VIDEO).CanExecute(null));
        Assert.Equal(AegiTaskState.Cancelled, Assert.Single(session.ApplicationContext.Tasks.GetSnapshots(),
            value => value.Name == "Tasks.SubtitleMuxExport").State);
        Assert.Empty(context.Dialogs.ErrorMessages);
        Assert.Null(session.LastError);
    }

    /// <summary>When the process is closed, the mux tasks are canceled and emptied before the preview and services are released.</summary>
    [AvaloniaFact]
    public async Task ClosingCancelsMuxAndWaitsBeforeDisposingResources()
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "字幕" });
        await context.InitializeAsync();
        var session = context.Session;
        session.ViewModel.Export.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        context.Dialogs.ResolveOutput(Path.ChangeExtension(context.OutputPath, ".mkv"));
        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.ExportService.MuxEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var close = session.RequestCloseAsync(context.Layouts.FlushAsync);
        await context.ExportService.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(close.IsCompleted);
        Assert.False(operation.IsCompleted);
        Assert.Equal(0, context.SourceDisposeCount);
        Assert.Equal(0, context.ExportService.DisposeCount);
        context.ExportService.Release();
        Assert.True(await close.WaitAsync(TimeSpan.FromSeconds(5)));
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        await session.DisposeAsync();

        Assert.Equal(1, context.SourceDisposeCount);
        Assert.Equal(1, context.ExportService.DisposeCount);
        Assert.Equal(0, context.ExportService.BeforeCommitCount);
        Assert.Empty(context.Dialogs.ErrorMessages);
    }

    /// <summary>Close the confirmation of the unconverted data, and complete the release before starting the selector or mux service.</summary>
    [AvaloniaFact]
    public async Task ClosingCancelsPendingConversionReviewWithoutStartingMux()
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "Styled 字幕", Style = new() { Bold = true } });
        await context.InitializeAsync();
        var session = context.Session;
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Dialogs.PendingConversion = confirmation;
        session.ViewModel.Export.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        try
        {
            await context.Dialogs.ConversionShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(operation.IsCompleted);
            Assert.False(session.ViewModel.Export.CanSelectMethod);

            var close = session.RequestCloseAsync(context.Layouts.FlushAsync);
            await context.Dialogs.ConversionCancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(await close.WaitAsync(TimeSpan.FromSeconds(5)));
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(confirmation.Task.IsCompleted);
            Assert.Equal(1, context.Dialogs.ConversionRequests);
            Assert.Equal(0, context.Dialogs.SaveRequests);
            Assert.Equal(0, context.ExportService.MuxRequestCount);
            Assert.Equal(0, context.ExportService.RequestCount);
            Assert.Equal(0, context.ExportService.BeforeCommitCount);
            Assert.Equal(1, context.SourceDisposeCount);
            Assert.Equal(1, context.ExportService.DisposeCount);
            Assert.Empty(context.Dialogs.ErrorMessages);
            Assert.Null(session.LastError);
        }
        finally
        {
            confirmation.TrySetResult(false);
        }
    }

    /// <summary>The loss of the plain text appearance can only be accepted after proper consideration. Do not modify the project or the target in any way.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppearanceLossReviewMustBeAcceptedBeforeMuxStarts(bool accept)
    {
        var subtitle = new SubtitleLine { Text = "Styled 字幕", Style = new() { Bold = true } };
        await using var context = new ExportWorkspaceTestContext(subtitle);
        await context.InitializeAsync();
        var snapshot = context.Editor.Snapshot;
        var output = Path.ChangeExtension(context.OutputPath, ".mkv");
        context.Session.ViewModel.Export.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        context.Dialogs.ConversionChoice = accept;
        context.Dialogs.ResolveOutput(output);
        if (!accept)
        {
            await File.WriteAllTextAsync(output, "Existing destination");
        }

        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        if (accept)
        {
            await context.ExportService.MuxEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            context.ExportService.Release();
        }
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, context.Dialogs.ConversionRequests);
        var review = Assert.IsType<SubtitleConversionReview>(context.Dialogs.ConversionReview);
        Assert.Contains(review.Diagnostics, value => value.Code == "Srt.Appearance" && value.SubtitleId == subtitle.Id);
        Assert.Equal(subtitle.Id, Assert.Single(review.Subtitles).Id);
        Assert.Equal(accept ? 1 : 0, context.ExportService.MuxRequestCount);
        Assert.Equal(0, context.ExportService.RequestCount);
        if (!accept)
        {
            Assert.Equal("Existing destination", await File.ReadAllTextAsync(output));
        }
        Assert.Same(snapshot, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.Empty(context.Dialogs.ErrorMessages);
    }

    /// <summary>If the encapsulation fails, only a single prompt will be given, and the command can be resumed. The delayed progress will not overwrite the failed state.</summary>
    [AvaloniaFact]
    public async Task MuxFailureRestoresCommandsAndRejectsLateProgress()
    {
        await using var context = new ExportWorkspaceTestContext(new() { Text = "字幕" });
        await context.InitializeAsync();
        var session = context.Session;
        session.ViewModel.Export.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        context.Dialogs.ResolveOutput(Path.ChangeExtension(context.OutputPath, ".mp4"));
        var operation = session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        await context.ExportService.MuxEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var error = new InvalidOperationException("Source subtitle codec cannot be copied 中文");

        context.ExportService.Fail(error);
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();

        Assert.Equal(error.Message, Assert.Single(context.Dialogs.ErrorMessages));
        Assert.Same(error, session.LastError);
        Assert.False(session.ViewModel.Export.IsRunning);
        Assert.False(session.ViewModel.Export.ProgressVisible);
        Assert.True(session.ViewModel.GetCommand(WorkbenchCommand.EXPORT_VIDEO).CanExecute(null));
        Assert.Equal(0, context.ExportService.BeforeCommitCount);
        var failedStatus = session.ViewModel.Export.Status;
        context.ExportService.ReportMux(new(new(19), 0.95, "muxing"));
        context.Flush();
        Assert.Equal(failedStatus, session.ViewModel.Export.Status);
        Assert.Contains(error.Message, failedStatus, StringComparison.Ordinal);
        Assert.Equal(AegiTaskState.Failed, Assert.Single(session.ApplicationContext.Tasks.GetSnapshots(),
            value => value.Name == "Tasks.SubtitleMuxExport").State);
    }
}

using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Export;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class ExportEncodingModeUiTests
{
    [AvaloniaFact]
    public async Task HardwareToggleShowsBitratePreservesOptionsAndExportsImmutableModeSnapshot()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var vm = context.Session.ViewModel.Export;
        var toggle = UiTestActions.Find<CheckBox>(view, "HardwareEncoderToggle");
        var crf = UiTestActions.Find<NumericDraftInput>(view, "QualityInput");
        var bitrate = UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput");
        Assert.False(vm.UseHardwareEncoder);
        Assert.True(crf.IsEffectivelyVisible);
        Assert.False(bitrate.IsEffectivelyVisible);
        UiTestCapture.CaptureExportPanel(context.Owner, "cpu-crf");
        toggle.IsChecked = true;
        bitrate.RawText = "12.5";
        crf.RawText = "pending CPU quality";
        context.Flush();
        Assert.True(vm.UseHardwareEncoder);
        Assert.False(crf.IsEffectivelyVisible);
        Assert.True(bitrate.IsEffectivelyVisible);
        UiTestCapture.CaptureExportPanel(context.Owner, "hardware-vbr");
        Assert.True(await context.Layouts.ApplyPresetAsync(WorkspaceLayoutPresets.TIMING));
        Assert.True(await context.Layouts.ApplyPresetAsync(WorkspaceLayoutPresets.ENCODE));
        context.Flush();
        Assert.True(vm.UseHardwareEncoder);
        Assert.Equal("12.5", vm.VideoBitrateText);
        Assert.Equal("pending CPU quality", vm.QualityText);
        context.Dialogs.ResolveOutput(context.OutputPath);
        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        var request = await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(VideoEncodingMode.HARDWARE, request.EncodingMode);
        Assert.Equal(VideoRateControlMode.VBR, request.RateControlMode);
        Assert.Equal(12500000, request.VideoBitrate);
        Assert.Equal(20, request.Quality);
        context.ExportService.Report(new(3, new(1), 0.5, "encoding", "h264_videotoolbox"));
        context.Flush();
        Assert.Contains("h264_videotoolbox", vm.Status, StringComparison.Ordinal);
        Assert.Contains(context.Session.Journal.Entries, entry => entry.Summary.Contains("h264_videotoolbox", StringComparison.Ordinal));
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsRunning);
    }

    [AvaloniaFact]
    public async Task InvalidActiveBitrateBlocksExportButHiddenBitrateDoesNotBlockCpu()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        var vm = context.Session.ViewModel.Export;
        vm.UseHardwareEncoder = true;
        vm.VideoBitrateText = "invalid";
        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        Assert.Equal(0, context.Dialogs.SaveRequests);
        Assert.Equal("VideoBitrateInput", context.Session.ViewModel.InvalidFieldKey);
        Assert.Equal("invalid", vm.VideoBitrateText);
        vm.UseHardwareEncoder = false;
        context.Dialogs.ResolveOutput(context.OutputPath);
        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        var request = await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(VideoEncodingMode.SOFTWARE, request.EncodingMode);
        Assert.Equal(VideoRateControlMode.CRF, request.RateControlMode);
        Assert.Equal(8000000, request.VideoBitrate);
        Assert.Equal("invalid", vm.VideoBitrateText);
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>The software coding panel allows you to explicitly select VBR or CBR, and capture stable requests.</summary>
    [AvaloniaTheory]
    [InlineData(0, VideoRateControlMode.VBR)]
    [InlineData(1, VideoRateControlMode.CBR)]
    public async Task SoftwareBitrateControlsExportExplicitModeAndImmutableParameters(int mode,
        VideoRateControlMode expected)
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var quality = UiTestActions.Find<ComboBox>(view, "QualityModeCombo");
        var rateControl = UiTestActions.Find<ComboBox>(view, "BitrateModeCombo");
        var bitrate = UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput");
        quality.SelectedIndex = 1;
        rateControl.SelectedIndex = mode;
        bitrate.RawText = "12.5";
        context.Flush();
        Assert.True(quality.IsEnabled);
        Assert.True(bitrate.IsEffectivelyVisible);
        Assert.True(rateControl.IsEffectivelyVisible);
        Assert.False(UiTestActions.Find<NumericDraftInput>(view, "QualityInput").IsEffectivelyVisible);
        UiTestCapture.CaptureExportPanel(context.Owner, "cpu-" + expected.ToString().ToLowerInvariant());
        context.Dialogs.ResolveOutput(context.OutputPath);

        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        var request = await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        bitrate.RawText = "24";
        rateControl.SelectedIndex = 1 - mode;

        Assert.Equal(VideoEncodingMode.SOFTWARE, request.EncodingMode);
        Assert.Equal(expected, request.RateControlMode);
        Assert.Equal(12500000, request.VideoBitrate);
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>GPU Switch to a fixed Mbps; restore the original quality mode and draft when CPU is resumed.</summary>
    [AvaloniaFact]
    public async Task HardwareToggleLocksQualitySelectorAndRestoresCpuSelectionWithoutDiscardingDrafts()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var quality = UiTestActions.Find<ComboBox>(view, "QualityModeCombo");
        var toggle = UiTestActions.Find<CheckBox>(view, "HardwareEncoderToggle");
        var crf = UiTestActions.Find<NumericDraftInput>(view, "QualityInput");
        var bitrate = UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput");
        crf.RawText = "unfinished quality";
        bitrate.RawText = "unfinished bitrate";

        toggle.IsChecked = true;
        context.Flush();
        Assert.Equal(1, quality.SelectedIndex);
        Assert.False(quality.IsEnabled);
        Assert.True(bitrate.IsEffectivelyVisible);
        toggle.IsChecked = false;
        context.Flush();

        Assert.Equal(0, quality.SelectedIndex);
        Assert.True(quality.IsEnabled);
        Assert.True(crf.IsEffectivelyVisible);
        Assert.Equal("unfinished quality", crf.RawText);
        Assert.Equal("unfinished bitrate", bitrate.RawText);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>The audio bitrate is only displayed and blocked for export during AAC. The draft remains uncompleted for Copy.</summary>
    [AvaloniaFact]
    public async Task OnlyActiveAacBitrateBlocksExportAndHiddenInvalidAudioIsPreserved()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var audio = UiTestActions.Find<ComboBox>(view, "AudioModeCombo");
        var bitrate = UiTestActions.Find<NumericDraftInput>(view, "AudioBitrateInput");
        Assert.False(bitrate.IsEffectivelyVisible);
        audio.SelectedIndex = 1;
        bitrate.RawText = "unfinished";
        context.Flush();
        Assert.True(bitrate.IsEffectivelyVisible);

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Equal("AudioBitrateInput", context.Session.ViewModel.InvalidFieldKey);
        Assert.Equal(0, context.Dialogs.SaveRequests);
        Assert.Equal("unfinished", bitrate.RawText);
        audio.SelectedIndex = 0;
        context.Flush();
        Assert.False(bitrate.IsEffectivelyVisible);
        context.Dialogs.ResolveOutput(context.OutputPath);
        var operation = context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);
        var request = await context.ExportService.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AudioExportMode.Copy, request.AudioMode);
        Assert.Equal("unfinished", bitrate.RawText);
        context.ExportService.Release();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>Language refresh retention rate, code control options, and all original inputs are retained.</summary>
    [AvaloniaFact]
    public async Task LanguageSwitchKeepsRateControlSpeedAndInvalidRawDrafts()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var vm = context.Session.ViewModel.Export;
        UiTestActions.Find<ComboBox>(view, "QualityModeCombo").SelectedIndex = 1;
        UiTestActions.Find<ComboBox>(view, "BitrateModeCombo").SelectedIndex = 1;
        UiTestActions.Find<ComboBox>(view, "SpeedCombo").SelectedIndex = 0;
        UiTestActions.Find<NumericDraftInput>(view, "QualityInput").RawText = "unfinished quality";
        UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput").RawText = "unfinished bitrate";
        UiTestActions.Find<NumericDraftInput>(view, "AudioBitrateInput").RawText = "unfinished audio";

        Localization.SetLanguage("zh-CN");
        context.Flush();

        Assert.Equal(1, vm.QualityMode);
        Assert.Equal(1, vm.BitrateMode);
        Assert.Equal(0, vm.Speed);
        Assert.Equal("veryslow", vm.EncodingPreset);
        Assert.Equal("unfinished quality", vm.QualityText);
        Assert.Equal("unfinished bitrate", vm.VideoBitrateText);
        Assert.Equal("unfinished audio", vm.AudioBitrateText);
        Assert.Equal(1, UiTestActions.Find<ComboBox>(view, "QualityModeCombo").SelectedIndex);
        Assert.Equal(1, UiTestActions.Find<ComboBox>(view, "BitrateModeCombo").SelectedIndex);
        Assert.Equal(0, UiTestActions.Find<ComboBox>(view, "SpeedCombo").SelectedIndex);
        Assert.False(context.Editor.CanUndo);
    }
}

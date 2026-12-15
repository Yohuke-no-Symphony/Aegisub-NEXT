using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Export;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class ExportCodecUiTests
{
    /// <summary>After switching to the platformless encoder, GPU is disabled. The control mechanism also disables the ability to perform actual mouse clicks.</summary>
    [AvaloniaTheory]
    [InlineData(VideoCodec.Vp9)]
    [InlineData(VideoCodec.Av1)]
    public async Task HardwareToggleFollowsPlatformWhenCodecChanges(VideoCodec codec)
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var vm = context.Session.ViewModel.Export;
        var toggle = UiTestActions.Find<CheckBox>(view, "HardwareEncoderToggle");
        var selector = UiTestActions.Find<ComboBox>(view, "CodecCombo");
        toggle.IsChecked = true;
        selector.SelectedItem = Assert.Single(vm.Codecs, value => value.Codec == codec);
        context.Flush();

        var supported = OperatingSystem.IsWindows();
        Assert.Equal(supported, toggle.IsEnabled);
        Assert.Equal(supported, toggle.IsChecked);
        Assert.Equal(supported, vm.UseHardwareEncoder);
        if (!supported)
        {
            toggle.BringIntoView();
            context.Flush();
            var point = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), context.Owner)!.Value;
            context.Owner.MouseDown(point, MouseButton.Left);
            context.Owner.MouseUp(point, MouseButton.Left);
            context.Flush();
            Assert.False(toggle.IsChecked);
            Assert.False(vm.UseHardwareEncoder);
        }

        selector.SelectedItem = Assert.Single(vm.Codecs, value => value.Codec == VideoCodec.H264);
        context.Flush();

        Assert.Equal(OperatingSystem.IsMacOS() || OperatingSystem.IsWindows(), toggle.IsEnabled);
        Assert.Equal(supported, toggle.IsChecked);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>VP8 Displays two parameters for CQ and disables hardware acceleration; Opus bitrate and stability are retained across languages.</summary>
    [AvaloniaFact]
    public async Task Vp8ShowsQualityAndBitrateWithOpusAndStableCodecIdentity()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var vm = context.Session.ViewModel.Export;
        var codec = UiTestActions.Find<ComboBox>(view, "CodecCombo");
        var selected = Assert.Single(vm.Codecs, value => value.Codec == VideoCodec.Vp8);
        codec.SelectedItem = selected;
        UiTestActions.Find<ComboBox>(view, "AudioModeCombo").SelectedIndex = (int)AudioExportMode.Opus;
        context.Flush();

        var quality = UiTestActions.Find<NumericDraftInput>(view, "QualityInput");
        var bitrate = UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput");
        Assert.True(quality.IsEffectivelyVisible);
        Assert.True(bitrate.IsEffectivelyVisible);
        Assert.False(UiTestActions.Find<ComboBox>(view, "BitrateModeCombo").IsEffectivelyVisible);
        Assert.False(UiTestActions.Find<CheckBox>(view, "HardwareEncoderToggle").IsEnabled);
        Assert.True(UiTestActions.Find<NumericDraftInput>(view, "AudioBitrateInput").IsEffectivelyVisible);
        Assert.Equal(63m, quality.Maximum);
        Assert.Equal("32", quality.RawText);
        quality.RawText = "unfinished quality";
        bitrate.RawText = "unfinished bitrate";

        Localization.SetLanguage("ja-JP");
        context.Flush();

        Assert.Same(selected, codec.SelectedItem);
        Assert.Equal(VideoCodec.Vp8, vm.SelectedCodec);
        Assert.Equal("unfinished quality", quality.RawText);
        Assert.Equal("unfinished bitrate", bitrate.RawText);
        Assert.Equal(0, UiTestActions.Find<ComboBox>(view, "QualityModeCombo").SelectedIndex);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>After the quality range is changed, the unfinished draft will be retained. The default values will not be truncated by the old control range.</summary>
    [AvaloniaFact]
    public async Task ChangingCodecUpdatesBoundsAndPreservesUnfinishedQuality()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var vm = context.Session.ViewModel.Export;
        var quality = UiTestActions.Find<NumericDraftInput>(context.Panels[WorkbenchPanelIds.EXPORT], "QualityInput");
        quality.RawText = "7e-";

        vm.SelectedCodec = VideoCodec.Av1;
        context.Flush();

        Assert.Equal(1m, quality.Minimum);
        Assert.Equal(63m, quality.Maximum);
        Assert.Equal("7e-", quality.RawText);
        quality.RawText = "63";
        vm.SelectedCodec = VideoCodec.H264;
        context.Flush();
        Assert.Equal(0m, quality.Minimum);
        Assert.Equal(51m, quality.Maximum);
        Assert.Equal("20", quality.RawText);
    }

    /// <summary>The save dialog only displays the currently selected format. Switching encoders preserves compatibility with MP4.</summary>
    [AvaloniaTheory]
    [InlineData(VideoCodec.Auto, ".mp4")]
    [InlineData(VideoCodec.H264, ".mp4")]
    [InlineData(VideoCodec.Hevc, ".mp4")]
    [InlineData(VideoCodec.Vp8, ".mkv")]
    [InlineData(VideoCodec.Vp9, ".mp4")]
    [InlineData(VideoCodec.Av1, ".mp4")]
    public async Task OutputPickerUsesSelectedContainer(VideoCodec codec, string extension)
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Session.ViewModel.Export.SelectedCodec = codec;
        context.Dialogs.ResolveOutput(null);

        await context.Session.ViewModel.ExecuteCommandAsync(WorkbenchCommand.EXPORT_VIDEO);

        Assert.Equal(1, context.Dialogs.SaveRequests);
        Assert.Equal(extension, context.Dialogs.DefaultExtension);
        Assert.EndsWith(extension, context.Dialogs.SuggestedFileName);
        Assert.Equal("*" + extension, Assert.Single(context.Dialogs.Patterns));
        Assert.Empty(context.Dialogs.ErrorMessages);
    }
}

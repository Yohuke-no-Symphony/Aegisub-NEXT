using AegiNext.Desktop.Editing;
using AegiNext.Export;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class VideoExportCodecSettingsTests
{
    /// <summary>Encoder switching utilizes the default quality, range, and explicit mode that are shared among different encoders.</summary>
    [Theory]
    [InlineData(VideoCodec.H264, 20, 0, 51, VideoRateControlMode.CRF)]
    [InlineData(VideoCodec.Hevc, 20, 0, 51, VideoRateControlMode.CRF)]
    [InlineData(VideoCodec.Vp8, 32, 0, 63, VideoRateControlMode.CQ)]
    [InlineData(VideoCodec.Vp9, 32, 0, 63, VideoRateControlMode.CRF)]
    [InlineData(VideoCodec.Av1, 32, 1, 63, VideoRateControlMode.CRF)]
    public void CodecDefaultsFollowCapabilities(VideoCodec codec, int quality, int minimum, int maximum,
        VideoRateControlMode mode)
    {
        var model = new VideoExportSettingsViewModel { SelectedCodec = codec };

        var settings = model.CaptureSettings(true);

        Assert.Equal(codec, settings.Codec);
        Assert.Equal(quality, settings.Quality);
        Assert.Equal(minimum, model.QualityMinimum);
        Assert.Equal(maximum, model.QualityMaximum);
        Assert.Equal(mode, settings.RateControlMode);
    }

    /// <summary>The retained effective custom quality across encoders remains editable. Inputs that have not been processed yet can still be modified.</summary>
    [Theory]
    [InlineData("27")]
    [InlineData("7e-")]
    public void CodecSwitchAndLanguageRefreshPreserveDraftAndStableIdentity(string draft)
    {
        var model = new VideoExportSettingsViewModel { QualityText = draft };
        var choice = Assert.Single(model.Codecs, value => value.Codec == VideoCodec.Av1);

        model.SelectedCodecChoice = choice;
        model.RefreshLanguage();

        Assert.Same(choice, model.SelectedCodecChoice);
        Assert.Equal(VideoCodec.Av1, model.SelectedCodec);
        Assert.Equal(draft, model.QualityText);
    }

    /// <summary>When switching to a smaller mass range, use the default values of the target encoder.</summary>
    [Fact]
    public void CodecSwitchReplacesPreviouslyValidOutOfRangeQuality()
    {
        var model = new VideoExportSettingsViewModel { SelectedCodec = VideoCodec.Vp9, QualityText = "63" };

        model.SelectedCodec = VideoCodec.H264;

        Assert.Equal("20", model.QualityText);
        Assert.Equal(20, model.CaptureSettings(true).Quality);
    }

    /// <summary>VP8 No hardware backend available; revert to software mode and restore the previous quality level.</summary>
    [Fact]
    public void Vp8DisablesHardwareAndRestoresSoftwareQualityMode()
    {
        var model = new VideoExportSettingsViewModel { UseHardwareEncoder = true };

        model.SelectedCodec = VideoCodec.Vp8;
        model.UseHardwareEncoder = true;

        Assert.False(model.CanUseHardwareEncoder);
        Assert.False(model.UseHardwareEncoder);
        Assert.Equal(VideoRateControlMode.CQ, model.CaptureSettings(true).RateControlMode);
    }

    /// <summary>Switch the format to cancel the unavailable hardware on the current platform. Keep the quality mode and the unfinished drafts.</summary>
    [Theory]
    [InlineData(VideoCodec.Vp9)]
    [InlineData(VideoCodec.Av1)]
    public void CodecSwitchHonorsPlatformAndPreservesDrafts(VideoCodec codec)
    {
        var model = new VideoExportSettingsViewModel
        {
            SelectedCodec = VideoCodec.H264,
            QualityText = "7e-",
            VideoBitrateText = "unfinished bitrate",
            UseHardwareEncoder = true
        };
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        model.SelectedCodec = codec;
        model.UseHardwareEncoder = true;
        model.RefreshLanguage();

        var supported = OperatingSystem.IsWindows();
        Assert.Equal(supported, model.CanUseHardwareEncoder);
        Assert.Equal(supported, model.UseHardwareEncoder);
        Assert.Equal(supported ? 1 : 0, model.QualityMode);
        Assert.Equal(!supported, model.CanSelectQualityMode);
        Assert.Equal("7e-", model.QualityText);
        Assert.Equal("unfinished bitrate", model.VideoBitrateText);
        Assert.Contains(nameof(model.CanUseHardwareEncoder), changes);

        model.SelectedCodec = VideoCodec.H264;

        Assert.Equal(OperatingSystem.IsMacOS() || OperatingSystem.IsWindows(), model.CanUseHardwareEncoder);
        Assert.Equal(supported, model.UseHardwareEncoder);
    }

    /// <summary>The cross-platform hardware preset option can be deselected, while retaining all relevant bitrates and encoding parameters.</summary>
    [Theory]
    [InlineData(VideoCodec.Vp9, VideoRateControlMode.VBR)]
    [InlineData(VideoCodec.Vp9, VideoRateControlMode.CBR)]
    [InlineData(VideoCodec.Av1, VideoRateControlMode.VBR)]
    [InlineData(VideoCodec.Av1, VideoRateControlMode.CBR)]
    public void ApplyingHardwarePresetHonorsPlatformAndPreservesBitrateSettings(VideoCodec codec, VideoRateControlMode mode)
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(codec) with
        {
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = mode,
            Preset = "slow",
            Quality = 27,
            VideoBitrate = 12345000,
            AudioMode = AudioExportMode.Opus,
            AudioBitrate = 96000
        };
        var model = new VideoExportSettingsViewModel();

        model.ApplySettings(settings);
        model.RefreshLanguage();

        var supported = OperatingSystem.IsWindows();
        Assert.Equal(supported, model.CanUseHardwareEncoder);
        Assert.Equal(supported, model.UseHardwareEncoder);
        Assert.Equal(settings with
        {
            EncodingMode = supported ? VideoEncodingMode.HARDWARE : VideoEncodingMode.SOFTWARE
        }, model.CaptureSettings(true));
        Assert.Equal(VideoEncodingMode.HARDWARE, settings.EncodingMode);
    }

    /// <summary>Both the quality and target bitrate of CQ are dynamic fields.</summary>
    [Theory]
    [InlineData("invalid", "8", "QualityInput")]
    [InlineData("32", "invalid", "VideoBitrateInput")]
    public void ConstrainedQualityValidatesBothInputs(string quality, string bitrate, string field)
    {
        var model = new VideoExportSettingsViewModel
        {
            SelectedCodec = VideoCodec.Vp8,
            QualityText = quality,
            VideoBitrateText = bitrate
        };

        var error = Assert.Throws<ExportSettingsValidationException>(() => model.CaptureSettings());

        Assert.Equal(field, error.FieldKey);
        Assert.Equal(quality, model.QualityText);
        Assert.Equal(bitrate, model.VideoBitrateText);
    }

    /// <summary>The Opus bitrate participates in the validation process. The complete preset projection maintains its encoding identity and two parameters related to CQ.</summary>
    [Fact]
    public void OpusAndConstrainedQualityRoundTripAndValidateAudioDraft()
    {
        var model = new VideoExportSettingsViewModel();
        var settings = VideoExportCapabilities.CreateDefaultSettings(VideoCodec.Vp8) with
        {
            Quality = 42,
            VideoBitrate = 3500000,
            AudioMode = AudioExportMode.Opus,
            AudioBitrate = 96000
        };

        model.ApplySettings(settings);

        Assert.Equal(settings, model.CaptureSettings(true));
        Assert.True(model.IsQualityMode);
        Assert.True(model.IsVideoBitrateActive);
        Assert.True(model.IsEncodedAudio);
        model.AudioBitrateText = "pending";
        Assert.Equal("AudioBitrateInput", Assert.Throws<ExportSettingsValidationException>(() => model.CaptureSettings()).FieldKey);
    }
}

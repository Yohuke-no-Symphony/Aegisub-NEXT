using AegiNext.Export;

namespace AegiNext.Export.Tests;

/// <summary>Verify the mode combinations, boundaries of reusable rendering parameters, and constraints on preset storage.</summary>
public sealed class VideoExportSettingsTests
{
    /// <summary>The default parameters remain the same as those used in the regular software CRF. The rendered video export settings are also set according to the existing audio settings.</summary>
    [Fact]
    public void DefaultsPreserveSoftwareQualityAndExistingEncodingParameters()
    {
        var settings = new VideoExportSettings();

        Assert.Equal(VideoCodec.Auto, settings.Codec);
        Assert.Equal(VideoEncodingMode.SOFTWARE, settings.EncodingMode);
        Assert.Equal(VideoRateControlMode.CRF, settings.RateControlMode);
        Assert.Equal("medium", settings.Preset);
        Assert.Equal(20, settings.Quality);
        Assert.Equal(8000000, settings.VideoBitrate);
        Assert.Equal(AudioExportMode.Copy, settings.AudioMode);
        Assert.Equal(192000, settings.AudioBitrate);
        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
    }

    /// <summary>Modifying a replica will not affect the immutable parameters that have already been saved.</summary>
    [Fact]
    public void SettingsCanBeCopiedWithoutMutatingTheOriginal()
    {
        var original = new VideoExportSettings();
        var copy = original with { RateControlMode = VideoRateControlMode.CBR, VideoBitrate = 12000000 };

        Assert.Equal(VideoRateControlMode.CRF, original.RateControlMode);
        Assert.Equal(8000000, original.VideoBitrate);
        Assert.Equal(VideoRateControlMode.CBR, copy.RateControlMode);
        Assert.Equal(12000000, copy.VideoBitrate);
        Assert.Equal(original, new VideoExportSettings());
        Assert.NotEqual(original, copy);
    }

    /// <summary>All clearly supported devices and code-controlled compositions can be used for operation and preset settings.</summary>
    [Theory]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.CRF)]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.VBR)]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.CBR)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.VBR)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.CBR)]
    public void ExplicitSupportedCombinationsAreAccepted(VideoEncodingMode encodingMode,
        VideoRateControlMode rateControlMode)
    {
        var settings = new VideoExportSettings { EncodingMode = encodingMode, RateControlMode = rateControlMode };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
        Assert.Equal(rateControlMode, VideoExportSettingsValidator.ResolveRateControlMode(settings));
    }

    /// <summary>Automatic requests are parsed according to the semantics of existing devices, but the preset must maintain a clear pattern.</summary>
    [Theory]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.CRF)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.VBR)]
    public void AutomaticModePreservesLegacyRequestsAndCannotBeSaved(VideoEncodingMode encodingMode,
        VideoRateControlMode expected)
    {
        var settings = new VideoExportSettings
            { EncodingMode = encodingMode, RateControlMode = VideoRateControlMode.AUTOMATIC };

        Assert.Equal(expected, VideoExportSettingsValidator.ResolveRateControlMode(settings));
        VideoExportSettingsValidator.Validate(settings);
        var error = Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
        Assert.Contains(nameof(VideoExportSettings.RateControlMode), error.Message, StringComparison.Ordinal);
        Assert.Equal(VideoRateControlMode.AUTOMATIC, settings.RateControlMode);
    }

    /// <summary>Hardware CRF will not be silently replaced with the target bitrate mode.</summary>
    [Fact]
    public void HardwareQualityIsRejectedForRequestsAndPresets()
    {
        var settings = new VideoExportSettings { EncodingMode = VideoEncodingMode.HARDWARE };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
    }

    /// <summary>Both valid boundaries of CRF can be executed and saved.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void QualityBoundsAreInclusive(int crf)
    {
        var settings = new VideoExportSettings { Quality = crf };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
    }

    /// <summary>CRF The operation is rejected before it even starts when the active value exceeds the threshold.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void InvalidActiveQualityIsRejected(int crf)
    {
        var settings = new VideoExportSettings { Quality = crf };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
    }

    /// <summary>For VBR and CBR in CPU and GPU, the same coding rate units and boundaries are used.</summary>
    [Theory]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.VBR, 100000)]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.VBR, 200000000)]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.CBR, 100000)]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.CBR, 200000000)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.VBR, 100000)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.VBR, 200000000)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.CBR, 100000)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.CBR, 200000000)]
    public void VideoBitrateBoundsAreInclusive(VideoEncodingMode encodingMode, VideoRateControlMode rateControlMode,
        int videoBitrate)
    {
        var settings = new VideoExportSettings
        {
            EncodingMode = encodingMode,
            RateControlMode = rateControlMode,
            VideoBitrate = videoBitrate
        };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
    }

    /// <summary>The activity target bitrate cannot exceed the existing rendering video export limit.</summary>
    [Theory]
    [InlineData(VideoRateControlMode.VBR, 99999)]
    [InlineData(VideoRateControlMode.VBR, 200000001)]
    [InlineData(VideoRateControlMode.CBR, 99999)]
    [InlineData(VideoRateControlMode.CBR, 200000001)]
    public void InvalidActiveVideoBitrateIsRejected(VideoRateControlMode rateControlMode, int videoBitrate)
    {
        var settings = new VideoExportSettings { RateControlMode = rateControlMode, VideoBitrate = videoBitrate };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
    }

    /// <summary>AAC The bitrate can take two given ranges as boundaries.</summary>
    [Theory]
    [InlineData(32000)]
    [InlineData(512000)]
    public void AacBitrateBoundsAreInclusive(int audioBitrate)
    {
        var settings = new VideoExportSettings { AudioMode = AudioExportMode.Aac, AudioBitrate = audioBitrate };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
    }

    /// <summary>AAC The active bitrate exceeded the limit, resulting in a rejection before execution.</summary>
    [Theory]
    [InlineData(31999)]
    [InlineData(512001)]
    public void InvalidActiveAacBitrateIsRejected(int audioBitrate)
    {
        var settings = new VideoExportSettings { AudioMode = AudioExportMode.Aac, AudioBitrate = audioBitrate };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
    }

    /// <summary>The inactive values are retained as they are. The operation only validates the currently selected parameters.</summary>
    [Fact]
    public void InactiveNumericFieldsRemainStoredWithoutBlockingRuntimeValidation()
    {
        var quality = new VideoExportSettings { VideoBitrate = -1, AudioBitrate = -1 };
        var bitrate = new VideoExportSettings
        {
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = VideoRateControlMode.VBR,
            Quality = -1,
            AudioMode = AudioExportMode.None,
            AudioBitrate = -1
        };

        VideoExportSettingsValidator.Validate(quality);
        VideoExportSettingsValidator.Validate(bitrate);
        Assert.Equal(-1, quality.VideoBitrate);
        Assert.Equal(-1, quality.AudioBitrate);
        Assert.Equal(-1, bitrate.Quality);
        Assert.Equal(-1, bitrate.AudioBitrate);
    }

    /// <summary>The preset also requires that the quality, video bitrate, and audio bitrate of the connected devices are available.</summary>
    [Theory]
    [InlineData(nameof(VideoExportSettings.Quality), -1)]
    [InlineData(nameof(VideoExportSettings.Quality), 52)]
    [InlineData(nameof(VideoExportSettings.VideoBitrate), 99999)]
    [InlineData(nameof(VideoExportSettings.VideoBitrate), 200000001)]
    [InlineData(nameof(VideoExportSettings.AudioBitrate), 31999)]
    [InlineData(nameof(VideoExportSettings.AudioBitrate), 512001)]
    public void PresetsRequireEveryStoredNumericFieldToBeValid(string field, int value)
    {
        var settings = field switch
        {
            nameof(VideoExportSettings.Quality) => new VideoExportSettings
                { RateControlMode = VideoRateControlMode.VBR, Quality = value },
            nameof(VideoExportSettings.VideoBitrate) => new VideoExportSettings { VideoBitrate = value },
            _ => new VideoExportSettings { AudioBitrate = value }
        };

        VideoExportSettingsValidator.Validate(settings);
        var error = Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
        Assert.Contains(field, error.Message, StringComparison.Ordinal);
    }

    /// <summary>In automatic mode, compatibility checks are still performed based on the parsed activity fields.</summary>
    [Fact]
    public void AutomaticModeValidatesTheResolvedActiveField()
    {
        var software = new VideoExportSettings
        {
            RateControlMode = VideoRateControlMode.AUTOMATIC,
            Quality = -1,
            VideoBitrate = 8000000
        };
        var hardware = new VideoExportSettings
        {
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = VideoRateControlMode.AUTOMATIC,
            Quality = 20,
            VideoBitrate = -1
        };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(software));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(hardware));
        VideoExportSettingsValidator.Validate(software with { Quality = 20, VideoBitrate = -1 });
        VideoExportSettingsValidator.Validate(hardware with { Quality = -1, VideoBitrate = 8000000 });
    }

    /// <summary>Currently, nine different encoding speeds can be used for reusable parameters.</summary>
    [Theory]
    [InlineData("ultrafast")]
    [InlineData("superfast")]
    [InlineData("veryfast")]
    [InlineData("faster")]
    [InlineData("fast")]
    [InlineData("medium")]
    [InlineData("slow")]
    [InlineData("slower")]
    [InlineData("veryslow")]
    public void ExistingEncodingSpeedPresetsAreAccepted(string preset)
    {
        var settings = new VideoExportSettings { Preset = preset };

        VideoExportSettingsValidator.Validate(settings);
        VideoExportSettingsValidator.ValidatePreset(settings);
    }

    /// <summary>Unknown or empty encoding speeds do not affect the operation and preset files.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Medium")]
    [InlineData("custom")]
    public void UnknownEncodingSpeedPresetsAreRejected(string? preset)
    {
        var settings = new VideoExportSettings { Preset = preset! };

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
    }

    /// <summary>All configuration enumerations reject undefined values.</summary>
    [Fact]
    public void UnknownEnumValuesAreRejected()
    {
        VideoExportSettings[] invalidSettings =
        [
            new() { Codec = (VideoCodec)99 },
            new() { EncodingMode = (VideoEncodingMode)99 },
            new() { RateControlMode = (VideoRateControlMode)99 },
            new() { AudioMode = (AudioExportMode)99 }
        ];

        foreach (var settings in invalidSettings)
        {
            Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Validate(settings));
            Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ValidatePreset(settings));
        }

        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ResolveRateControlMode(invalidSettings[1]));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.ResolveRateControlMode(invalidSettings[2]));
    }

    /// <summary>All public validation entries explicitly reject empty parameters.</summary>
    [Fact]
    public void NullSettingsAreRejectedAtEveryPublicEntryPoint()
    {
        Assert.Throws<ArgumentNullException>(() => VideoExportSettingsValidator.Validate(null!));
        Assert.Throws<ArgumentNullException>(() => VideoExportSettingsValidator.ValidatePreset(null!));
        Assert.Throws<ArgumentNullException>(() => VideoExportSettingsValidator.ResolveRateControlMode(null!));
        Assert.Throws<ArgumentNullException>(() => VideoExportSettingsValidator.Normalize(null!));
    }

    /// <summary>It uses a common precision of 1 kbps for setting up. This approach ensures that operations are standardized and does not alter the original values stored by users.</summary>
    [Theory]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.VBR)]
    [InlineData(VideoEncodingMode.SOFTWARE, VideoRateControlMode.CBR)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.VBR)]
    [InlineData(VideoEncodingMode.HARDWARE, VideoRateControlMode.CBR)]
    public void NormalizeUsesWholeKilobitsWithoutChangingPortableSettings(VideoEncodingMode encodingMode,
        VideoRateControlMode rateControlMode)
    {
        var original = new VideoExportSettings { EncodingMode = encodingMode, RateControlMode = rateControlMode, VideoBitrate = 8000999 };

        var normalized = VideoExportSettingsValidator.Normalize(original);

        Assert.Equal(8000000, normalized.VideoBitrate);
        Assert.Equal(8000999, original.VideoBitrate);
        Assert.Equal(original.Quality, normalized.Quality);
        Assert.Equal(original.AudioBitrate, normalized.AudioBitrate);
        Assert.Equal(normalized, VideoExportSettingsValidator.Normalize(normalized));
    }

    /// <summary>Normalization only handles valid bitrates. The original values of CRF and hidden fields remain unchanged. The automatic mode switches to the explicit mode.</summary>
    [Fact]
    public void NormalizeResolvesAutomaticModeAndKeepsInactiveValues()
    {
        var quality = new VideoExportSettings { RateControlMode = VideoRateControlMode.AUTOMATIC, VideoBitrate = -1, AudioBitrate = -1 };
        var bitrate = new VideoExportSettings
        {
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = VideoRateControlMode.AUTOMATIC,
            Quality = -1,
            VideoBitrate = 8000999,
            AudioBitrate = -1
        };

        var normalizedQuality = VideoExportSettingsValidator.Normalize(quality);
        var normalizedBitrate = VideoExportSettingsValidator.Normalize(bitrate);

        Assert.Equal(VideoRateControlMode.CRF, normalizedQuality.RateControlMode);
        Assert.Equal(-1, normalizedQuality.VideoBitrate);
        Assert.Equal(-1, normalizedQuality.AudioBitrate);
        Assert.Equal(VideoRateControlMode.VBR, normalizedBitrate.RateControlMode);
        Assert.Equal(8000000, normalizedBitrate.VideoBitrate);
        Assert.Equal(-1, normalizedBitrate.Quality);
        Assert.Equal(-1, normalizedBitrate.AudioBitrate);
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Normalize(quality with { Quality = -1 }));
        Assert.Throws<ArgumentException>(() => VideoExportSettingsValidator.Normalize(bitrate with { VideoBitrate = -1 }));
    }
}

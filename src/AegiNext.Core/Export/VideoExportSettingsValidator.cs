namespace AegiNext.Export;

/// <summary>Validate the rendered video export parameters and reusable presets, and parse the bitrate control methods that are compatible with requests.</summary>
public static class VideoExportSettingsValidator
{
    /// <summary>Validate the parameters used in the current mode; keep the inactive quality and bitrate values to avoid blocking the operation.</summary>
    public static void Validate(VideoExportSettings settings)
    {
        var rateControlMode = ValidateCommon(settings);
        if (rateControlMode is VideoRateControlMode.CRF or VideoRateControlMode.CQ)
        {
            ValidateQuality(settings);
        }

        if (rateControlMode != VideoRateControlMode.CRF)
        {
            ValidateVideoBitrate(settings);
        }

        if (settings.AudioMode is AudioExportMode.Aac or AudioExportMode.Opus)
        {
            ValidateAudioBitrate(settings);
        }
    }

    /// <summary>Validate the preset mode and all saved values to ensure that the saved parameters can still be used when switching modes.</summary>
    public static void ValidatePreset(VideoExportSettings settings)
    {
        ValidateCommon(settings);
        if (settings.RateControlMode == VideoRateControlMode.AUTOMATIC)
        {
            throw new ArgumentException("Video export presets must store an explicit RateControlMode; AUTOMATIC is not allowed.", nameof(settings));
        }

        ValidateQuality(settings);
        ValidateVideoBitrate(settings);
        ValidateAudioBitrate(settings);
    }

    /// <summary>Verified the activity parameters and parsed the explicit code-based control mechanism. The bitrate was normalized to 1 kbps, a value supported by all encoders. Non-active parameters were retained.</summary>
    public static VideoExportSettings Normalize(VideoExportSettings settings)
    {
        Validate(settings);
        var mode = ResolveRateControlMode(settings);
        return settings with
        {
            RateControlMode = mode,
            VideoBitrate = mode == VideoRateControlMode.CRF ? settings.VideoBitrate : settings.VideoBitrate / 1000 * 1000
        };
    }

    /// <summary>Parsing the effective code control method; the automatic mode retains the existing request semantics of both software-based CRF and hardware-based VBR methods.</summary>
    public static VideoRateControlMode ResolveRateControlMode(VideoExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.EncodingMode) || !Enum.IsDefined(settings.RateControlMode))
        {
            throw new ArgumentException("Unsupported EncodingMode or RateControlMode.", nameof(settings));
        }

        if (settings.RateControlMode != VideoRateControlMode.AUTOMATIC)
        {
            return settings.RateControlMode;
        }

        return settings.EncodingMode == VideoEncodingMode.SOFTWARE
            ? VideoExportCapabilities.Get(settings.Codec).QualityMode
            : VideoRateControlMode.VBR;
    }

    private static VideoRateControlMode ValidateCommon(VideoExportSettings settings)
    {
        var rateControlMode = ResolveRateControlMode(settings);
        if (!Enum.IsDefined(settings.Codec) || !Enum.IsDefined(settings.AudioMode))
        {
            throw new ArgumentException("Unsupported Codec or AudioMode.", nameof(settings));
        }

        if (settings.Preset is not ("ultrafast" or "superfast" or "veryfast" or "faster" or "fast" or
            "medium" or "slow" or "slower" or "veryslow"))
        {
            throw new ArgumentException("Unsupported encoding speed Preset.", nameof(settings));
        }

        var capability = VideoExportCapabilities.Get(settings.Codec);
        var container = VideoExportCapabilities.ResolveContainer(settings);
        if (!capability.Extensions.Contains(VideoExportCapabilities.GetExtension(container)))
        {
            throw new ArgumentException("The output container is incompatible with the selected video codec.", nameof(settings));
        }

        if (container == VideoContainerFormat.WEBM && settings.AudioMode == AudioExportMode.Aac)
        {
            throw new ArgumentException("WebM does not support AAC. Select Opus, Copy, or no audio.", nameof(settings));
        }

        if (settings.EncodingMode == VideoEncodingMode.HARDWARE &&
            (!capability.SupportsHardware || rateControlMode is VideoRateControlMode.CRF or VideoRateControlMode.CQ))
        {
            throw new ArgumentException("This codec or quality mode does not support hardware encoding; select VBR or CBR with an available backend.", nameof(settings));
        }

        if (rateControlMode is VideoRateControlMode.CRF or VideoRateControlMode.CQ && rateControlMode != capability.QualityMode)
        {
            throw new ArgumentException("The quality mode does not match the codec.", nameof(settings));
        }

        return rateControlMode;
    }

    private static void ValidateQuality(VideoExportSettings settings)
    {
        var capability = VideoExportCapabilities.Get(settings.Codec);
        if (settings.Quality < capability.QualityMinimum || settings.Quality > capability.QualityMaximum)
        {
            throw new ArgumentException($"Quality must be between {capability.QualityMinimum} and {capability.QualityMaximum}.", nameof(settings));
        }
    }

    private static void ValidateVideoBitrate(VideoExportSettings settings)
    {
        if (settings.VideoBitrate is < 100000 or > 200000000)
        {
            throw new ArgumentException("VideoBitrate must be between 100000 and 200000000 bits per second.", nameof(settings));
        }
    }

    private static void ValidateAudioBitrate(VideoExportSettings settings)
    {
        if (settings.AudioBitrate is < 32000 or > 512000)
        {
            throw new ArgumentException("AudioBitrate must be between 32000 and 512000 bits per second.", nameof(settings));
        }
    }
}

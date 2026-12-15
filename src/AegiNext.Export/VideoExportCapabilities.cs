using System.Runtime.InteropServices;

namespace AegiNext.Export;

/// <summary>Export the coding capabilities that are shared by parameters, interfaces, and completion receipts in the contract.</summary>
public static class VideoExportCapabilities
{
    private static readonly IReadOnlyList<string> legacyContainers = Array.AsReadOnly(new[] { ".mkv", ".mp4" });
    private static readonly IReadOnlyList<string> modernContainers = Array.AsReadOnly(new[] { ".mkv", ".webm", ".mp4" });
    private static readonly IReadOnlyList<OSPlatform> macAndWindows = Array.AsReadOnly(new[] { OSPlatform.OSX, OSPlatform.Windows });
    private static readonly IReadOnlyList<OSPlatform> windows = Array.AsReadOnly(new[] { OSPlatform.Windows });
    private static readonly IReadOnlyList<VideoCodecCapabilities> codecs = Array.AsReadOnly(new[]
    {
        new VideoCodecCapabilities(VideoCodec.Auto, 0, 51, 20, VideoRateControlMode.CRF, string.Empty,
            Array.AsReadOnly(new[] { "h264_videotoolbox", "hevc_videotoolbox", "h264_nvenc", "hevc_nvenc", "h264_qsv", "hevc_qsv", "h264_amf", "hevc_amf" }), legacyContainers)
        {
            HardwarePlatforms = macAndWindows
        },
        new VideoCodecCapabilities(VideoCodec.H264, 0, 51, 20, VideoRateControlMode.CRF, "libx264",
            Array.AsReadOnly(new[] { "h264_videotoolbox", "h264_nvenc", "h264_qsv", "h264_amf" }), legacyContainers)
        {
            HardwarePlatforms = macAndWindows
        },
        new VideoCodecCapabilities(VideoCodec.Hevc, 0, 51, 20, VideoRateControlMode.CRF, "libx265",
            Array.AsReadOnly(new[] { "hevc_videotoolbox", "hevc_nvenc", "hevc_qsv", "hevc_amf" }), legacyContainers)
        {
            HardwarePlatforms = macAndWindows
        },
        new VideoCodecCapabilities(VideoCodec.Vp8, 0, 63, 32, VideoRateControlMode.CQ, "libvpx",
            Array.Empty<string>(), Array.AsReadOnly(new[] { ".mkv", ".webm" })),
        new VideoCodecCapabilities(VideoCodec.Vp9, 0, 63, 32, VideoRateControlMode.CRF, "libvpx-vp9",
            Array.AsReadOnly(new[] { "vp9_qsv" }), modernContainers)
        {
            HardwarePlatforms = windows
        },
        new VideoCodecCapabilities(VideoCodec.Av1, 1, 63, 32, VideoRateControlMode.CRF, "libsvtav1",
            Array.AsReadOnly(new[] { "av1_nvenc", "av1_qsv", "av1_amf" }), modernContainers)
        {
            HardwarePlatforms = windows
        }
    });

    /// <summary>Stable encoding capabilities for all formats.</summary>
    public static IReadOnlyList<VideoCodecCapabilities> All => codecs;

    /// <summary>Obtain contracts in the specified encoding format; reject any unknown enumeration values immediately.</summary>
    public static VideoCodecCapabilities Get(VideoCodec codec) => codecs.SingleOrDefault(item => item.Codec == codec)
        ?? throw new ArgumentOutOfRangeException(nameof(codec));

    /// <summary>Get the default output container of the encoder. Keep the default choices for MP4 and MKV.</summary>
    public static VideoContainerFormat GetDefaultContainer(VideoCodec codec)
    {
        var capability = Get(codec);
        return capability.Codec is VideoCodec.Auto or VideoCodec.H264 or VideoCodec.Hevc
            ? VideoContainerFormat.MP4 : VideoContainerFormat.MKV;
    }

    /// <summary>Obtain the lowercase file extension for specific containers; automatically format unknown entries and reject them immediately.</summary>
    public static string GetExtension(VideoContainerFormat container)
    {
        return container switch
        {
            VideoContainerFormat.MP4 => ".mp4",
            VideoContainerFormat.MKV => ".mkv",
            VideoContainerFormat.WEBM => ".webm",
            _ => throw new ArgumentOutOfRangeException(nameof(container))
        };
    }

    /// <summary>Identify the specific containers based on the supported file extensions. Case-insensitivity is taken into account during the identification process.</summary>
    public static VideoContainerFormat GetContainer(string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        return extension.ToLowerInvariant() switch
        {
            ".mp4" => VideoContainerFormat.MP4,
            ".mkv" => VideoContainerFormat.MKV,
            ".webm" => VideoContainerFormat.WEBM,
            _ => throw new ArgumentException("The output container must be MP4, MKV, or WebM.", nameof(extension))
        };
    }

    /// <summary>The specific containers supported by the encoder have been identified. The order of these containers is consistent with that of the shared extension names.</summary>
    public static IReadOnlyList<VideoContainerFormat> GetContainers(VideoCodec codec)
    {
        return Array.AsReadOnly(Get(codec).Extensions.Select(GetContainer).ToArray());
    }

    /// <summary>Parses the compatible parameters without specifying a format. No changes are made to the original settings. For unknown formats, requests are immediately rejected.</summary>
    public static VideoContainerFormat ResolveContainer(VideoExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.Container))
        {
            throw new ArgumentException("Unsupported Container.", nameof(settings));
        }

        return settings.Container == VideoContainerFormat.AUTO ? GetDefaultContainer(settings.Codec) : settings.Container;
    }

    /// <summary>The effective preset will be applied to the current platform. The default container will be resolved, and the hardware mode without a backend will be canceled. All parameters controlled by explicit codes will be retained.</summary>
    public static VideoExportSettings ProjectPresetToCurrentPlatform(VideoExportSettings settings)
    {
        VideoExportSettingsValidator.ValidatePreset(settings);
        var container = ResolveContainer(settings);
        var encodingMode = settings.EncodingMode == VideoEncodingMode.HARDWARE && !Get(settings.Codec).SupportsHardwareOnCurrentPlatform
            ? VideoEncodingMode.SOFTWARE : settings.EncodingMode;
        if (container != settings.Container || encodingMode != settings.EncodingMode)
        {
            return settings with { Container = container, EncodingMode = encodingMode };
        }

        return settings;
    }

    /// <summary>Create default settings for the software that are compatible with this encoder.</summary>
    public static VideoExportSettings CreateDefaultSettings(VideoCodec codec)
    {
        var capability = Get(codec);
        return new()
        {
            Codec = codec,
            Container = GetDefaultContainer(codec),
            Quality = capability.DefaultQuality,
            RateControlMode = capability.QualityMode
        };
    }
}

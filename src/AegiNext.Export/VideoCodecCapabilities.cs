using System.Runtime.InteropServices;

namespace AegiNext.Export;

/// <summary>The quality of the encoder, as well as the container and implemented backend components, indicate that the current machine does not have the necessary hardware to support these functions.</summary>
public sealed record VideoCodecCapabilities(VideoCodec Codec, int QualityMinimum, int QualityMaximum,
    int DefaultQuality, VideoRateControlMode QualityMode, string SoftwareEncoder,
    IReadOnlyList<string> HardwareEncoders, IReadOnlyList<string> Extensions)
{
    /// <summary>The implementation of hardware encoding backend platform does not mean that the specific GPU or driver is already available.</summary>
    public IReadOnlyList<OSPlatform> HardwarePlatforms { get; init; } = [];

    /// <summary>Whether the hardware path for this encoding format is properly configured.</summary>
    public bool SupportsHardware => HardwareEncoders.Count > 0;

    /// <summary>Does the current platform have a implemented hardware encoding path? The actual device still needs to be initialized by the native backend.</summary>
    public bool SupportsHardwareOnCurrentPlatform => SupportsHardware && HardwarePlatforms.Any(RuntimeInformation.IsOSPlatform);

    /// <summary>Specify whether the platform has a implemented hardware encoding path.</summary>
    public bool SupportsHardwareOn(OSPlatform platform)
    {
        return SupportsHardware && HardwarePlatforms.Contains(platform);
    }
}

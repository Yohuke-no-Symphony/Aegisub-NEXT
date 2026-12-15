namespace AegiNext.Core.Media;

/// <summary>
/// For each content light metadata entry, the brightness is measured in cd/m². A value of zero indicates that no brightness value was specified. The source of the content light is indicated by the stream or frame container from which it originates.
/// </summary>
public sealed record MediaContentLightInfo
{
    public uint? MaxContentLightLevel { get; init; }

    public uint? MaxFrameAverageLightLevel { get; init; }
}

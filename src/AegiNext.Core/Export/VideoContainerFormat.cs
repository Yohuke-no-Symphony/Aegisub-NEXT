namespace AegiNext.Export;

/// <summary>Rendered video export container; AUTO is a compatible parameter for unspecified formats, using the default container specified by the encoder.</summary>
public enum VideoContainerFormat
{
    AUTO,
    MP4,
    MKV,
    WEBM
}

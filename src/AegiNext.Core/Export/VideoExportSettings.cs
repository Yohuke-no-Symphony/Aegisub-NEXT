namespace AegiNext.Export;

/// <summary>Reusable, non-modifiable parameters that do not include project details, resource paths, or backend information during runtime.</summary>
public sealed record VideoExportSettings
{
    /// <summary>Output video encoding format.</summary>
    public VideoCodec Codec { get; init; } = VideoCodec.Auto;

    /// <summary>Output container; If not specified, the default format of the encoder will be used.</summary>
    public VideoContainerFormat Container { get; init; } = VideoContainerFormat.AUTO;

    /// <summary>The software or the hardware used for video encoding must be properly enabled.</summary>
    public VideoEncodingMode EncodingMode { get; init; } = VideoEncodingMode.SOFTWARE;

    /// <summary>Video quality or bitrate control mode.</summary>
    public VideoRateControlMode RateControlMode { get; init; } = VideoRateControlMode.CRF;

    /// <summary>Video encoding speed settings.</summary>
    public string Preset { get; init; } = "medium";

    /// <summary>For the quality value in CRF or CQ mode, the range is determined by the encoder's capabilities.</summary>
    public int Quality { get; init; } = 20;

    /// <summary>Video target bitrate in CQ, VBR, or CBR mode, measured in bits per second.</summary>
    public int VideoBitrate { get; init; } = 8000000;

    /// <summary>The way in which audio signals are processed during output.</summary>
    public AudioExportMode AudioMode { get; init; } = AudioExportMode.Copy;

    /// <summary>AAC or the target bitrate for audio encoded in Opus format, measured in bits per second.</summary>
    public int AudioBitrate { get; init; } = 192000;
}

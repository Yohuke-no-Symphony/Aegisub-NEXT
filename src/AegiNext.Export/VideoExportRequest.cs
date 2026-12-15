using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Projects;
using AegiNext.Media.Decoding;

namespace AegiNext.Export;

/// <summary>The independent rendered video export snapshot of the current project; the resource directory must be explicitly specified, and the final output will not overwrite existing files.</summary>
public sealed record VideoExportRequest(ProjectDocument Project, string ProjectDirectory, string OutputPath)
{
    /// <summary>The original file of the font family frozen during this export process; independent workers only read this snapshot.</summary>
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public VideoCodec Codec { get; init; } = VideoCodec.Auto;
    public VideoEncodingMode EncodingMode { get; init; } = VideoEncodingMode.SOFTWARE;
    public VideoRateControlMode RateControlMode { get; init; } = VideoRateControlMode.AUTOMATIC;
    public VideoDecodeMode DecodeMode { get; init; } = VideoDecodeMode.Auto;
    public int VideoBitrate { get; init; } = 8000000;
    public string Preset { get; init; } = "medium";
    public int Quality { get; init; } = 20;
    public AudioExportMode AudioMode { get; init; } = AudioExportMode.Copy;
    public int AudioBitrate { get; init; } = 192000;
    public string? FfmpegPath { get; init; }
    public string? WorkerPath { get; init; }

    /// <summary>Extract the rendering video export configuration to determine the container based on the actual output path suffix. Maintain the automatic code control intention that is compatible with requests.</summary>
    public VideoExportSettings ToSettings()
    {
        return new()
        {
            Codec = Codec,
            Container = VideoExportCapabilities.GetContainer(Path.GetExtension(OutputPath)),
            EncodingMode = EncodingMode,
            RateControlMode = RateControlMode,
            Preset = Preset,
            Quality = Quality,
            VideoBitrate = VideoBitrate,
            AudioMode = AudioMode,
            AudioBitrate = AudioBitrate
        };
    }

    /// <summary>Create a new request using the specified rendering video export settings, retaining the project snapshot, decoding mode, and all execution paths.</summary>
    public VideoExportRequest WithSettings(VideoExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return this with
        {
            Codec = settings.Codec,
            EncodingMode = settings.EncodingMode,
            RateControlMode = settings.RateControlMode,
            Preset = settings.Preset,
            Quality = settings.Quality,
            VideoBitrate = settings.VideoBitrate,
            AudioMode = settings.AudioMode,
            AudioBitrate = settings.AudioBitrate
        };
    }
}

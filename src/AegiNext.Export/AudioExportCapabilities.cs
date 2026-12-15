namespace AegiNext.Export;

/// <summary>Containers for independent audio formats, along with effective encoding parameters.</summary>
public static class AudioExportCapabilities
{
    /// <summary>Obtain the file extension corresponding to the format.</summary>
    public static string GetExtension(AudioFileFormat format) => format switch
    {
        AudioFileFormat.Copy => ".mka",
        AudioFileFormat.Wav => ".wav",
        AudioFileFormat.Flac => ".flac",
        AudioFileFormat.Mp3 => ".mp3",
        AudioFileFormat.Aac => ".m4a",
        AudioFileFormat.Opus => ".opus",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    /// <summary>Does the target format support lossy encoding rates?</summary>
    public static bool UsesBitrate(AudioFileFormat format)
    {
        _ = GetExtension(format);
        return format is AudioFileFormat.Mp3 or AudioFileFormat.Aac or AudioFileFormat.Opus;
    }

    /// <summary>The maximum bitrate that can be obtained through lossy encoding is indicated in bits per second.</summary>
    public static int GetMaximumBitrate(AudioFileFormat format)
    {
        _ = GetExtension(format);
        return format == AudioFileFormat.Mp3 ? 320000 : 512000;
    }

    internal static string GetEncoder(AudioFileFormat format) => format switch
    {
        AudioFileFormat.Copy => "copy",
        AudioFileFormat.Wav => "pcm_s24le",
        AudioFileFormat.Flac => "flac",
        AudioFileFormat.Mp3 => "libmp3lame",
        AudioFileFormat.Aac => "aac",
        AudioFileFormat.Opus => "libopus",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    internal static string GetCodec(AudioFileFormat format) => format switch
    {
        AudioFileFormat.Mp3 => "mp3",
        AudioFileFormat.Opus => "opus",
        AudioFileFormat.Copy => throw new ArgumentException("Copy mode uses the source track codec.", nameof(format)),
        _ => GetEncoder(format)
    };

    internal static void ValidateOptions(AudioFileFormat format, int bitrate)
    {
        if (UsesBitrate(format) && (bitrate < 32000 || bitrate > GetMaximumBitrate(format)))
        {
            throw new ArgumentOutOfRangeException(nameof(bitrate), "The audio bitrate exceeds the range supported by the target format.");
        }
    }
}

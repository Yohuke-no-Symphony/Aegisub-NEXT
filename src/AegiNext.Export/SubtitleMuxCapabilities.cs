namespace AegiNext.Export;

/// <summary>The container and text subtitle encoding for export are only remuxed.</summary>
public static class SubtitleMuxCapabilities
{
    public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly(new[] { ".mkv", ".mp4" });

    /// <summary>Obtain the subtitle encoding for the target container; containers that do not support this feature will be rejected immediately.</summary>
    public static string GetSubtitleCodec(string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        return extension.ToLowerInvariant() switch
        {
            ".mkv" => "subrip",
            ".mp4" => "mov_text",
            _ => throw new ArgumentException("The embedded subtitle only supports MKV or MP4 containers.", nameof(extension))
        };
    }
}

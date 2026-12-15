using System.Collections.Immutable;

namespace AegiNext.Desktop.Workspace;

/// <summary>The "Open Audio" dialog box supports pure audio files with certain file extensions. However, actual availability is still determined by the system's detection mechanisms.</summary>
internal static class AudioFileTypes
{
    private static ImmutableArray<string> Extensions { get; } =
        [".wav", ".flac", ".mp3", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wma", ".aiff", ".aif", ".alac", ".ac3", ".eac3", ".dts", ".mka", ".ape", ".wv", ".tta"];

    internal static string[] Patterns => [.. Extensions.Select(extension => "*" + extension)];

    internal static bool SupportsPath(string path)
    {
        return Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }
}

using System.Collections.Immutable;
using System.Security;
using AegiNext.Desktop.Rendering;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Settings.UserData;

internal static class UserDataUsageScanner
{
    internal static UserDataUsageSnapshot Scan(string directory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var previews = FontNamePreviewCache.GetDirectoryPath(root);
        var embeddings = SpeakerEmbeddingCache.GetDirectoryPath(root);
        (long Bytes, int Count) fonts = default;
        (long Bytes, int Count) speakers = default;
        var artifacts = Path.Combine(root, "automation", "artifacts");
        var pending = new Stack<(string Path, UserDataCategory Category)>();
        pending.Push((root, UserDataCategory.OTHER));
        var totals = new Dictionary<UserDataCategory, long>();
        var incomplete = false;
        while (pending.TryPop(out var folder))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (File.GetAttributes(folder.Path).HasFlag(FileAttributes.ReparsePoint))
                {
                    incomplete = true;
                    continue;
                }

                foreach (var entry in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            continue;
                        }

                        if (entry is DirectoryInfo child)
                        {
                            var group = folder.Path == root ? ClassifyDirectory(child.Name) : folder.Category;
                            pending.Push((child.FullName, child.FullName == artifacts ? UserDataCategory.AUTOMATION : group));
                        }
                        else if (entry is FileInfo file)
                        {
                            var group = folder.Path == root ? ClassifyFile(file.Name) : folder.Category;
                            var bytes = file.Length;
                            if (folder.Path == previews && FontNamePreviewCache.IsCacheFileName(file.Name))
                            {
                                group = UserDataCategory.CACHE;
                                fonts = (fonts.Bytes + bytes, fonts.Count + 1);
                            }
                            else if (folder.Path == embeddings && SpeakerEmbeddingCache.IsCacheFileName(file.Name))
                            {
                                group = UserDataCategory.CACHE;
                                speakers = (speakers.Bytes + bytes, speakers.Count + 1);
                            }
                            totals[group] = checked(totals.GetValueOrDefault(group) + bytes);
                        }
                    }
                    catch (Exception error) when (IsFileError(error))
                    {
                        incomplete = true;
                    }
                }
            }
            catch (Exception error) when (folder.Path == root && error is FileNotFoundException or DirectoryNotFoundException)
            {
                return UserDataUsageSnapshot.Empty;
            }
            catch (Exception error) when (IsFileError(error))
            {
                incomplete = true;
            }
        }

        return new(totals.ToImmutableDictionary(), incomplete, fonts, speakers);
    }

    private static UserDataCategory ClassifyDirectory(string name) => name switch
    {
        "models" => UserDataCategory.SPEECH_MODELS,
        "effect-library" or "effect-designs" or "speakers" => UserDataCategory.LIBRARY,
        "fonts" => UserDataCategory.FONTS,
        "mcp" or "window-sizes" => UserDataCategory.SETTINGS,
        "logs" or ".settings-restore" => UserDataCategory.LOGS_AND_BACKUPS,
        _ when name.StartsWith("effect-library.legacy-", StringComparison.Ordinal) => UserDataCategory.LOGS_AND_BACKUPS,
        _ => UserDataCategory.OTHER
    };

    private static UserDataCategory ClassifyFile(string name) => name switch
    {
        "preferences.json" or "config.user.json" or "layouts.json" or "recent-projects.json" or "mcp-settings.json"
            or "subtitle-color-tags.json" or "subtitle-tags.json" or "timeline-audio-track-heights.json"
            or "last-automatic-update-check.txt" => UserDataCategory.SETTINGS,
        "subtitle-styles.aegistyles" or "effect-scripts.json" or "export-presets.aegiexports" => UserDataCategory.LIBRARY,
        _ when name.Contains(".corrupt-", StringComparison.Ordinal) => UserDataCategory.LOGS_AND_BACKUPS,
        _ => UserDataCategory.OTHER
    };

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException or SecurityException;
}

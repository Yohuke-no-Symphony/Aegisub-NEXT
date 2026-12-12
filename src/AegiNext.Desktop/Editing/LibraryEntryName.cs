using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Editing;

internal static class LibraryEntryName
{
    internal const int MAX_LENGTH = 128;

    internal static string? Normalize(string value)
    {
        try
        {
            var normalized = value.Trim().Normalize();
            return normalized.Length is > 0 and <= MAX_LENGTH && !normalized.Any(char.IsControl) ? normalized : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    internal static bool IsAvailable(string value, IEnumerable<string> existingNames)
    {
        return Normalize(value) is { } candidate && !existingNames.Any(name =>
            string.Equals(Normalize(name), candidate, StringComparison.OrdinalIgnoreCase));
    }

    internal static string Suggest(string prefix, IEnumerable<string> existingNames)
    {
        var names = NameSet(existingNames);
        var candidate = FitName(prefix, string.Empty);
        for (var number = 2; names.Contains(candidate); number++)
        {
            candidate = FitName(prefix, $" {number}");
        }
        return candidate;
    }

    internal static string Copy(string source, IEnumerable<string> existingNames)
    {
        var names = NameSet(existingNames);
        var number = 1;
        var candidate = FitName(source, Localization.Format("Settings.NumberedCopySuffix", number));
        while (names.Contains(candidate))
        {
            candidate = FitName(source, Localization.Format("Settings.NumberedCopySuffix", ++number));
        }
        return candidate;
    }

    private static HashSet<string> NameSet(IEnumerable<string> names)
    {
        return names.Select(Normalize).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string FitName(string prefix, string suffix)
    {
        prefix = prefix.Trim().Normalize();
        var length = Math.Min(prefix.Length, MAX_LENGTH - suffix.Length);
        if (length > 0 && char.IsHighSurrogate(prefix[length - 1]))
        {
            length--;
        }
        return prefix[..length].TrimEnd() + suffix;
    }
}

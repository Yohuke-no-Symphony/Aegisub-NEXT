using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Avalonia.Threading;

namespace AegiNext.Desktop.I18n;

/// <summary>Supports unified management of external language resources, current languages, and notifications regarding language changes.</summary>
public static class Localization
{
    private static readonly ConcurrentDictionary<string, CompositeFormat> formats = new(StringComparer.Ordinal);
    private static LocalizationSnapshot? snapshot;

    public static event EventHandler? LanguageChanged;
    public static bool IsInitialized => Volatile.Read(ref snapshot) is not null;
    public static IReadOnlyList<LanguageInfo> KnownLanguages => Snapshot.Catalog.KnownLanguages;
    public static IReadOnlyList<LocalizationDiagnostic> Diagnostics => Snapshot.Catalog.Diagnostics;
    public static string SelectedLanguageID => Snapshot.SelectedLanguageID;
    public static string CurrentLanguageID => Snapshot.CurrentLanguageID;

    private static LocalizationSnapshot Snapshot => Volatile.Read(ref snapshot) ??
        throw new InvalidOperationException("Localization.Initialize must be called before using localization.");

    /// <summary>Load the language packages from the specified directory, and apply the system language captured during initialization.</summary>
    public static void Initialize(string directory)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (IsInitialized)
        {
            throw new InvalidOperationException("Localization is already initialized.");
        }

        var catalog = LocalizationCatalog.Load(directory);
        var systemCulture = CultureInfo.CurrentUICulture;
        var current = catalog.ResolveLanguageID("system", systemCulture);
        Volatile.Write(ref snapshot, new(catalog, systemCulture, "system", current));
        ApplyCulture(current);
    }

    /// <summary>Reading the current language text. If any items are missing, English and the original language will be used instead.</summary>
    public static string Get(string key)
    {
        var value = Snapshot;
        return value.Catalog.Get(value.CurrentLanguageID, key);
    }

    /// <summary>The UI thread will select the installed language or the system's default language, and notify all consumers immediately.</summary>
    public static void SetLanguage(string lang)
    {
        Dispatcher.UIThread.VerifyAccess();
        var previous = Snapshot;
        var current = previous.Catalog.ResolveLanguageID(lang, previous.SystemCulture);
        var selected = string.Equals(lang, "system", StringComparison.OrdinalIgnoreCase) ? "system" : current;
        if (previous.SelectedLanguageID == selected && previous.CurrentLanguageID == current)
        {
            return;
        }

        Volatile.Write(ref snapshot, previous with { SelectedLanguageID = selected, CurrentLanguageID = current });
        ApplyCulture(current);
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Use the current numerical culture to format the position parameter in localized text.</summary>
    public static string Format(string key, params object[] arguments)
    {
        return string.Format(CultureInfo.CurrentCulture, formats.GetOrAdd(Get(key), CompositeFormat.Parse), arguments);
    }

    internal static IObservable<string> Observe(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new LocalizationTextObservable(() => Get(key));
    }

    internal static IObservable<string> Observe(Func<string> textProvider)
    {
        ArgumentNullException.ThrowIfNull(textProvider);
        return new LocalizationTextObservable(textProvider);
    }

    private static void ApplyCulture(string languageId)
    {
        var culture = CultureInfo.GetCultureInfo(languageId);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}

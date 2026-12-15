using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Application.Presets;

/// <summary>Only the current version of .aegistyles ZIP is accepted. Style metadata should be stored separately from the duplicate font files.</summary>
public static class SubtitleStylePresetStore
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "The project budget constant is set to ALL_UPPER.")]
    public const int MAXIMUM_FILE_BYTES = EffectLibraryPackageStore.MAXIMUM_FILE_BYTES;

    /// <summary>Streaming mode explicitly declares the style packages that carry specified fonts. The older version JSON does not support this feature.</summary>
    public static async Task<SubtitleStylePackage> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var package = await EffectLibraryPackageStore.LoadCoreAsync(path, EffectLibraryArchiveKind.STYLES, cancellationToken).ConfigureAwait(false);
        return new() { Styles = package.Styles, IncludesFonts = package.IncludesFonts, FontFamilies = package.FontFamilies };
    }

    /// <summary>After verifying the font and styles thoroughly, the atomic style package can be replaced.</summary>
    public static Task SaveAsync(SubtitleStylePackage package, string path, CancellationToken cancellationToken = default)
    {
        return SaveAsync(package, path, null, cancellationToken);
    }

    /// <summary>After all the ZIP content is written, it enters the host's commit boundary.</summary>
    public static Task SaveAsync(SubtitleStylePackage package, string path, Action? beforeCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        return EffectLibraryPackageStore.SaveCoreAsync(new() { Styles = package.Styles, IncludesFonts = package.IncludesFonts, FontFamilies = package.FontFamilies },
            path, EffectLibraryArchiveKind.STYLES, beforeCommit, cancellationToken);
    }

    /// <summary>Encode the current style package for memory swapping or format validation purposes.</summary>
    public static byte[] Serialize(SubtitleStylePackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return EffectLibraryPackageStore.SerializeCore(new() { Styles = package.Styles, IncludesFonts = package.IncludesFonts, FontFamilies = package.FontFamilies }, EffectLibraryArchiveKind.STYLES, default);
    }

    /// <summary>Validate the current style package and return the metadata, fonts carried by the declaration, and their font families.</summary>
    public static SubtitleStylePackage Deserialize(ReadOnlySpan<byte> bytes)
    {
        var package = EffectLibraryPackageStore.DeserializeCore(bytes, EffectLibraryArchiveKind.STYLES, default);
        return new() { Styles = package.Styles, IncludesFonts = package.IncludesFonts, FontFamilies = package.FontFamilies };
    }
}

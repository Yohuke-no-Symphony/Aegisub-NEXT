using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Startup;

internal sealed class PersonalLibraryPaths
{
    internal PersonalLibraryPaths(string directory)
    {
        DirectoryPath = Path.GetFullPath(directory);
    }

    internal string DirectoryPath { get; }
    internal string EffectLibraryDirectory => Path.Combine(DirectoryPath, "effect-library");
    internal string EffectDesignerDirectory => Path.Combine(DirectoryPath, "effect-designs");
    internal string FontsDirectory => Path.Combine(DirectoryPath, "fonts");
    internal string EffectLibraryManifestFile => Path.Combine(EffectLibraryDirectory, "manifest.json");
    internal string LegacyStyleFile => Path.Combine(DirectoryPath, "subtitle-styles.aegistyles");
    internal string LegacyEffectFile => Path.Combine(DirectoryPath, "effect-scripts.json");
    internal string LegacyVoiceDirectory => Path.Combine(DirectoryPath, "speakers");
    internal string ExportPresetFile => Path.Combine(DirectoryPath, "export-presets.aegiexports");
    internal string ColorTagFile => Path.Combine(DirectoryPath, "subtitle-color-tags.json");

    internal void RequireExternalExportPath(string path)
    {
        var destination = UserSettingsTransferFiles.ResolvePhysicalPath(path);
        var root = UserSettingsTransferFiles.ResolvePhysicalPath(EffectLibraryDirectory);
        var designs = UserSettingsTransferFiles.ResolvePhysicalPath(EffectDesignerDirectory);
        var fontRoot = UserSettingsTransferFiles.ResolvePhysicalPath(FontsDirectory);
        var legacyVoices = UserSettingsTransferFiles.ResolvePhysicalPath(LegacyVoiceDirectory);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(destination, root, comparison) ||
            string.Equals(destination, designs, comparison) ||
            destination.StartsWith(designs + Path.DirectorySeparatorChar, comparison) ||
            string.Equals(destination, fontRoot, comparison) ||
            string.Equals(destination, legacyVoices, comparison) ||
            destination.StartsWith(legacyVoices + Path.DirectorySeparatorChar, comparison) ||
            destination.StartsWith(fontRoot + Path.DirectorySeparatorChar, comparison) ||
            destination.StartsWith(root + Path.DirectorySeparatorChar, comparison) ||
            string.Equals(destination, UserSettingsTransferFiles.ResolvePhysicalPath(ExportPresetFile), comparison) ||
            string.Equals(destination, UserSettingsTransferFiles.ResolvePhysicalPath(LegacyStyleFile), comparison) ||
            string.Equals(destination, UserSettingsTransferFiles.ResolvePhysicalPath(LegacyEffectFile), comparison))
        {
            throw new InvalidDataException("The export position cannot be located in the directory of the effect library that is currently in use.");
        }
    }

    internal string GetLibraryPath(PersonalLibraryKind kind)
    {
        return kind switch
        {
            PersonalLibraryKind.STYLE or PersonalLibraryKind.EFFECT or PersonalLibraryKind.EFFECT_LIBRARY or PersonalLibraryKind.EXPORT => EffectLibraryDirectory,
            PersonalLibraryKind.COLOR_TAG => ColorTagFile,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}

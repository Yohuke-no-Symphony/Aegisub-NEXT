using System.Diagnostics.CodeAnalysis;
using System.Text;
using AegiNext.Core.Projects;

namespace AegiNext.Export.Presets;

/// <summary>Verify the name, identity, explicit parameters, version, and collection budget of the portable rendering preset. No access to the file system is required.</summary>
public static class VideoExportPresetValidator
{
    public const int MAX_NAME_LENGTH = 128;
    private const int MAXIMUM_PRESETS = 256;

    /// <summary>Verify a named preset and its complete explicit rendering settings.</summary>
    public static void Validate(VideoExportPreset? preset)
    {
        Require(preset is not null && preset.Id != Guid.Empty, "The video export preset ID is invalid.");
        var name = preset.Name;
        Require(name is { Length: > 0 and <= MAX_NAME_LENGTH }, "The length of the rendered video export preset name must be between 1 and 128 characters.");
        ProjectValidator.ValidateText(name);
        Require(!name.Any(char.IsControl) && name == name.Trim() && name.IsNormalized(NormalizationForm.FormC),
            "The name of the rendered video export preset must use NFC Unicode and cannot contain control characters or leading/trailing spaces.");
        try
        {
            VideoExportSettingsValidator.ValidatePreset(preset.Settings);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("The parameters of the rendered video export preset are invalid.", error);
        }
    }

    /// <summary>Verify the current version, collection budget, and all presets. Identities and names without case sensitivity must be unique.</summary>
    public static void Validate(VideoExportPresetCollection? collection)
    {
        Require(collection is not null && collection.Version == VideoExportPresetCollection.CURRENT_VERSION,
            "The version of the rendered video export preset is not supported.");
        Require(!collection.Presets.IsDefault && collection.Presets.Length <= MAXIMUM_PRESETS,
            "The rendered video export preset collection is invalid or contains more than 256 items.");
        var identities = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in collection.Presets)
        {
            Validate(preset);
            Require(identities.Add(preset.Id) && names.Add(preset.Name), "The rendered video export preset identifiers or names are duplicated; names are case-insensitive.");
        }
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}

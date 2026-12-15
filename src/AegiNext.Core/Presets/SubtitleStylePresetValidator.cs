using System.Diagnostics.CodeAnalysis;
using System.Text;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Presets;

/// <summary>Verifying portable style metadata. No access to the file system or handling of font bytes is required.</summary>
public static class SubtitleStylePresetValidator
{
    /// <summary>Verify a self-contained style that does not carry the project-specific font identifier.</summary>
    public static void Validate(SubtitleStylePreset preset)
    {
        Require(preset is not null && preset.Id != Guid.Empty, "The preset identifier is invalid.");
        ValidateName(preset.Name);
        ProjectValidator.ValidateSubtitleStyle(preset.Style);
        Require(preset.Style.FontAssetId is null, "A portable style cannot reference a project font ID. Include the entire font family.");
        try
        {
            preset.TimingPostProcessor?.Validate();
        }
        catch (ArgumentOutOfRangeException error)
        {
            throw new InvalidDataException("The timing post-processor parameters associated with the subtitle style are invalid.", error);
        }
    }

    /// <summary>Verify the current version, collection budget, duplicate identifier, and name.</summary>
    public static void Validate(SubtitleStylePresetCollection collection)
    {
        Require(collection is not null && collection.Version == SubtitleStylePresetCollection.CURRENT_VERSION,
            "The subtitle style library version is not supported.");
        Require(!collection.Presets.IsDefault && collection.Presets.Length <= 256, "The style library collection is invalid or contains more than 256 items.");
        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in collection.Presets)
        {
            Require(preset is not null, "The preset cannot be null.");
            Validate(preset);
            Require(ids.Add(preset.Id) && names.Add(preset.Name), "The preset identifier or name is duplicated; names are case-insensitive.");
        }
    }

    private static void ValidateName(string name)
    {
        Require(name is { Length: > 0 and <= 128 }, "The length of the preset name must be between 1 and 128 characters.");
        ProjectValidator.ValidateText(name);
        Require(!name.Any(char.IsControl) && name == name.Trim() && name.IsNormalized(NormalizationForm.FormC),
            "The preset name must use NFC Unicode and cannot contain control characters or leading/trailing spaces.");
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}

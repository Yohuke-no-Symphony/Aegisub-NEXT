using AegiNext.Core.Effects;

namespace AegiNext.Application.Presets;

/// <summary>Verify the individual's identity, name, DSL content, and overall constraints of the library.</summary>
public static class EffectScriptPresetService
{
    /// <summary>Verified the individual user templates. The stable status of built-in scripts cannot be overwritten.</summary>
    public static EffectScript Validate(EffectScriptPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (preset.Id == Guid.Empty || string.IsNullOrWhiteSpace(preset.Name) || preset.Name.Length > 128 || preset.Source is null)
        {
            throw new InvalidDataException("The effect template must have a valid identifier and a name that does not exceed 128 characters.");
        }

        var script = EffectScriptParser.Parse(preset.Source);
        if (BuiltinEffectScripts.Templates.Any(item => item.Script.Id == script.Id))
        {
            throw new InvalidDataException("The built-in effect script cannot be overwritten; please use a new script identifier to save it as a personal template.");
        }

        return script;
    }

    /// <summary>Check the version, capacity, name, and all stability indicators of the collection. If any of these checks fail, the entire data file will be rejected.</summary>
    public static void Validate(EffectScriptPresetDocument collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (collection.Version != 1 || collection.Presets.IsDefault || collection.Presets.Length > 512)
        {
            throw new InvalidDataException("The effect script library version is invalid or contains more than 512 templates.");
        }

        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scriptIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var preset in collection.Presets)
        {
            if (preset is null)
            {
                throw new InvalidDataException("The effect template cannot be null.");
            }

            var script = Validate(preset);
            if (!ids.Add(preset.Id) || !names.Add(preset.Name.Trim()) || !scriptIds.Add(script.Id))
            {
                throw new InvalidDataException("The identifier, name of the effect template, or script identifier is duplicated.");
            }
        }
    }
}

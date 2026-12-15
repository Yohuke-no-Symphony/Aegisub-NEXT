using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>Read the built-in scripts from the same template that is included in the program. This ensures that the documentation is consistent with the actual behavior of the program.</summary>
public static class BuiltinEffectScripts
{
    private const string RESOURCE_PREFIX = "AegiNext.Effects.";
    private const string RESOURCE_SUFFIX = ".aegifx";
    private static readonly Lazy<ImmutableArray<EffectScriptTemplate>> templates = new(Load);

    public static ImmutableArray<EffectScriptTemplate> Templates => templates.Value;

    /// <summary>Return the built-in source text and parsing results based on the stability flag. Unknown flags indicate a failure.</summary>
    public static EffectScriptTemplate Get(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Templates.FirstOrDefault(template => string.Equals(template.Script.Id, id, StringComparison.Ordinal)) ??
            throw new KeyNotFoundException($"The built-in effect script does not exist: {id}.");
    }

    private static ImmutableArray<EffectScriptTemplate> Load()
    {
        var assembly = typeof(BuiltinEffectScripts).Assembly;
        var result = ImmutableArray.CreateBuilder<EffectScriptTemplate>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(RESOURCE_PREFIX, StringComparison.Ordinal) &&
                     name.EndsWith(RESOURCE_SUFFIX, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidDataException($"Missing built-in script resources: {resource}.");
            using var reader = new StreamReader(stream);
            var source = reader.ReadToEnd();
            var script = EffectScriptParser.Parse(source);
            if (resource != RESOURCE_PREFIX + script.Id + RESOURCE_SUFFIX || result.Any(template => template.Script.Id == script.Id))
            {
                throw new InvalidDataException($"The built-in script identifier is duplicate or does not match the file name: {resource}.");
            }

            result.Add(new(source, script));
        }

        if (result.Count == 0)
        {
            throw new InvalidDataException("There are no built-in effect scripts that are included with the program.");
        }

        return result.ToImmutable();
    }
}

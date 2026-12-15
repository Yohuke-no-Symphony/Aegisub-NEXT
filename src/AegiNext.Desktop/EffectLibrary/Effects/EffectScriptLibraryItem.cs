using System.Security.Cryptography;
using System.Text;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.EffectLibrary.Effects;

/// <summary>Built-in read-only scripts and personal templates are included in the setup list for unified projection.</summary>
public sealed record EffectScriptLibraryItem(EffectScriptPreset Preset, bool IsBuiltin)
{
    public Guid Id => Preset.Id;
    public string Name => Preset.Name;

    internal static string BuiltinNameKey(string id) => "Settings.Effect_" + id;

    internal static EffectScriptLibraryItem FromBuiltin(EffectScriptTemplate template)
    {
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(template.Script.Id)).AsSpan(0, 16));
        return new(new(id, Localization.Get(BuiltinNameKey(template.Script.Id)), template.Source), true);
    }
}

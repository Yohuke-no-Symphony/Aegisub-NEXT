using System.Security.Cryptography;
using System.Text;
using AegiNext.Rendering.Fonts;
using AegiNext.Core.Effects;
using System.Collections.Immutable;

namespace AegiNext.Desktop.Rendering;

internal sealed record EffectPresetPreviewRequest
{
    /// <summary>Freeze the card's identity, script version, host DPI, and immutable font directory. Subsequent UI updates require creating a new request.</summary>
    public EffectPresetPreviewRequest(string presetId, string source, long revision, double renderScaling,
        SystemFontCatalog? fontCatalog, ImmutableDictionary<string, EffectScriptParameterValue>? parameters = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetId);
        ArgumentNullException.ThrowIfNull(source);
        if (!double.IsFinite(renderScaling) || renderScaling <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(renderScaling));
        }
        PresetId = presetId;
        Source = source;
        Revision = revision;
        RenderScaling = renderScaling;
        FontCatalog = fontCatalog;
        Parameters = EffectScriptParameterIdentity.Normalize(source, parameters);
        SourceHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source + "\n" + EffectScriptParameterIdentity.Create(Parameters))));
    }

    public string PresetId { get; }
    public string Source { get; }
    public long Revision { get; }
    public double RenderScaling { get; }
    public SystemFontCatalog? FontCatalog { get; }
    public string SourceHash { get; }
    public ImmutableDictionary<string, EffectScriptParameterValue> Parameters { get; }
}

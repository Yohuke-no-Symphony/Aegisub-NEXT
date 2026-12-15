using System.Buffers.Binary;
using System.Text;
using AegiNext.Core.Projects;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;
using AegiNext.SubtitleFormats;
using SkiaSharp;

namespace AegiNext.Rendering.SubtitleFormats;

/// <summary>Use the font directory used for subtitle conversion and the project font to obtain the ASS font size conversion ratio.</summary>
public sealed class AssFontSizeResolver : IAssFontSizeResolver, IDisposable
{
    private const uint HHEA_TAG = 0x68686561;
    private const uint HEAD_TAG = 0x68656164;
    private const int USE_TYPO_METRICS = 1 << 7;

    private readonly SystemFontResolver fonts;
    private readonly DirectoryProjectAssetResolver? assets;
    private readonly IReadOnlyDictionary<Guid, ProjectAsset> fontAssets;
    private readonly Dictionary<(Guid? Asset, string Family, SubtitleFontVariant? Variant, bool Bold, bool Italic),
        (SKTypeface? Typeface, double? Scale)> resolvedFonts = new();
    private bool disposed;

    /// <summary>Bind the font directory snapshot, and you can also choose to provide font resources within the current project.</summary>
    public AssFontSizeResolver(string? projectDirectory = null, SystemFontCatalog? catalog = null,
        IEnumerable<ProjectAsset>? projectAssets = null)
    {
        fonts = new(catalog ?? SystemFontCatalog.Empty);
        assets = projectDirectory is null ? null : new(projectDirectory);
        fontAssets = (projectAssets ?? []).Where(asset => asset.Kind == ProjectAssetKind.FONT).ToDictionary(asset => asset.Id);
    }

    /// <inheritdoc />
    public double? ResolveScale(SubtitleStyle style) => Resolve(style).Scale;

    /// <inheritdoc />
    public bool? HasAllGlyphs(SubtitleStyle style, string text)
    {
        if (Resolve(style).Typeface is not { } typeface)
        {
            return null;
        }
        using var font = new SKFont(typeface);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsControl(rune) && !TextShaper.IsShapingControl(rune) && !font.ContainsGlyph(rune.Value))
            {
                return false;
            }
        }
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        foreach (var resolved in resolvedFonts.Values)
        {
            resolved.Typeface?.Dispose();
        }
        resolvedFonts.Clear();
        disposed = true;
    }

    private (SKTypeface? Typeface, double? Scale) Resolve(SubtitleStyle style)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var key = (style.FontAssetId, style.FontFamily, style.FontVariant, style.Bold, style.Italic);
        if (resolvedFonts.TryGetValue(key, out var cached))
        {
            return cached;
        }
        SKTypeface? typeface = null;
        double? scale = null;
        try
        {
            typeface = OpenTypeface(style);
            if (typeface is not null)
            {
                scale = GetScale(typeface);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            typeface?.Dispose();
            typeface = null;
        }
        var result = (typeface, scale);
        resolvedFonts.Add(key, result);
        return result;
    }

    private SKTypeface? OpenTypeface(SubtitleStyle style)
    {
        if (style.FontAssetId is { } id)
        {
            return assets is not null && fontAssets.TryGetValue(id, out var asset)
                ? SystemFontResolver.OpenProjectTypeface(assets, asset) : null;
        }
        var resolved = fonts.Resolve(style);
        if (resolved.Typeface is not { } typeface)
        {
            return null;
        }
        if (resolved.IsExactMatch || SystemFontResolver.IsGenericFamily(style.FontFamily) ||
            resolved.Face is { } face && SystemFontResolver.MatchesFamily(face, style.FontFamily) ||
            string.Equals(typeface.FamilyName, style.FontFamily, StringComparison.OrdinalIgnoreCase))
        {
            return typeface;
        }
        try
        {
            var metadata = OpenTypeFontMetadataReader.Read(typeface);
            if (metadata.FamilyAliases.Contains(style.FontFamily, StringComparer.OrdinalIgnoreCase) ||
                string.Equals(metadata.PostScriptName, style.FontFamily, StringComparison.OrdinalIgnoreCase))
            {
                return typeface;
            }
        }
        catch
        {
            typeface.Dispose();
            throw;
        }
        typeface.Dispose();
        return null;
    }

    private static double? GetScale(SKTypeface typeface)
    {
        var os2 = OpenTypeFontMetadataReader.ReadTable(typeface, OpenTypeFontMetadataReader.OS2_TAG).AsSpan();
        var windowsHeight = os2.Length >= 78 ? Signed(os2, 74) + Signed(os2, 76) : 0;
        var typoHeight = os2.Length >= 74 ? Signed(os2, 68) - Signed(os2, 70) : 0;
        var height = windowsHeight;
        if (height == 0 && ((os2.Length < 64 || (Signed(os2, 62) & USE_TYPO_METRICS) == 0) || typoHeight == 0))
        {
            var hhea = OpenTypeFontMetadataReader.ReadTable(typeface, HHEA_TAG).AsSpan();
            height = hhea.Length >= 8 ? Signed(hhea, 4) - Signed(hhea, 6) : 0;
        }
        if (height == 0)
        {
            height = typoHeight;
        }
        if (height == 0)
        {
            var head = OpenTypeFontMetadataReader.ReadTable(typeface, HEAD_TAG).AsSpan();
            height = head.Length >= 44 ? Signed(head, 42) - Signed(head, 38) : 0;
        }
        return height > 0 && typeface.UnitsPerEm > 0 ? (double)typeface.UnitsPerEm / height : null;
    }

    private static short Signed(ReadOnlySpan<byte> table, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(table[offset..]);
}

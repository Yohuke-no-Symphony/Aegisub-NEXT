using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;

namespace AegiNext.Rendering.Fonts;

/// <summary>Capture the original font family from the current application snapshot; if it is not covered by any application family, read from the system installation source.</summary>
public sealed class FontFamilySource : IFontFamilySource
{
    private readonly Func<SystemFontCatalog?> catalog;

    /// <summary>Borrow the current font snapshot held by the application, without caching directories that become invalid when the font library is updated.</summary>
    public FontFamilySource(Func<SystemFontCatalog?> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        this.catalog = catalog;
    }

    /// <summary>Use a fixed, immutable font directory as the source for this capture.</summary>
    public FontFamilySource(SystemFontCatalog catalog) : this(() => catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
    }

    /// <inheritdoc />
    public Task<FontFamilyBundle> CaptureAsync(string familyName, EmbeddedSubtitleFont? primaryFont = null,
        CancellationToken cancellationToken = default)
    {
        var current = catalog();
        return Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = current ?? new SystemFontCatalog();
            var target = FontFamilyCapture.ResolvePrimaryFamily(familyName, primaryFont);
            var matching = snapshot.Faces.Where(face => face.IsApplicationFont && FontFamilyCapture.Matches(face, target)).ToArray();
            if (matching.Length == 0)
            {
                return await new InstalledFontFamilySource(snapshot).CaptureAsync(target, primaryFont, cancellationToken).ConfigureAwait(false);
            }
            var canonical = matching[0].FamilyName;
            var files = matching.Select(face => face.ApplicationSource!.File)
                .Concat(snapshot.ApplicationFonts.Where(family => string.Equals(family.FamilyName, canonical, StringComparison.OrdinalIgnoreCase) ||
                    matching.Any(face => FontFamilyCapture.Matches(face, family.FamilyName))).SelectMany(family => family.Files));
            return FontFamilyCapture.Create(canonical, files, primaryFont);
        }, cancellationToken);
    }
}

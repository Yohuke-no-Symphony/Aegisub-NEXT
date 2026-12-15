using AegiNext.Core.Presets;

namespace AegiNext.Core.Fonts;

/// <summary>Capture a migratable font family that contains all available font files, from the current available font sources.</summary>
public interface IFontFamilySource
{
    /// <summary>Captured the specified font family. When the main font is provided, the target is determined based on its actual identifier, and all other available files are merged together.</summary>
    Task<FontFamilyBundle> CaptureAsync(string familyName, EmbeddedSubtitleFont? primaryFont = null,
        CancellationToken cancellationToken = default);
}

namespace AegiNext.Core.Fonts;

/// <summary>Verified that the font file is valid and contains the declared font family. No fonts are installed or modified during the process.</summary>
public interface IFontFamilyValidator
{
    /// <summary>Verify that the original font files are complete, and that their origins are properly documented.</summary>
    void Validate(FontFamilyBundle family);
}

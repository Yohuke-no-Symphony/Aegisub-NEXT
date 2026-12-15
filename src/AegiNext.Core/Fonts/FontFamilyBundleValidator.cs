using System.Diagnostics.CodeAnalysis;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Fonts;

/// <summary>Verify the identification, integrity, and content uniqueness of the original font family. Do not parse the font format or access the file system.</summary>
public static class FontFamilyBundleValidator
{
    public const int MAXIMUM_FONT_BYTES = 256 * 1024 * 1024;
    public const long MAXIMUM_TOTAL_FONT_BYTES = 1024L * 1024 * 1024;
    private static readonly HashSet<string> fontExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".ttf", ".otf", ".ttc", ".otc" };

    /// <summary>Verifying individual font families and their associated files is necessary. The same content should not appear more than once within the same family.</summary>
    public static void Validate(FontFamilyBundle family)
    {
        Require(family is not null, "The font family cannot be empty.");
        ValidateFamilyName(family.FamilyName);
        Require(!family.Files.IsDefaultOrEmpty, "The font family must include the original font files.");
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var font in family.Files)
        {
            ValidateFont(font);
            Require(hashes.Add(font.Sha256), "The same font file cannot be used multiple times within a font family.");
        }
    }

    /// <summary>Verify the total budget after deduplicating the unique font families and the entire collection based on the file content.</summary>
    public static void Validate(IEnumerable<FontFamilyBundle> families)
    {
        ArgumentNullException.ThrowIfNull(families);
        Require(families is not ImmutableArray<FontFamilyBundle> immutable || !immutable.IsDefault, "The font family collection must be initialized.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var family in families)
        {
            Validate(family);
            Require(names.Add(family.FamilyName), "The name of the font family is duplicated; names are case-insensitive.");
            foreach (var font in family.Files)
            {
                if (hashes.Add(font.Sha256))
                {
                    total += font.Data.Length;
                    Require(total <= MAXIMUM_TOTAL_FONT_BYTES, "The original font files exceed 1 GiB in total.");
                }
            }
        }
    }

    /// <summary>Verify the structure and integrity of the local font library. Keep the single-file budget, without restricting the total cumulative capacity.</summary>
    public static void ValidateLibrary(IEnumerable<FontFamilyBundle> families)
    {
        ArgumentNullException.ThrowIfNull(families);
        Require(families is not ImmutableArray<FontFamilyBundle> immutable || !immutable.IsDefault, "The font family collection must be initialized.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in families)
        {
            Validate(family);
            Require(names.Add(family.FamilyName), "The name of the font family is duplicated; names are case-insensitive.");
        }
    }

    /// <summary>Verified that the font families are persistent.</summary>
    public static void ValidateFamilyName(string name)
    {
        Require(name is { Length: > 0 and <= 512 }, "The name of the font family must consist of 1 to 512 characters.");
        ProjectValidator.ValidateText(name);
        Require(name == name.Trim() && !name.Any(char.IsControl) && name.IsNormalized(NormalizationForm.FormC),
            "The name of the font family must use NFC Unicode, and it should not contain any control characters or leading/trailing spaces.");
    }

    /// <summary>Verify the standard file name, byte budget of a single original font file, and SHA-256.</summary>
    public static void ValidateFont(EmbeddedSubtitleFont font)
    {
        Require(font is not null, "The font file cannot be empty.");
        var name = font.FileName;
        Require(name is { Length: > 0 and <= 128 }, "The file name of the font is invalid.");
        ProjectValidator.ValidateText(name);
        Require(!name.Any(character => char.IsControl(character) || "/\\:<>\"|?*".Contains(character, StringComparison.Ordinal)) &&
            !name.EndsWith('.') && !name.EndsWith(' ') && name.IsNormalized(NormalizationForm.FormC) &&
            fontExtensions.Contains(Path.GetExtension(name)), "Font files must use a valid TTF, OTF, TTC, or OTC file name.");
        Require(!IsWindowsDeviceName(name.Split('.')[0]), "Font files cannot use platform-reserved names.");
        Require(!font.Data.IsDefaultOrEmpty && font.Data.Length <= MAXIMUM_FONT_BYTES, "The font is empty or exceeds the specified limit of 256 MiB.");
        Require(font.Sha256 is { Length: 64 } && font.Sha256.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f'),
            "A font SHA-256 hash must contain 64 lowercase hexadecimal digits.");
        Require(string.Equals(Convert.ToHexStringLower(SHA256.HashData(font.Data.AsSpan())), font.Sha256, StringComparison.Ordinal),
            "The font content does not match SHA-256.");
    }

    private static bool IsWindowsDeviceName(string stem)
    {
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            stem.Length == 4 && stem[3] is >= '1' and <= '9' &&
            (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}

using System.Buffers;

namespace AegiNext.Desktop.Settings;

/// <summary>An opaque sRGB color that is shared among windows under a certain light and shadow theme.</summary>
public sealed record InterfacePalette(string Background, string Surface, string Border, string Foreground,
    string Muted, string Success, string Warning, string Error)
{
    private static readonly SearchValues<char> hexadecimalCharacters = SearchValues.Create("0123456789abcdefABCDEF");

    public string SectionBackground { get; init; } = Surface;

    public static InterfacePalette Light { get; } = new(
        Background: "#F2F4F8", Surface: "#FFFFFF", Border: "#DDE2EA", Foreground: "#000000",
        Muted: "#627087", Success: "#15803D", Warning: "#B45309", Error: "#B42318")
    {
        SectionBackground = "#F2F5F9"
    };

    public static InterfacePalette Dark { get; } = new(
        Background: "#12151C", Surface: "#1C222D", Border: "#303949", Foreground: "#FFFFFF",
        Muted: "#9AAAC2", Success: "#4ADE80", Warning: "#FBBF24", Error: "#FF9A9A")
    {
        SectionBackground = "#232A36"
    };

    /// <summary>Check whether the color of each interface is a six-digit RGB hexadecimal value.</summary>
    public void Validate()
    {
        if (!IsValidColor(Background) || !IsValidColor(Surface) || !IsValidColor(SectionBackground) ||
            !IsValidColor(Border) || !IsValidColor(Foreground) ||
            !IsValidColor(Muted) || !IsValidColor(Success) || !IsValidColor(Warning) || !IsValidColor(Error))
        {
            throw new InvalidDataException("The interface colors must follow the #RRGGBB format.");
        }
    }

    internal static bool IsValidColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && !color.AsSpan(1).ContainsAnyExcept(hexadecimalCharacters);
}

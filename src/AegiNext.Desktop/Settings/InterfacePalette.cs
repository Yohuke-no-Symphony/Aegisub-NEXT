using System.Buffers;

namespace AegiNext.Desktop.Settings;

/// <summary>一种明暗主题下各窗口共用的不透明 sRGB 界面色。</summary>
public sealed record InterfacePalette(string Background, string Surface, string Border, string Foreground,
    string Muted, string Success, string Warning, string Error)
{
    private static readonly SearchValues<char> hexadecimalCharacters = SearchValues.Create("0123456789abcdefABCDEF");

    public static InterfacePalette Light { get; } = new(
        Background: "#F2F4F8", Surface: "#FFFFFF", Border: "#DDE2EA", Foreground: "#000000",
        Muted: "#627087", Success: "#15803D", Warning: "#B45309", Error: "#B42318");

    public static InterfacePalette Dark { get; } = new(
        Background: "#12151C", Surface: "#1C222D", Border: "#303949", Foreground: "#FFFFFF",
        Muted: "#9AAAC2", Success: "#4ADE80", Warning: "#FBBF24", Error: "#FF9A9A");

    /// <summary>检查每个界面颜色是否为六位 RGB 十六进制值。</summary>
    public void Validate()
    {
        if (!IsValidColor(Background) || !IsValidColor(Surface) || !IsValidColor(Border) || !IsValidColor(Foreground) ||
            !IsValidColor(Muted) || !IsValidColor(Success) || !IsValidColor(Warning) || !IsValidColor(Error))
        {
            throw new InvalidDataException("界面配色必须使用 #RRGGBB 格式。");
        }
    }

    internal static bool IsValidColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && !color.AsSpan(1).ContainsAnyExcept(hexadecimalCharacters);
}

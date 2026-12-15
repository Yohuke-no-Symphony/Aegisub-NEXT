using System.Globalization;
using AegiNext.Core.Projects;
using Avalonia.Media;

namespace AegiNext.Desktop.Editing;

/// <summary>The sRGB and HEX codecs clearly use the CSS sequence; the project continues to maintain linearity.</summary>
public static class ColorHexCodec
{
    /// <summary>Read from #RRGGBB or #RRGGBBAA; six-digit opaque codes. When Alpha is turned off, the existing transparency remains intact.</summary>
    public static bool TryParse(string text, double previousAlpha, bool alphaEnabled, out SceneColor value)
    {
        value = default;
        var token = text.Trim();
        if (token.Length is not (7 or 9) || token[0] != '#' ||
            !uint.TryParse(token.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var packed))
        {
            return false;
        }

        var withAlpha = token.Length == 9;
        var red = (byte)(packed >> (withAlpha ? 24 : 16));
        var green = (byte)(packed >> (withAlpha ? 16 : 8));
        var blue = (byte)(packed >> (withAlpha ? 8 : 0));
        var color = SceneColorConversion.FromColor(Color.FromArgb(255, red, green, blue));
        value = color with { Alpha = alphaEnabled ? withAlpha ? (byte)packed / 255d : 1 : previousAlpha };
        return true;
    }

    /// <summary>The linear color mapping is performed to sRGB HEX. This mapping is only for display purposes and does not affect the actual values in the project.</summary>
    public static string Format(SceneColor value, bool includeAlpha)
    {
        var color = SceneColorConversion.ToColor(value);
        return includeAlpha ? $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}" : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}

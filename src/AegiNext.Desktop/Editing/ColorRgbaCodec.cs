using System.Globalization;
using AegiNext.Core.Projects;
using Avalonia.Media;

namespace AegiNext.Desktop.Editing;

/// <summary>Four sRGB bytes separated by commas are used to define the conversion between linear colors and projects.</summary>
public static class ColorRgbaCodec
{
    /// <summary>Read four integers ranging from 0 to 255; retain the project's transparency when Alpha is turned off.</summary>
    public static bool TryParse(string text, double previousAlpha, bool alphaEnabled, out SceneColor value)
    {
        value = default;
        var parts = text.Split(',');
        if (parts.Length != 4)
        {
            return false;
        }

        var components = new byte[4];
        for (var index = 0; index < components.Length; index++)
        {
            if (!byte.TryParse(parts[index].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out components[index]))
            {
                return false;
            }
        }

        var color = SceneColorConversion.FromColor(Color.FromArgb(255, components[0], components[1], components[2]));
        value = color with { Alpha = alphaEnabled ? components[3] / 255d : previousAlpha };
        return true;
    }

    /// <summary>Convert the linear color to sRGB bytes; the formatting itself does not modify the HDR project values.</summary>
    public static string Format(SceneColor value)
    {
        var color = SceneColorConversion.ToColor(value);
        return $"{color.R},{color.G},{color.B},{color.A}";
    }
}

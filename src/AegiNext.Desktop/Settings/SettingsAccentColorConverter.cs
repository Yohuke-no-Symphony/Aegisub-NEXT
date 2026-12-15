using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace AegiNext.Desktop.Settings;

/// <summary>The color selector supports local presentation of RGB strings, which can be persisted across sessions.</summary>
public sealed class SettingsAccentColorConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Color.Parse(value as string ?? WorkbenchPreferences.DEFAULT_ACCENT_COLOR);
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var color = (Color)value!;
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}

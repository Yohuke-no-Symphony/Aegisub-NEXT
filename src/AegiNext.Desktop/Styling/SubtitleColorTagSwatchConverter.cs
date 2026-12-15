using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace AegiNext.Desktop.Styling;

/// <summary>Convert the RGB values of project or personal tags into theme-independent color dots.</summary>
public sealed class SubtitleColorTagSwatchConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string colorHex ? SubtitleColorTagPalette.ResolveSwatch(colorHex) : Brushes.Transparent;
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

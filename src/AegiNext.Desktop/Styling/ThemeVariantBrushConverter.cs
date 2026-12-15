using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Styling;

namespace AegiNext.Desktop.Styling;

/// <summary>Based on the actual theme of the control, select the appropriate brush from the light and dark brushes options.</summary>
public sealed class ThemeVariantBrushConverter : IMultiValueConverter
{
    /// <inheritdoc />
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [IBrush light, IBrush dark, ThemeVariant theme]
            ? theme == ThemeVariant.Dark ? dark : light
            : AvaloniaProperty.UnsetValue;
    }
}

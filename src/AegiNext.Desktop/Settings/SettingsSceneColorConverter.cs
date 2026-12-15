using System.Globalization;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace AegiNext.Desktop.Settings;

/// <summary>For the color conversion in the style page, only those colors that are explicitly specified will be converted back into linear colors.</summary>
public sealed class SettingsSceneColorConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return SceneColorConversion.ToColor((SceneColor)value!);
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return SceneColorConversion.FromColor((Color)value!);
    }
}

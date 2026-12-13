using AegiNext.Desktop.Settings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AegiNext.Desktop.Styling;

internal static class WorkbenchThemeColors
{
    internal static void Apply(Avalonia.Application application, string accentColor, InterfacePalette light, InterfacePalette dark)
    {
        var accent = Color.Parse(accentColor);
        if (!application.Resources.TryGetValue("SystemAccentColor", out var current) || !accent.Equals(current))
        {
            application.Resources["SystemAccentColor"] = accent;
        }

        var fluent = application.Styles.OfType<FluentTheme>().FirstOrDefault();
        ApplyVariant(application.Resources, fluent, ThemeVariant.Light, accent, light);
        ApplyVariant(application.Resources, fluent, ThemeVariant.Dark, accent, dark);
    }

    private static void ApplyVariant(IResourceDictionary resources, FluentTheme? fluent, ThemeVariant variant,
        Color accent, InterfacePalette colors)
    {
        if (!resources.ThemeDictionaries.TryGetValue(variant, out var existing) || existing is not ResourceDictionary brushes)
        {
            brushes = new();
            resources.ThemeDictionaries[variant] = brushes;
        }

        SetBrush(brushes, "PreviewBackground", colors.Background);
        SetBrush(brushes, "PreviewSurface", colors.Surface);
        SetBrush(brushes, "PreviewBorder", colors.Border);
        SetBrush(brushes, "PreviewForeground", colors.Foreground);
        SetBrush(brushes, "PreviewMuted", colors.Muted);
        SetBrush(brushes, "WorkbenchAppearanceActive", colors.Success);
        SetBrush(brushes, "WorkbenchAppearanceInactive", colors.Warning);
        SetBrush(brushes, "PreviewError", colors.Error);

        if (fluent is null)
        {
            return;
        }

        if (!fluent.Palettes.TryGetValue(variant, out var palette))
        {
            palette = new();
            fluent.Palettes[variant] = palette;
        }

        palette.Accent = accent;
        palette.BaseHigh = Color.Parse(colors.Foreground);
        if (fluent.TryGetResource("SystemControlForegroundBaseHighBrush", variant, out var foreground) &&
            foreground is SolidColorBrush brush)
        {
            brush.Color = palette.BaseHigh;
        }
    }

    private static void SetBrush(ResourceDictionary resources, string key, string hex)
    {
        var color = Color.Parse(hex);
        if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
        }
    }
}

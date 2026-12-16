using AegiNext.Desktop.Settings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AegiNext.Desktop.Styling;

internal static class WorkbenchThemeColors
{
    public const double SELECTED_BACKGROUND_OPACITY = 0.14;
    public const double HOVER_BACKGROUND_OPACITY = 0.06;

    internal static bool IsSystemLight =>
        Avalonia.Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light;

    internal static void Apply(Avalonia.Application application, string accentColor, InterfacePalette light, InterfacePalette dark) =>
        Apply(application, accentColor, light, accentColor, dark);

    internal static void Apply(Avalonia.Application application, string lightAccent, InterfacePalette light,
        string darkAccent, InterfacePalette dark)
    {
        var fluent = application.Styles.OfType<FluentTheme>().FirstOrDefault();
        ApplyVariant(application.Resources, fluent, ThemeVariant.Light, lightAccent, light);
        ApplyVariant(application.Resources, fluent, ThemeVariant.Dark, darkAccent, dark);
    }

    private static void ApplyVariant(IResourceDictionary resources, FluentTheme? fluent, ThemeVariant variant,
        string accentColor, InterfacePalette colors)
    {
        if (!resources.ThemeDictionaries.TryGetValue(variant, out var existing) || existing is not ResourceDictionary brushes)
        {
            brushes = new();
            resources.ThemeDictionaries[variant] = brushes;
        }

        var accent = Color.Parse(accentColor);
        if (!brushes.TryGetValue("SystemAccentColor", out var current) || !accent.Equals(current))
        {
            brushes["SystemAccentColor"] = accent;
        }
        SetBrush(brushes, "WorkbenchDockActiveForeground", accentColor);
        SetBrush(brushes, "WorkbenchDockTabSelectedBackground", accentColor, SELECTED_BACKGROUND_OPACITY);
        SetBrush(brushes, "WorkbenchMenuPressed", accentColor, 0.24);
        SetBrush(brushes, "WorkbenchSectionBackground", colors.SectionBackground);
        SetBrush(brushes, "WorkbenchSectionHover", accentColor, HOVER_BACKGROUND_OPACITY);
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

    private static void SetBrush(ResourceDictionary resources, string key, string hex, double opacity = 1)
    {
        var color = Color.Parse(hex);
        if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color, opacity);
        }
    }
}

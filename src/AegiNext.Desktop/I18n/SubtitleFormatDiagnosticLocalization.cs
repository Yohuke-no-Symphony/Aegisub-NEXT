using AegiNext.SubtitleFormats;

namespace AegiNext.Desktop.I18n;

internal static class SubtitleFormatDiagnosticLocalization
{
    internal static string Get(SubtitleFormatDiagnostic diagnostic)
    {
        return (diagnostic.Code, diagnostic.FontFamily) switch
        {
            ("Ass.FontSizeMetricsUnavailable", { } family) => Localization.Format("Workbench.AssFontSizeMetricsUnavailable", family),
            ("Ass.FontSizeFontFallback", { } family) => Localization.Format("Workbench.AssFontSizeFontFallback", family),
            _ => diagnostic.Message
        };
    }
}

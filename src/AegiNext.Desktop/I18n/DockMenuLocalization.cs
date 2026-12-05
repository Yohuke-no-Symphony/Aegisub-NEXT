using Avalonia.Controls;

namespace AegiNext.Desktop.I18n;

internal static class DockMenuLocalization
{
    internal static void Apply(IResourceDictionary resources)
    {
        Set("Float", "ToolChromeControlFloatString", "ToolTabStripItemFloatString", "ToolPinItemControlFloatString");
        Set("FloatAll", "ToolTabStripItemFloatAllString");
        Set("Dock", "ToolChromeControlDockString", "ToolTabStripItemDockString");
        Set("AutoHide", "ToolChromeControlAutoHideString", "ToolTabStripItemAutoHideString");
        Set("DockAsDocument", "ToolChromeControlDockAsDocumentString", "ToolTabStripItemDockAsDocumentString", "ToolPinItemControlDockAsDocumentString");
        Set("Show", "ToolPinItemControlShowString");
        Set("Close", "ToolChromeControlCloseString", "ToolTabStripItemCloseString", "ToolPinItemControlCloseString");

        void Set(string action, params ReadOnlySpan<string> resourceKeys)
        {
            var label = Localization.Get("Menus.Dock." + action);
            foreach (var key in resourceKeys)
            {
                resources[key] = label;
            }
        }
    }
}

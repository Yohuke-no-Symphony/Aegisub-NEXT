using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed partial class McpSettingsView : UserControl
{
    public McpSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed partial class AutoTimingView : UserControl
{
    public AutoTimingView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>Display a loading status that does not interfere with the focus of the host content.</summary>
public sealed partial class LoadingOverlay : UserControl
{
    public static readonly StyledProperty<string> MessageProperty =
        AvaloniaProperty.Register<LoadingOverlay, string>(nameof(Message), string.Empty);

    /// <summary>Create a loading mask that is controlled by the host at the appropriate time for display.</summary>
    public LoadingOverlay()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public string Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }
}

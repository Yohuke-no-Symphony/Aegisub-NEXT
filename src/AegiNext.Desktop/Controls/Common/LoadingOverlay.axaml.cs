using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>在宿主内容上显示不抢占焦点的加载状态。</summary>
public sealed partial class LoadingOverlay : UserControl
{
    public static readonly StyledProperty<string> MessageProperty =
        AvaloniaProperty.Register<LoadingOverlay, string>(nameof(Message), string.Empty);

    /// <summary>创建由宿主控制显示时机的加载遮罩。</summary>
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

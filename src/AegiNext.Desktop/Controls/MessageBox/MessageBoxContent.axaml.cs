using AegiNext.Desktop.Controls.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>呈现各类模态消息窗口共用的正文、附加字段及操作栏。</summary>
public sealed partial class MessageBoxContent : UserControl
{
    public static readonly StyledProperty<Control?> InputContentProperty =
        AvaloniaProperty.Register<MessageBoxContent, Control?>(nameof(InputContent));

    /// <summary>加载对话框的共享布局。</summary>
    public MessageBoxContent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public Control? InputContent
    {
        get => GetValue(InputContentProperty);
        set => SetValue(InputContentProperty, value);
    }

    internal WindowTitleBar TitleBar => this.FindControl<WindowTitleBar>("MessageBoxTitleBar")!;

    internal Button ButtonFor(MessageBoxAction action) => this.FindControl<Button>(action switch
    {
        MessageBoxAction.THIRD => "MessageBoxThirdButton",
        MessageBoxAction.CANCEL => "MessageBoxCancelButton",
        _ => "MessageBoxOkButton"
    })!;
}

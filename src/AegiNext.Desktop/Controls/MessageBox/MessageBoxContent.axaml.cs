using AegiNext.Desktop.Controls.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>It displays a common text area, additional fields, and operation buttons for various modal message windows.</summary>
public sealed partial class MessageBoxContent : UserControl
{
    public static readonly StyledProperty<Control?> InputContentProperty =
        AvaloniaProperty.Register<MessageBoxContent, Control?>(nameof(InputContent));

    /// <summary>Load the shared layout for the dialog box.</summary>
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

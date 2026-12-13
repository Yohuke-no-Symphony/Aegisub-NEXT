using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>使用色轮、RGBA、HEX 和共享色板选择颜色。</summary>
public sealed partial class InputColorMessageBox : MessageBoxWindow
{
    private readonly TextBox hex;

    /// <summary>构造 XAML 预览窗口。</summary>
    public InputColorMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
        hex = this.FindControl<TextBox>("ColorHex")!;
    }

    /// <summary>按指定的初始值和色板创建颜色输入窗口。</summary>
    public InputColorMessageBox(InputColorMessageBoxArgs args) : this(args, new InputColorMessageBoxViewModel(args))
    {
    }

    internal InputColorMessageBox(InputColorMessageBoxArgs args, InputColorMessageBoxViewModel model) : this()
    {
        Configure(args with { Width = args.Width ?? 720 }, model);
    }

    /// <inheritdoc />
    protected override bool FocusInput()
    {
        var focused = hex.Focus();
        hex.SelectAll();
        return focused;
    }
}

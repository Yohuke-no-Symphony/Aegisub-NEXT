using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>呈现带可选图标、详细信息和操作按钮的通用提示窗口。</summary>
public sealed partial class CommonMessageBox : MessageBoxWindow
{
    /// <summary>构造 XAML 预览窗口。</summary>
    public CommonMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>根据提示参数构造模态窗口。</summary>
    public CommonMessageBox(CommonMessageBoxArgs args) : this()
    {
        Configure(args, new CommonMessageBoxViewModel(args));
    }
}

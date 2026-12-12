using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>呈现以列表索引绑定选择的通用下拉窗口。</summary>
public sealed partial class ComboMessageBox : MessageBoxWindow
{
    /// <summary>构造 XAML 预览窗口。</summary>
    public ComboMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
    }

    internal ComboMessageBox(MessageBoxArgs args, ComboMessageBoxViewModel model) : this()
    {
        Configure(args, model);
    }

    private ComboBox ComboInput => this.FindControl<ComboBox>("MessageBoxComboInput")!;

    protected override bool IsInputPopupOpen => ComboInput.IsDropDownOpen;

    protected override bool FocusInput() => ComboInput.Focus();
}

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>呈现保留原始文字草稿的通用数值输入。</summary>
public sealed partial class InputNumberMessageBox : MessageBoxWindow
{
    /// <summary>构造 XAML 预览窗口。</summary>
    public InputNumberMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>根据参数预填整数或小数输入。</summary>
    public InputNumberMessageBox(InputNumberMessageBoxArgs args) : this()
    {
        Configure(args, new InputNumberMessageBoxViewModel(args));
    }

    private NumericDraftInput NumberInput => this.FindControl<NumericDraftInput>("MessageBoxNumberInput")!;

    protected override bool FocusInput()
    {
        var focused = NumberInput.FocusInput();
        NumberInput.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.SelectAll();
        return focused;
    }

    protected override bool HandleInputKey(Key key)
    {
        if (!NumberInput.IsTitleDragging)
        {
            return false;
        }

        if (key == Key.Escape)
        {
            this.FindControl<NumericDragLabel>("MessageBoxNumberLabel")!.CancelDrag();
        }

        return true;
    }
}

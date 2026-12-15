using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Present a general numerical input that retains the original text draft.</summary>
public sealed partial class InputNumberMessageBox : MessageBoxWindow
{
    /// <summary>Construct the XAML preview window.</summary>
    public InputNumberMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>Enter the value as an integer or decimal based on the parameters.</summary>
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

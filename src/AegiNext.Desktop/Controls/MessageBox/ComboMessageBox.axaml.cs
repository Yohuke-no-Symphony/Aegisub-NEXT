using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>The general drop-down window is presented with a list of bindings for the selected items.</summary>
public sealed partial class ComboMessageBox : MessageBoxWindow
{
    /// <summary>Construct the XAML preview window.</summary>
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

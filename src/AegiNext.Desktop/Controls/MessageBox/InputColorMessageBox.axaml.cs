using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Use the color wheel, RGBA, HEX and shared palette to select colors.</summary>
public sealed partial class InputColorMessageBox : MessageBoxWindow
{
    private readonly TextBox hex;

    /// <summary>Construct the XAML preview window.</summary>
    public InputColorMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
        hex = this.FindControl<TextBox>("ColorHex")!;
    }

    /// <summary>Create a color input window using the specified initial values and palette.</summary>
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

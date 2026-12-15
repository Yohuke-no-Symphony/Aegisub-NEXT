using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>A general dialog box is displayed, featuring optional icons, detailed information, and operation buttons.</summary>
public sealed partial class CommonMessageBox : MessageBoxWindow
{
    /// <summary>Construct the XAML preview window.</summary>
    public CommonMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>Construct the modal window based on the provided parameters.</summary>
    public CommonMessageBox(CommonMessageBoxArgs args) : this()
    {
        Configure(args, new CommonMessageBoxViewModel(args));
    }
}

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>The presentation format for the library sharing options, along with the option to import data line by line, ensure that the context of the host services is preserved.</summary>
public sealed partial class EffectLibraryTransferView : UserControl
{
    /// <summary>Initialize the isolation context, then load and compile the binding page.</summary>
    public EffectLibraryTransferView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}

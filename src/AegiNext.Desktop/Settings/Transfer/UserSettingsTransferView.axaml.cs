using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Transfer;

/// <summary>It presents the operations of exporting personal settings, previewing import/export, and restoring the state upon next startup.</summary>
public sealed partial class UserSettingsTransferView : UserControl
{
    /// <summary>Load the independent page and isolate its context during initialization.</summary>
    public UserSettingsTransferView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}

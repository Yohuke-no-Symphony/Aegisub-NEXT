using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>维护效果库中的角色和录音。</summary>
public sealed partial class VoiceLibraryView : UserControl
{
    public VoiceLibraryView()
    {
        SetValue(DataContextProperty, null, Avalonia.Data.BindingPriority.Style);
        AvaloniaXamlLoader.Load(this);
    }
}

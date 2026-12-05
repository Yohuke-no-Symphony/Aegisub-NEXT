using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.VideoInfo;

internal sealed partial class VideoInfoMetadataView : UserControl
{
    public VideoInfoMetadataView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}

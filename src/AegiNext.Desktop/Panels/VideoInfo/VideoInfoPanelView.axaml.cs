using AegiNext.Desktop.Layouts;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.VideoInfo;

internal sealed partial class VideoInfoPanelView : UserControl, IWorkbenchPanelView
{
    internal VideoInfoPanelView(VideoInfoPanelViewModel viewModel)
    {
        DataContext = viewModel;
        AvaloniaXamlLoader.Load(this);
    }

    public string PanelId => WorkbenchPanelIds.VIDEO_INFO;

    /// <inheritdoc />
    public void CancelGestures()
    {
    }

    /// <inheritdoc />
    public void FocusInvalidField(string? fieldKey)
    {
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DataContext = null;
    }
}

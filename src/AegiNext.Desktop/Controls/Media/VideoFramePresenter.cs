using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Controls;

/// <summary>The control used to hold and release the video preview image. It retains the current screen when reattached to another host.</summary>
public sealed class VideoFramePresenter : Image, IDisposable
{
    private readonly VideoFrameSurface surface = new();
    private bool disposed;

    /// <summary>The frames whose identities have been verified by the playback controller are displayed here.</summary>
    public void Present(SdrVideoFrame frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        surface.Present(frame);
        Source = surface.Bitmap;
        InvalidateVisual();
    }

    /// <summary>Clearing and releasing the current preview does not affect the ongoing playback session.</summary>
    public void Clear()
    {
        Source = null;
        surface.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            Clear();
            surface.Dispose();
        }
    }
}

using System.Runtime.InteropServices;
using AegiNext.Desktop.Controls.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AegiNext.Desktop.Windowing;

internal sealed class WindowsWindowChrome : IWindowChrome
{
    private const string WINDOW_CLASS = "integrated-windows-titlebar";
    private readonly Window window;
    private readonly WindowTitleBar titleBar;
    private Size? deferredClientSize;
    private bool disposed;
    private bool refreshQueued;

    internal WindowsWindowChrome(Window window, WindowTitleBar titleBar)
    {
        this.window = window;
        this.titleBar = titleBar;
        window.Classes.Add(WINDOW_CLASS);
        window.ExtendClientAreaTitleBarHeightHint = titleBar.Height;
        window.ExtendClientAreaToDecorationsHint = true;
        window.Opened += OnPlatformLayoutChanged;
        window.ScalingChanged += OnPlatformLayoutChanged;
        window.Closed += OnClosed;
        window.PropertyChanged += OnWindowPropertyChanged;
        titleBar.PropertyChanged += OnTitleBarPropertyChanged;
        RefreshLayout();
    }

    /// <inheritdoc />
    public void ResizeClient(Size size)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        WindowChrome.ValidateClientSize(size);
        if (window.WindowState != WindowState.Normal)
        {
            deferredClientSize = size;
            return;
        }

        deferredClientSize = null;
        window.Width = size.Width;
        window.Height = size.Height;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        window.Opened -= OnPlatformLayoutChanged;
        window.ScalingChanged -= OnPlatformLayoutChanged;
        window.Closed -= OnClosed;
        window.PropertyChanged -= OnWindowPropertyChanged;
        titleBar.PropertyChanged -= OnTitleBarPropertyChanged;
        window.Classes.Remove(WINDOW_CLASS);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    private void OnPlatformLayoutChanged(object? sender, EventArgs e)
    {
        QueueRefresh();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == Window.WindowDecorationMarginProperty ||
            e.Property == Window.CanMinimizeProperty || e.Property == Window.CanMaximizeProperty ||
            e.Property == TopLevel.ClientSizeProperty)
        {
            QueueRefresh();
        }
    }

    private void OnTitleBarPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Layoutable.HeightProperty)
        {
            window.ExtendClientAreaTitleBarHeightHint = titleBar.Height;
        }
    }

    private void QueueRefresh()
    {
        if (disposed || refreshQueued)
        {
            return;
        }

        refreshQueued = true;
        Dispatcher.UIThread.Post(RefreshLayout, DispatcherPriority.Loaded);
    }

    private void RefreshLayout()
    {
        refreshQueued = false;
        if (disposed)
        {
            return;
        }

        if (deferredClientSize is { } size && window.WindowState == WindowState.Normal)
        {
            ResizeClient(size);
        }

        if (window.WindowState == WindowState.FullScreen)
        {
            titleBar.CaptionInsets = default;
            return;
        }

        WindowsRect? bounds = null;
        if (OperatingSystem.IsWindows() && window.IsVisible && window.WindowState != WindowState.Minimized &&
            window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: not 0 } handle &&
            WindowsNativeMethods.DwmGetWindowAttribute(handle.Handle, WindowsNativeMethods.DWMWA_CAPTION_BUTTON_BOUNDS,
                out var rect, (uint)Marshal.SizeOf<WindowsRect>()) == 0)
        {
            bounds = rect;
        }

        var width = WindowsChromeGeometry.GetCaptionWidth(bounds, window.RenderScaling, window.CanMinimize, window.CanMaximize);
        titleBar.CaptionInsets = new(0, 0, width, 0);
    }
}

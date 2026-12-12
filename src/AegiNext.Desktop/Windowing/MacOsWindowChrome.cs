using System.Runtime.Versioning;
using AegiNext.Desktop.Controls.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AegiNext.Desktop.Windowing;

[SupportedOSPlatform("macos")]
internal sealed class MacOsWindowChrome : IWindowChrome
{
    private readonly Window window;
    private readonly WindowTitleBar titleBar;
    private readonly bool useSrgbColorSpace;
    private double minimumTitleBarHeight;
    private double appliedTitleBarHeight;
    private bool disposed;
    private bool refreshQueued;

    internal MacOsWindowChrome(Window window, WindowTitleBar titleBar, bool useSrgbColorSpace)
    {
        this.window = window;
        this.titleBar = titleBar;
        this.useSrgbColorSpace = useSrgbColorSpace;
        minimumTitleBarHeight = titleBar.Height;
        appliedTitleBarHeight = minimumTitleBarHeight;
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = titleBar.Height;
        window.Opened += OnPlatformLayoutChanged;
        window.PropertyChanged += OnWindowPropertyChanged;
        window.ScalingChanged += OnPlatformLayoutChanged;
        window.Closed += OnClosed;
        titleBar.PropertyChanged += OnTitleBarPropertyChanged;
        RefreshLayout();
    }

    /// <inheritdoc />
    public void ResizeClient(Size size)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        WindowChrome.ValidateClientSize(size);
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
        window.PropertyChanged -= OnWindowPropertyChanged;
        window.ScalingChanged -= OnPlatformLayoutChanged;
        window.Closed -= OnClosed;
        titleBar.PropertyChanged -= OnTitleBarPropertyChanged;
    }

    private void OnPlatformLayoutChanged(object? sender, EventArgs e)
    {
        QueueRefresh();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == Window.WindowDecorationMarginProperty ||
            e.Property == TopLevel.ClientSizeProperty || e.Property == Visual.IsVisibleProperty)
        {
            QueueRefresh();
        }
    }

    private void OnTitleBarPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Layoutable.HeightProperty)
        {
            return;
        }

        window.ExtendClientAreaTitleBarHeightHint = titleBar.Height;
        if (titleBar.Height.Equals(appliedTitleBarHeight))
        {
            return;
        }

        minimumTitleBarHeight = titleBar.Height;
        QueueRefresh();
    }

    private void QueueRefresh()
    {
        if (disposed || refreshQueued)
        {
            return;
        }

        refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            refreshQueued = false;
            RefreshLayout();
        }, DispatcherPriority.Loaded);
    }

    private void RefreshLayout()
    {
        if (disposed || window.TryGetPlatformHandle() is not { HandleDescriptor: "NSWindow", Handle: not 0 } handle)
        {
            return;
        }

        if (useSrgbColorSpace)
        {
            MacOsWindowColorSpace.ApplySrgb(handle.Handle);
        }

        if (MacOsCaptionButtons.IsFullScreen(handle.Handle))
        {
            // AppKit shows the native toolbar over the extended client area in full screen.
            MacOsCaptionButtons.RemoveToolbar(handle.Handle);
            titleBar.CaptionInsets = default;
            appliedTitleBarHeight = minimumTitleBarHeight;
            titleBar.SetCurrentValue(Layoutable.HeightProperty, appliedTitleBarHeight);
            return;
        }

        if (window.WindowState == WindowState.FullScreen)
        {
            return;
        }

        MacOsCaptionButtons.EnsureToolbar(handle.Handle);
        var bounds = MacOsCaptionButtons.MeasureBounds(handle.Handle);
        var centeredHeight = bounds.Center.Y * 2;
        if (!double.IsFinite(centeredHeight) || centeredHeight <= 0)
        {
            return;
        }

        var minimumHeight = double.IsFinite(minimumTitleBarHeight) ? minimumTitleBarHeight : 0;
        appliedTitleBarHeight = Math.Max(minimumHeight, Math.Ceiling(centeredHeight));
        titleBar.CaptionInsets = new(Math.Max(0, bounds.Right), 0, 0, appliedTitleBarHeight - centeredHeight);
        titleBar.SetCurrentValue(Layoutable.HeightProperty, appliedTitleBarHeight);
    }
}

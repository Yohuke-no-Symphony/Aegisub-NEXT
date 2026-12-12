using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.Layouts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AegiNext.Desktop.Windowing;

internal sealed class WorkbenchWindowSizeMemory : IDisposable
{
    private readonly WindowSizeStore store;
    private readonly IDisposable openedSubscription;
    private readonly HashSet<Window> tracked = [];
    private readonly Dictionary<string, SavedWindowSize> pending = new(StringComparer.Ordinal);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    internal WorkbenchWindowSizeMemory(string preferencesDirectory)
    {
        store = new(preferencesDirectory);
        timer.Tick += OnSaveTick;
        openedSubscription = Window.WindowOpenedEvent.AddClassHandler<Window>(OnOpening);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        openedSubscription.Dispose();
        foreach (var window in tracked)
        {
            Unsubscribe(window);
        }
        tracked.Clear();
        Flush();
        timer.Tick -= OnSaveTick;
    }

    private void OnOpening(Window window, RoutedEventArgs args)
    {
        var type = window.GetType();
        if (type.Assembly != typeof(WorkbenchWindowSizeMemory).Assembly || window is WorkbenchFloatingHostWindow or MessageBoxWindow ||
            !window.CanResize || !tracked.Add(window))
        {
            return;
        }

        var key = type.FullName!;
        var saved = pending.GetValueOrDefault(key) ?? store.Read(key);
        if (saved is not null && window.WindowState == WindowState.Normal)
        {
            var owner = window.WindowStartupLocation == WindowStartupLocation.CenterOwner
                ? tracked.FirstOrDefault(candidate => candidate.IsActive) : null;
            var screen = window.Screens.ScreenFromWindow(owner ?? window) ?? window.Screens.Primary;
            var area = screen?.WorkingArea.Size.ToSize(screen.Scaling) ?? Size.Infinity;
            if (!window.SizeToContent.HasFlag(SizeToContent.Width))
            {
                window.SetCurrentValue(Window.WidthProperty, Clamp(saved.Width, window.MinWidth, window.MaxWidth, area.Width));
            }
            if (!window.SizeToContent.HasFlag(SizeToContent.Height))
            {
                window.SetCurrentValue(Window.HeightProperty, Clamp(saved.Height, window.MinHeight, window.MaxHeight, area.Height));
            }
        }
        window.Resized += OnResized;
        window.Closed += OnClosed;
    }

    private static double Clamp(double value, double minimum, double maximum, double screenExtent)
    {
        return Math.Clamp(value, minimum, Math.Max(minimum, Math.Min(maximum, screenExtent)));
    }

    private void OnResized(object? sender, WindowResizedEventArgs args)
    {
        if (sender is Window { WindowState: WindowState.Normal, IsVisible: true } window)
        {
            var size = new SavedWindowSize(args.ClientSize.Width, args.ClientSize.Height);
            if (size.IsValid)
            {
                pending[window.GetType().FullName!] = size;
                timer.Stop();
                timer.Start();
            }
        }
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        if (sender is Window window)
        {
            Unsubscribe(window);
            tracked.Remove(window);
            Flush();
        }
    }

    private void Unsubscribe(Window window)
    {
        window.Resized -= OnResized;
        window.Closed -= OnClosed;
    }

    private void OnSaveTick(object? sender, EventArgs args) => Flush();

    private void Flush()
    {
        timer.Stop();
        foreach (var (key, size) in pending)
        {
            store.Save(key, size);
        }
        pending.Clear();
    }
}

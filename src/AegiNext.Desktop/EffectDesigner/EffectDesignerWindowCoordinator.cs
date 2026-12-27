using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Windowing;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed class EffectDesignerWindowCoordinator(DesktopApplicationContext context,
    WorkbenchSession? session = null, WorkbenchWindowRegistry? registry = null) : IAsyncDisposable
{
    private EffectDesignerWindow? window;
    private IWindowChrome? chrome;
    private Task<bool>? closing;
    private bool disposed;
    private bool allowClose;

    internal async Task OpenAsync(Window owner, string? source = null, string? name = null)
    {
        if (disposed || closing is { IsCompleted: false })
        {
            return;
        }
        if (window is { } current)
        {
            if (source is null)
            {
                if (current.WindowState == WindowState.Minimized)
                {
                    current.WindowState = WindowState.Normal;
                }
                current.Activate();
                return;
            }
            if (!await CloseAsync() || disposed || !owner.IsVisible || session?.IsClosing == true)
            {
                return;
            }
        }

        var next = new EffectDesignerWindow(context, session, source, name);
        window = next;
        next.Closing += OnClosing;
        next.Closed += OnClosed;
        try
        {
            WindowWorkbenchDialogService.AttachColorPicker(next, context.ColorPalette,
                registry is null ? null : registry.RegisterAuxiliary);
            if (registry is null)
            {
                chrome = WindowChrome.Attach(next, next.TitleBar);
            }
            else
            {
                registry.Register(next, () => Localization.Get("Settings.OPEN_EFFECT_DESIGNER"), next.TitleBar,
                    WorkbenchWindowRole.EFFECT_DESIGNER);
            }
            next.Show(owner);
        }
        catch
        {
            CloseImmediately(next);
            await next.DisposalCompletion;
            throw;
        }
    }

    internal Task<bool> CloseAsync()
    {
        if (closing is { IsCompleted: false })
        {
            return closing;
        }
        return window is { } current ? closing = FlushAndCloseAsync(current) : Task.FromResult(true);
    }

    private async Task<bool> FlushAndCloseAsync(EffectDesignerWindow current)
    {
        // Returning from Avalonia's cancellable Closing event must precede the second Close.
        await Task.Yield();
        try
        {
            if (!await current.FlushAsync())
            {
                current.Activate();
                return false;
            }
        }
        catch (Exception error)
        {
            await new WindowWorkbenchDialogService(current).ShowOperationErrorAsync(
                "Settings.OPEN_EFFECT_DESIGNER", error.Message);
            return false;
        }

        CloseImmediately(current);
        await current.DisposalCompletion;
        return window is null;
    }

    private void CloseImmediately(EffectDesignerWindow current)
    {
        allowClose = true;
        try
        {
            current.Close();
        }
        finally
        {
            allowClose = false;
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (allowClose)
        {
            return;
        }
        e.Cancel = true;
        if (e.CloseReason == WindowCloseReason.OwnerWindowClosing && window?.Owner is Window owner)
        {
            _ = CloseWithOwnerAsync(owner);
            return;
        }
        _ = CloseAsync();
    }

    private async Task CloseWithOwnerAsync(Window owner)
    {
        if (await CloseAsync() && owner.IsVisible)
        {
            Dispatcher.UIThread.Post(owner.Close);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (sender is EffectDesignerWindow current)
        {
            current.Closing -= OnClosing;
            current.Closed -= OnClosed;
        }
        chrome?.Dispose();
        chrome = null;
        window = null;
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        if (!await CloseAsync() && window is { } current)
        {
            CloseImmediately(current);
            await current.DisposalCompletion;
        }
    }
}

using System.Diagnostics;
using Avalonia.Threading;

namespace AegiNext.Desktop.Startup;

internal sealed class EffectLibraryRevisionMonitor : IDisposable
{
    private readonly DesktopApplicationContext context;
    private readonly FileSystemWatcher? watcher;
    private int pending;
    private bool disposed;
    private bool refreshing;

    internal EffectLibraryRevisionMonitor(DesktopApplicationContext context)
    {
        this.context = context;
        var manifest = context.EffectLibrary.ManifestPath;
        var directory = Path.GetDirectoryName(manifest)!;
        if (!Directory.Exists(directory))
        {
            directory = Path.GetDirectoryName(directory)!;
        }
        try
        {
            watcher = new(directory, Path.GetFileName(manifest))
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };
            watcher.Created += OnManifestChanged;
            watcher.Changed += OnManifestChanged;
            watcher.Renamed += OnManifestChanged;
            watcher.Error += OnWatcherError;
            watcher.EnableRaisingEvents = true;
            ScheduleRefresh();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose();
            Trace.TraceWarning($"Unable to watch the effect library: {error.Message}");
        }
    }

    public void Dispose()
    {
        Volatile.Write(ref disposed, true);
        watcher?.Dispose();
    }

    private void OnManifestChanged(object sender, FileSystemEventArgs e)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(e.FullPath, context.EffectLibrary.ManifestPath, comparison))
        {
            ScheduleRefresh();
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        if (!Volatile.Read(ref disposed) && Interlocked.Exchange(ref pending, 1) == 0)
        {
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        }
    }

    private async Task RefreshAsync()
    {
        if (refreshing || disposed)
        {
            return;
        }
        refreshing = true;
        try
        {
            while (!disposed && Interlocked.Exchange(ref pending, 0) != 0)
            {
                await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RefreshAsync(), reportError: false);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Trace.TraceWarning($"Unable to refresh the effect library: {error.Message}");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            refreshing = false;
            if (!disposed && Volatile.Read(ref pending) != 0)
            {
                Dispatcher.UIThread.Post(() => _ = RefreshAsync());
            }
        }
    }
}

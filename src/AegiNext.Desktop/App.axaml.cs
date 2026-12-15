using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Windowing;
using AegiNext.Desktop.Diagnostics;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Transfer;
using System.Runtime.Versioning;

namespace AegiNext.Desktop;

/// <summary>
/// Assemble desktop applications and manage the lifecycle of the main window.
/// </summary>
public class App : Avalonia.Application
{
    /// <inheritdoc />
    public override void Initialize()
    {
        if (!Localization.IsInitialized)
        {
            Localization.Initialize(Path.Combine(AppContext.BaseDirectory, "i18n"));
        }
        AvaloniaXamlLoader.Load(this);
        Resources.MergedDictionaries.Add(new FrameworkMenuResources());
        WorkbenchThemeColors.Apply(this, WorkbenchPreferences.DEFAULT_ACCENT_COLOR, InterfacePalette.Light, InterfacePalette.Dark);
        if (OperatingSystem.IsMacOS())
        {
            MacOsWindowColorSpace.Install();
            if (NativeMenu.GetMenu(this) is null)
            {
                NativeMenu.SetMenu(this, new NativeMenu());
            }
        }
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var workspaceOptions = WorkspaceProbeOptions.Parse(desktop.Args ?? []);
            var chromeOptions = WindowChromeProbeOptions.Parse(desktop.Args ?? []);
            var probeOptions = HdrProbeOptions.Parse(desktop.Args ?? []);
            if (workspaceOptions.Enabled)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var probe = new WorkspaceProbe(workspaceOptions, desktop);
                desktop.MainWindow = probe.MainWindow;
            }
            else if (chromeOptions.Enabled)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var probe = new WindowChromeProbe(chromeOptions, desktop);
                desktop.MainWindow = probe.MainWindow;
            }
            else if (probeOptions.Enabled)
            {
                if (!OperatingSystem.IsMacOS())
                {
                    throw new PlatformNotSupportedException("The current HDR diagnostic interface only supports macOS.");
                }

                ConfigureHdrProbe(desktop, probeOptions);
            }
            else
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _ = StartDesktopAsync(desktop);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartDesktopAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        DesktopApplicationContext? context = null;
        DesktopStartupCoordinator? startup = null;
        try
        {
            context = new();
            startup = new(desktop, context);
            var request = ProjectWindowStartRequest.Parse(desktop.Args ?? []);
            startup.Start(request);
            await startup.StartupCompletion;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError(error.ToString());
            try
            {
                if (startup is not null)
                {
                    await startup.DisposeAsync();
                }
                else if (context is not null)
                {
                    await context.DisposeAsync();
                }
            }
            catch (Exception cleanupError)
            {
                System.Diagnostics.Trace.TraceError(cleanupError.ToString());
            }
            desktop.Shutdown(1);
        }
    }

    [SupportedOSPlatform("macos")]
    private static void ConfigureHdrProbe(IClassicDesktopStyleApplicationLifetime desktop, HdrProbeOptions options)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var probe = new HdrProbeWindow(options);
        probe.Closed += (_, _) => desktop.Shutdown(probe.ExitCode);
        desktop.MainWindow = probe;
    }
}

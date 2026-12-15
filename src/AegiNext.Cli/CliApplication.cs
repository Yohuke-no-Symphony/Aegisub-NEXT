using System.Globalization;
using System.Reflection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>Console command composition and unified error output.</summary>
public sealed class CliApplication
{
    private readonly CommandApp application;
    private readonly CliTypeRegistrar registrar = new();
    private readonly CliWizardCatalog catalog = new();

    /// <summary>Create a host that can be independently tested, and register the subtitle conversion commands.</summary>
    public CliApplication(CliRuntime runtime, ISubtitleConversionService? conversion = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        application = new(registrar);
        RegisterInstance(runtime);
        RegisterInstance(catalog);
        RegisterInstance(runtime.Console);
        var runner = new ConvertRunner(runtime, conversion ?? new SubtitleConversionService());
        RegisterInstance(runner);
        application.SetDefaultCommand<RootCommand>();
        application.Configure(configuration =>
        {
            configuration.SetApplicationName("aegnc");
            configuration.SetApplicationVersion(typeof(CliApplication).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.1.0");
            configuration.Settings.Console = runtime.Console;
            configuration.Settings.Culture = CultureInfo.InvariantCulture;
            configuration.Settings.StrictParsing = true;
            configuration.Settings.CancellationExitCode = 130;
            configuration.SetExceptionHandler((error, _) =>
            {
                runtime.Console.WriteLine(error is OperationCanceledException ? "Operation canceled." : $"Error: {error.Message}");
                return error switch
                {
                    OperationCanceledException => 130,
                    CliUsageException or CommandParseException => 2,
                    _ => 1
                };
            });
        });
        RegisterCommand<ConvertCommand>("convert", "Convert ASS, SRT, LRC, or project subtitles", cancellationToken => runner.RunAsync(new(), cancellationToken));
    }

    /// <summary>Register the dependent instances that will be used for additional commands.</summary>
    public void RegisterInstance<T>(T instance) where T : class
    {
        registrar.RegisterInstance(typeof(T), instance);
    }

    /// <summary>Register both the sub-commands and the root wizard entries simultaneously.</summary>
    public void RegisterCommand<TCommand>(string name, string description, Func<CancellationToken, Task<int>> wizard) where TCommand : class, ICommand
    {
        application.Configure(configuration => configuration.AddCommand<TCommand>(name).WithDescription(description));
        catalog.Add(new(name, description, wizard));
    }

    /// <summary>Run the command using the fixed English language setting. When the operation is completed, restore the language setting to the original state.</summary>
    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            return await application.RunAsync(args, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}

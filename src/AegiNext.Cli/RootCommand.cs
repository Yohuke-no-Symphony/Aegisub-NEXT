using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>When no parameters are provided, the user is asked to select and enter a command.</summary>
public sealed class RootCommand(CliRuntime runtime, CliWizardCatalog catalog) : AsyncCommand<RootSettings>
{
    /// <summary>Executes the entire wizard for the selected subcommands.</summary>
    public override async Task<int> ExecuteAsync(CommandContext context, RootSettings settings, CancellationToken cancellationToken)
    {
        runtime.RequireInteractive(settings.NonInteractive);
        var labels = catalog.Entries.Select(entry => $"{entry.Name} — {entry.Description}").ToArray();
        var selected = await runtime.SelectAsync("Select an operation:", labels, cancellationToken).ConfigureAwait(false);
        var entry = catalog.Entries[Array.IndexOf(labels, selected)];
        return await entry.Run(cancellationToken).ConfigureAwait(false);
    }
}

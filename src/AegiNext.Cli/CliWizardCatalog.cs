namespace AegiNext.Cli;

/// <summary>The Unified Registration Wizard prevents the root command from recursively calling the parameter parser.</summary>
public sealed class CliWizardCatalog
{
    private readonly List<CliWizardEntry> entries = [];

    public IReadOnlyList<CliWizardEntry> Entries => entries;

    /// <summary>Add a root wizard option.</summary>
    public void Add(CliWizardEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entries.Add(entry);
    }
}

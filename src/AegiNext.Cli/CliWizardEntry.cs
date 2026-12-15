namespace AegiNext.Cli;

/// <summary>It's a command that can be executed within the root wizard.</summary>
public sealed record CliWizardEntry(string Name, string Description, Func<CancellationToken, Task<int>> Run);

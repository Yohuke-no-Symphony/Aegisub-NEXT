using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>Subtitle conversion sub-command.</summary>
public sealed class ConvertCommand(ConvertRunner runner) : AsyncCommand<ConvertSettings>
{
    /// <summary>Execute commands through a shared conversion process.</summary>
    public override Task<int> ExecuteAsync(CommandContext context, ConvertSettings settings, CancellationToken cancellationToken)
    {
        return runner.RunAsync(settings, cancellationToken);
    }
}

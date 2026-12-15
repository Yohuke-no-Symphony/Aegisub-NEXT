using System.ComponentModel;
using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>The interactive switch for the Root Command Wizard.</summary>
public sealed class RootSettings : CommandSettings
{
    [CommandOption("--non-interactive")]
    [Description("Disable interactive prompts. Specify a command and all required options.")]
    public bool NonInteractive { get; set; }
}

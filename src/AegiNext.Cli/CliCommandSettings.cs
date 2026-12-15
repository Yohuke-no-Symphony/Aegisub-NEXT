using System.ComponentModel;
using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>Input/output and interaction switches shared by all file-related commands.</summary>
public abstract class CliCommandSettings : CommandSettings
{
    [CommandOption("-i|--input <PATH>")]
    [Description("Input file path.")]
    public string? Input { get; set; }

    [CommandOption("-o|--output <PATH>")]
    [Description("Output file or directory; defaults to the command output location.")]
    public string? Output { get; set; }

    [CommandOption("--non-interactive")]
    [Description("Disable interactive prompts; fail if required options are missing.")]
    public bool NonInteractive { get; set; }
}

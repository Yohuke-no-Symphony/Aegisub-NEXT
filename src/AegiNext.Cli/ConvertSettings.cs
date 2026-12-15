using System.ComponentModel;
using Spectre.Console.Cli;

namespace AegiNext.Cli;

/// <summary>ASS, SRT and project subtitle conversion parameters.</summary>
public sealed class ConvertSettings : CliCommandSettings
{
    [CommandOption("--target <FORMAT>")]
    [Description("Target subtitle format: ass, srt, lrc, or elrc (Enhanced LRC with word timing).")]
    public string? Target { get; set; }

    [CommandOption("--accept-loss")]
    [Description("Accept conversion diagnostics and write output; diagnostics are still displayed.")]
    public bool AcceptLoss { get; set; }
}

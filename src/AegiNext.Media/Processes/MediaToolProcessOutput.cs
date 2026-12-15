namespace AegiNext.Media.Processes;

/// <summary>The media tools are in a state of exit mode, with standard output and diagnostics being limited by capacity.</summary>
public sealed record MediaToolProcessOutput(int ExitCode, string StandardOutput, string StandardError);

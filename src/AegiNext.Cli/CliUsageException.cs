namespace AegiNext.Cli;

/// <summary>It indicates that the user can resolve configuration errors by adjusting command parameters.</summary>
public sealed class CliUsageException(string message) : Exception(message);

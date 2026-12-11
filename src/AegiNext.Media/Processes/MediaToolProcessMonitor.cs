namespace AegiNext.Media.Processes;

/// <summary>Observes media tool output as it arrives and limits the wait for actual progress.</summary>
/// <param name="InactivityTimeout">The maximum wait between progress reports.</param>
/// <param name="OnStandardOutputLine">A standard output observer that returns true for new progress.</param>
/// <param name="OnStandardErrorLine">A standard error observer that returns true for new progress.</param>
public sealed record MediaToolProcessMonitor(TimeSpan InactivityTimeout, Func<string, bool>? OnStandardOutputLine = null,
    Func<string, bool>? OnStandardErrorLine = null);

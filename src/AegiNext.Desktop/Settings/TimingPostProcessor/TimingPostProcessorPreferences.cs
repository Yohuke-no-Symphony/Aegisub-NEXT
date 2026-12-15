using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Settings.TimingPostProcessor;

/// <summary>Persists the parameters that were last edited. Style associations are stored independently in a style library.</summary>
public sealed record TimingPostProcessorPreferences
{
    public TimingPostProcessorOptions Options { get; init; } = new();

    /// <summary>Verify the complete parameter snapshot.</summary>
    public void Validate()
    {
        try
        {
            ArgumentNullException.ThrowIfNull(Options);
            Options.Validate();
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Timing post-processor preferences are invalid.", error);
        }
    }
}

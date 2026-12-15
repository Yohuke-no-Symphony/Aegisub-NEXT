namespace AegiNext.Media.Analysis;

/// <summary>Compose immutable analysis parameters with updatable execution parameters for an audio analysis session.</summary>
public sealed record AudioAnalysisOptions
{
    public AudioAnalysisRecipe Recipe { get; init; } = new();
    public AudioAnalysisExecutionOptions Execution { get; init; } = new();

    /// <summary>Verify the analysis formula and execution settings.</summary>
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Execution);
        Recipe.Validate();
        Execution.Validate();
    }
}

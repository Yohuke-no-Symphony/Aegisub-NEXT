using AegiNext.Media.Analysis;

namespace AegiNext.Desktop.Settings.AudioAnalysis;

/// <summary>Save personal audio analysis, execute budgets, and display preferences.</summary>
public sealed record AudioAnalysisPreferences
{
    public bool AdvancedMode { get; init; }
    public bool ShowAudioOnSeparateTracks { get; init; }
    public AudioAnalysisExecutionOptions Execution { get; init; } = new();
    public AudioAnalysisRecipe Recipe { get; init; } = new();
    public AudioAnalysisDisplayOptions Display { get; init; } = new();

    /// <summary>Verified persistent preferences. Thread settings for migrated threads will not be rejected based on the current number of cores in the machine.</summary>
    public void Validate()
    {
        if (Execution is null || Recipe is null || Display is null)
        {
            throw new InvalidDataException("The audio analysis preferences lack necessary parameters.");
        }
        Execution.Validate();
        Recipe.Validate();
        Display.Validate();
    }
}

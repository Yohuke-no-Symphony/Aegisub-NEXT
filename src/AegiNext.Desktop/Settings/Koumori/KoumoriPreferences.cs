using System.Text.Json.Serialization;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Settings.Koumori;

/// <summary>The activation, positioning, and preference settings for the local subtitle timing model.</summary>
public sealed record KoumoriPreferences
{
    public bool Enabled { get; init; }
    public bool SnapEnabled { get; init; }
    public int MaximumSnapMilliseconds { get; init; } = 250;
    public KoumoriModelSource ModelSource { get; init; } = KoumoriModelSource.BUNDLED;
    public string ModelDirectory { get; init; } = string.Empty;

    /// <summary>Select the model directory based on the source. The built-in mode does not read manually specified paths.</summary>
    [JsonIgnore]
    public string ResolvedModelDirectory => ModelSource == KoumoriModelSource.BUNDLED
        ? KoumoriAnalyzer.DefaultModelDirectory : ModelDirectory;

    /// <summary>Verifying the persistent parameters is necessary; ensure that the model content is correctly loaded during actual execution.</summary>
    public void Validate()
    {
        if (MaximumSnapMilliseconds is < 1 or > 1000 || ModelDirectory is null || !Enum.IsDefined(ModelSource))
        {
            throw new InvalidDataException("Invalid automatic timing preferences.");
        }
    }
}

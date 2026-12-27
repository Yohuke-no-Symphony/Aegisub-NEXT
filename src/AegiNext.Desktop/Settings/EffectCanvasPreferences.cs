namespace AegiNext.Desktop.Settings;

/// <summary>Theme-independent appearance of the visual effect designer's editing canvas.</summary>
public sealed record EffectCanvasPreferences
{
    public string BackgroundColor { get; init; } = "#141820";
    public string GridColor { get; init; } = "#222835";
    public bool ShowGrid { get; init; } = true;
    public int GridSpacing { get; init; } = 24;

    public void Validate()
    {
        if (!InterfacePalette.IsValidColor(BackgroundColor) || !InterfacePalette.IsValidColor(GridColor) || GridSpacing < 1)
        {
            throw new InvalidDataException("The effect canvas requires opaque RGB colors and positive grid spacing.");
        }
    }
}

using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Settings;

/// <summary>Personal audio chart coloring: In HEX, the order of using sRGB and RGBA suffixes is adopted.</summary>
public sealed record AudioGraphPalette
{
    public bool UseClassicSpectrum { get; init; } = true;
    public bool AdaptToTheme { get; init; } = true;
    public string Low { get; init; } = "#121C16";
    public string Mid { get; init; } = "#2F53AC";
    public string High { get; init; } = "#FFF816";
    public string Waveform { get; init; } = "#79D5DB25";

    /// <summary>Verify the opaque language spectrum colors and the waveform colors with transparency, and reject any damage preferences.</summary>
    public void Validate()
    {
        foreach (var text in new[] { Low, Mid, High })
        {
            if (text is null || !ColorHexCodec.TryParse(text, 1, true, out var color) || color.Alpha != 1)
            {
                throw new InvalidDataException("Spectrogram colors must be valid opaque HEX colors.");
            }
        }

        if (Waveform is null || !ColorHexCodec.TryParse(Waveform, 1, true, out _))
        {
            throw new InvalidDataException("The waveform color must be a valid HEX color.");
        }
    }
}

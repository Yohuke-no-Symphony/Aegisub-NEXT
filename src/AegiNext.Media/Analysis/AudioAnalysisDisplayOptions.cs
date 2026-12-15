namespace AegiNext.Media.Analysis;

/// <summary>The waveform gain and spectrogram display are updated in real time, without affecting the analysis cache.</summary>
public sealed record AudioAnalysisDisplayOptions
{
    public double WaveformGain { get; init; } = 1;
    public double SpectrumBrightness { get; init; } = 1;
    public double SpectrumContrast { get; init; } = 1;

    /// <summary>The verification process is limited, and only a few supported display coefficients can be verified.</summary>
    public void Validate()
    {
        if (!double.IsFinite(WaveformGain) || WaveformGain is < 0.25 or > 8 ||
            !double.IsFinite(SpectrumBrightness) || SpectrumBrightness is < 0.25 or > 4 ||
            !double.IsFinite(SpectrumContrast) || SpectrumContrast is < 0.25 or > 4)
        {
            throw new InvalidDataException("The audio analysis parameters are invalid.");
        }
    }
}

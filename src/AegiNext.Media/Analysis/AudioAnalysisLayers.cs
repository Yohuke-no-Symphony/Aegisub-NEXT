namespace AegiNext.Media.Analysis;

/// <summary>Only the analysis layer related to the requested data is included; the hidden layers are not counted at all, and no null values are used as substitutes.</summary>
public sealed record AudioAnalysisLayers(WaveformData? Waveform, SpectrogramData? Spectrogram);

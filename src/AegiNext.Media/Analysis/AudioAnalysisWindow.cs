namespace AegiNext.Media.Analysis;

/// <summary>Independent local waveform and spectrum snapshots. Cache eviction or analysis during session closure will not affect the delivered data.</summary>
public sealed record AudioAnalysisWindow(WaveformData Waveform, SpectrogramData? Spectrogram);

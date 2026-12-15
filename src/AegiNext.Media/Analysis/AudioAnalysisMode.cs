namespace AegiNext.Media.Analysis;

/// <summary>It differentiates between analysis of complete samples and approximate thumbnail analyses that can be reused across different scaling ratios.</summary>
public enum AudioAnalysisMode
{
    /// <summary>Read the waveform samples within the current range in full, with the spectrum analyzed based on the current time.</summary>
    EXACT,

    /// <summary>Sparse sampling with short windows allows for resampling of existing thumbnails. The results are not used for determining precise peak values.</summary>
    PREVIEW
}

namespace AegiNext.Export;

/// <summary>Copy the independent track as it is, or convert it to the desired encoding format.</summary>
public enum AudioFileFormat
{
    Copy,
    /// <summary>24-bit integers PCM WAV. Maintain the original sampling rate and channels.</summary>
    Wav,
    /// <summary>Integer FLAC, maintaining the original sampling rate and channels.</summary>
    Flac,
    Mp3,
    Aac,
    Opus
}

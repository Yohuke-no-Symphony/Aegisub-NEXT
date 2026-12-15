namespace AegiNext.Export;

/// <summary>Video encoding method: If the hardware mode is unavailable, a clear failure will be reported; no software encoding will be used as a workaround.</summary>
public enum VideoEncodingMode
{
    SOFTWARE,
    HARDWARE
}

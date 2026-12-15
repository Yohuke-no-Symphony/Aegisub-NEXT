namespace AegiNext.Export;

/// <summary>Video quality or bitrate control method; the automatic mode is used to be compatible with existing rendered video exports.</summary>
public enum VideoRateControlMode
{
    /// <summary>The software code uses CRF, while the hardware code uses VBR.</summary>
    AUTOMATIC = 0,

    /// <summary>Rendered video export is used for quality-based rendering, and this method is only applicable to software-based encoding.</summary>
    CRF = 1,

    /// <summary>Use a variable target bitrate.</summary>
    VBR = 2,

    /// <summary>Use a constant target bitrate.</summary>
    CBR = 3,

    /// <summary>VP8 The software encoding maintains quality under the constraints of target bitrate.</summary>
    CQ = 4
}

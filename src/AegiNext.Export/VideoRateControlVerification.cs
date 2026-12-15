namespace AegiNext.Export;

/// <summary>The evidence provided by the actual code-controlled acknowledgments helps to avoid misusing configuration settings and initialization procedures as means to simulate read operations.</summary>
public enum VideoRateControlVerification
{
    /// <summary>The parameters have been successfully matched with the encoder, and the encoder initialization was successful.</summary>
    ConfiguredAndInitialized = 1,

    /// <summary>Valid parameters are confirmed through encoded sessions or driver queries.</summary>
    RuntimeQueried = 2
}

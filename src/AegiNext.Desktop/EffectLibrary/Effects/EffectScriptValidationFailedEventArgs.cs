namespace AegiNext.Desktop.EffectLibrary.Effects;

/// <summary>Bring along the original exceptions identified during the script validation process, so that the host can maintain a complete record of the diagnosis.</summary>
public sealed class EffectScriptValidationFailedEventArgs(Exception error) : EventArgs
{
    public Exception Error { get; } = error;
}

namespace AegiNext.Application.EffectDesigns;

/// <summary>The preset was written, but its design-side receipt still needs reconciliation.</summary>
public sealed class EffectDesignReceiptException(Exception innerException)
    : IOException("The preset was committed. Reconcile its pending publication before publishing again.", innerException)
{
}

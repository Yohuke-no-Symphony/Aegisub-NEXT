namespace AegiNext.Inference;

/// <summary>Indicates that a compute backend is unavailable or failed to execute the required stage.</summary>
public sealed class InferenceBackendException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
}

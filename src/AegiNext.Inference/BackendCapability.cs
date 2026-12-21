namespace AegiNext.Inference;

/// <summary>Local availability of a backend for one engine and model.</summary>
public sealed record BackendCapability(InferenceBackend Backend, bool IsAvailable, string? Reason = null, bool CanInstall = false);

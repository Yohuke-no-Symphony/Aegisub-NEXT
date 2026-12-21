namespace AegiNext.Inference;

/// <summary>Execution evidence for one stage. A provider name alone is insufficient to verify a device.</summary>
public sealed record StageExecution(string Stage, InferenceBackend Backend, string Provider, bool Verified)
{
    /// <summary>Rejects a bypassed or unverifiable core stage before results can be published.</summary>
    public void Require(InferenceBackend requested)
    {
        if (!Verified || Backend != requested || string.IsNullOrWhiteSpace(Provider))
        {
            throw new InferenceBackendException($"Could not verify {requested} execution of {Stage} ({Provider}).");
        }
    }
}

namespace AegiNext.Inference;

/// <summary>Identifies a compute target. Core ML may distribute work across Apple compute units.</summary>
public enum InferenceBackend
{
    Cpu,
    Gpu,
    Npu,
    CoreML
}

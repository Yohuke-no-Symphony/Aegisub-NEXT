namespace AegiNext.Media;

/// <summary>
/// GPU Results of verification for uploading loopback and off-screen color conversion; these results do not represent measurements of actual swap chain images or panel brightness.
/// </summary>
public sealed record HdrVerificationResult
{
    internal HdrVerificationResult(NativeHdrVerification result)
    {
        PipelineOk = result.pipelineOk != 0;
        UploadMaxError = result.uploadMaxError;
        PrimariesMaxError = result.primariesMaxError;
        ReferenceWhiteMaxError = result.referenceWhiteMaxError;
        HdrMaxComponent = result.hdrMaxComponent;
    }

    public bool PipelineOk { get; }
    public float UploadMaxError { get; }
    public float PrimariesMaxError { get; }
    public float ReferenceWhiteMaxError { get; }
    public float HdrMaxComponent { get; }
}

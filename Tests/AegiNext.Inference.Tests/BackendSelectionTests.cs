namespace AegiNext.Inference.Tests;

public sealed class BackendSelectionTests
{
    [Theory]
    [InlineData(true, InferenceBackend.CoreML)]
    [InlineData(false, InferenceBackend.Npu)]
    public void DefaultsFollowPlatformOrderEvenIfEnumerationIsReversed(bool apple, InferenceBackend expected)
    {
        BackendCapability[] devices =
        [
            new(InferenceBackend.Cpu, true),
            new(InferenceBackend.Gpu, true),
            new(InferenceBackend.CoreML, true),
            new(InferenceBackend.Npu, true)
        ];

        Assert.Equal(expected, InferenceBackendSelector.Select(null, devices, apple));
        Assert.Equal(InferenceBackend.Gpu, InferenceBackendSelector.Select(null, devices[..2], apple));
        Assert.Equal(InferenceBackend.Cpu, InferenceBackendSelector.Select(null, devices[..1], apple));
        Assert.Equal(InferenceBackend.Cpu, InferenceBackendSelector.Select(InferenceBackend.Cpu, devices, apple));
    }

    [Fact]
    public void InstallableDoesNotMeanAvailable()
    {
        BackendCapability[] devices =
        [
            new(InferenceBackend.Cpu, true),
            new(InferenceBackend.Npu, false, "encoder missing", true)
        ];
        Assert.Equal(InferenceBackend.Cpu, InferenceBackendSelector.Select(null, devices, false));
        Assert.Contains("encoder missing", Assert.Throws<InferenceBackendException>(() =>
            InferenceBackendSelector.Select(InferenceBackend.Npu, devices, false)).Message);
        Assert.Throws<InferenceBackendException>(() =>
            InferenceBackendSelector.Select(InferenceBackend.Gpu, devices, false));
    }

    [Fact]
    public void OppositePlatformAcceleratorsAreNeverSelected()
    {
        Assert.Throws<InferenceBackendException>(() =>
            InferenceBackendSelector.Select(InferenceBackend.CoreML, [new(InferenceBackend.CoreML, true)], false));
        Assert.Throws<InferenceBackendException>(() =>
            InferenceBackendSelector.Select(InferenceBackend.Npu, [new(InferenceBackend.Npu, true)], true));
    }

    [Fact]
    public void ProbeCannotAttributeActivityWithoutAnAdapter()
    {
        using var probe = NpuExecutionProbe.Start();
        if (!InferenceHardware.HasNpu)
        {
            Assert.False(probe.Verified);
        }
        Assert.Equal(InferenceHardware.HasIntelNpu || InferenceHardware.HasAmdNpu, InferenceHardware.HasNpu);
        _ = InferenceHardware.HasGpu;
    }
}

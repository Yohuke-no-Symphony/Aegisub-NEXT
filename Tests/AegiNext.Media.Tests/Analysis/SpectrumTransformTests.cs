using AegiNext.Media.Analysis;

namespace AegiNext.Media.Tests.Analysis;

public sealed class SpectrumTransformTests
{
    [Fact]
    public void RawPowerPreservesAnAlreadyWindowedSignalWithoutChangingSpectrumDisplayScaling()
    {
        var transform = new SpectrumTransform(8, AudioSpectrumWindow.HAMMING);
        float[] impulse = [1, 0, 0, 0, 0, 0, 0, 0];
        var spectrum = new double[5];
        transform.PowerUnwindowed(impulse, spectrum);
        Assert.All(spectrum, power => Assert.Equal(1d, power, 12));
        transform.Power(impulse, spectrum);
        Assert.All(spectrum, power => Assert.Equal(0.08 * 0.08 / 64, power, 12));
    }
}

using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Media.Decoding;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Rendering;

internal sealed class EffectDesignerPreviewVideo(string path, int stream, CancellationToken cancellationToken) : IDisposable
{
    private readonly VideoFrameNavigator navigator = VideoFrameNavigator.Open(path, stream, cancellationToken);
    private SdrVideoConverter? converter;
    private (int Width, int Height) output;

    internal SdrVideoFrame Read(MediaTime time, (int Width, int Height) size, CancellationToken token)
    {
        using var frame = navigator.SeekFrame(time, token)
            ?? throw new InvalidDataException(Localization.Get("EffectDesigner.PreviewNoFrames"));
        if (converter is null || output != size)
        {
            converter?.Dispose();
            converter = new(new(size.Width, size.Height));
            output = size;
        }
        return converter.Convert(frame.Frame, token);
    }

    public void Dispose()
    {
        converter?.Dispose();
        navigator.Dispose();
    }
}

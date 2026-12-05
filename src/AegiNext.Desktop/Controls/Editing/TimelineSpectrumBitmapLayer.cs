using AegiNext.Media.Analysis;
using Avalonia.Media.Imaging;

namespace AegiNext.Desktop.Controls;

internal sealed class TimelineSpectrumBitmapLayer : IDisposable
{
    private (SpectrogramData Data, uint[] Colors, WriteableBitmap Bitmap)? displayed;
    private (SpectrogramData Data, uint[] Colors, WriteableBitmap Bitmap)? prepared;

    internal SpectrogramData? Source { get; private set; }
    internal SpectrogramData? DisplayedSource => displayed?.Data;
    internal WriteableBitmap? Bitmap => displayed?.Bitmap;
    internal long BuildCount { get; private set; }

    internal void SetSource(SpectrogramData? source)
    {
        Source = source;
        if (source is null)
        {
            Dispose();
        }
    }

    internal bool HasOldColors(uint[] colors) => displayed is { } image && !ReferenceEquals(image.Colors, colors);

    internal bool NeedsBitmap(uint[] colors)
    {
        if (prepared is { } next && (!ReferenceEquals(Source, next.Data) || !ReferenceEquals(colors, next.Colors)))
        {
            next.Bitmap.Dispose();
            prepared = null;
        }
        return Source is not null && prepared is null && (displayed is not { } current ||
            !ReferenceEquals(current.Data, Source) || !ReferenceEquals(current.Colors, colors));
    }

    internal void Prepare(SpectrogramData data, uint[] colors, WriteableBitmap bitmap)
    {
        prepared = (data, colors, bitmap);
    }

    internal bool Publish()
    {
        if (prepared is not { } next)
        {
            return false;
        }
        displayed?.Bitmap.Dispose();
        displayed = next;
        prepared = null;
        BuildCount++;
        return true;
    }

    public void Dispose()
    {
        prepared?.Bitmap.Dispose();
        prepared = null;
        displayed?.Bitmap.Dispose();
        displayed = null;
    }
}

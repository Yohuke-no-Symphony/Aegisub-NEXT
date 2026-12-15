using AegiNext.Core.Timing;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Rendering;

internal interface IEffectPresetPreviewRenderer : IDisposable
{
    /// <summary>Render isolated samples on threads with renderers; the results only contain immutable pixels.</summary>
    SdrVideoFrame Render(EffectPresetPreviewRequest request, MediaTime position, CancellationToken cancellationToken);
}

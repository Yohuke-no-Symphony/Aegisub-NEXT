using AegiNext.Core.Timing;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Rendering;

internal interface IEffectScriptPreviewRenderer : IDisposable
{
    /// <summary>Creating a sample where thread rendering freezes; returning immutable pixels that are independent of the native surface.</summary>
    SdrVideoFrame Render(EffectScriptPreviewRequest request, MediaTime position, CancellationToken cancellationToken);
}

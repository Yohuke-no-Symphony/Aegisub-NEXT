using AegiNext.Rendering.Fonts;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Rendering;

internal sealed record EffectScriptPreviewRequest
{
    /// <summary>Freeze the sample, display ratio, and borrowed font directory, and verify the pixel budget before scheduling.</summary>
    public EffectScriptPreviewRequest(Guid draftId, long revision, EffectScriptPreviewInput input,
        double renderScaling = 1, SystemFontCatalog? fontCatalog = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(draftId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(input);
        input.Validate();
        if (!double.IsFinite(renderScaling) || renderScaling <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(renderScaling));
        }
        DraftId = draftId;
        Revision = revision;
        Input = input;
        FrameTimeBase = input.ProjectTarget?.Document.FrameRate is { } rate
            ? new(rate.Denominator, rate.Numerator) : new(1, input.Options.FramesPerSecond);
        FrameDuration = new(FrameTimeBase.Numerator, FrameTimeBase.Denominator);
        RenderScaling = renderScaling;
        FontCatalog = fontCatalog;
        _ = GetOutputSize();
    }

    internal MediaTimeBase FrameTimeBase { get; }
    internal MediaTime FrameDuration { get; }
    public Guid DraftId { get; }
    public long Revision { get; }
    public EffectScriptPreviewInput Input { get; }
    public double RenderScaling { get; }
    public SystemFontCatalog? FontCatalog { get; }

    internal (int Width, int Height) GetOutputSize()
    {
        return EffectPresetPreviewCacheKey.GetOutputSize(Input.Options with
        {
            CanvasWidth = Input.OutputWidth, CanvasHeight = Input.OutputHeight
        }, RenderScaling);
    }
}

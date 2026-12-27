using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Rendering.Projects;
using System.Collections.Immutable;

namespace AegiNext.Desktop.Rendering;

internal sealed record EffectPresetPreviewScene(ProjectDocument Document, IProjectAssetResolver Assets)
{
    internal static EffectPresetPreviewScene Create(EffectPresetPreviewOptions options, string source,
        CancellationToken cancellationToken)
    {
        return Create(options, source, null, cancellationToken);
    }

    internal static EffectPresetPreviewScene Create(EffectPresetPreviewOptions options, string source,
        SubtitleStylePreset? stylePreset, CancellationToken cancellationToken,
        ImmutableDictionary<string, EffectScriptParameterValue>? parameters = null, bool? generateKaraoke = null)
    {
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        var script = EffectScriptParser.Parse(source);
        var pathFrame = script.Segments.Concat(script.Scopes.SelectMany(scope => scope.Segments))
            .SelectMany(segment => segment.Keyframes).FirstOrDefault(frame => frame.Property == EffectScriptProperty.PATH_PROGRESS);
        if (pathFrame is not null)
        {
            throw new EffectPresetPreviewRequirementException(EffectPresetPreviewRequirement.MOTION_PATH, pathFrame.Line, pathFrame.Column);
        }
        if (stylePreset is not null)
        {
            SubtitleStylePresetValidator.Validate(stylePreset with { Name = "Preview", TimingPostProcessor = null });
        }
        var style = stylePreset?.Style ?? EffectScriptPreviewSceneBuilder.DefaultStyle(options.CanvasWidth, options.CanvasHeight,
            options.FontFamily, options.FontSize, options.Margin);
        var document = EffectScriptPreviewSceneBuilder.Create(script.Id, source, options.Text, options.Duration, style,
            options.CanvasWidth, options.CanvasHeight, options.FramesPerSecond, parameters, cancellationToken, generateKaraoke);
        return new(document, new DirectoryProjectAssetResolver(Path.GetTempPath()));
    }
}

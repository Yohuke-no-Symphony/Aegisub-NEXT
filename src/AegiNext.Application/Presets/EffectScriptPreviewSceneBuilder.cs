using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Presets;

/// <summary>Builds a self-contained subtitle sample for an effect preview.</summary>
public static class EffectScriptPreviewSceneBuilder
{
    /// <summary>Creates the centered sample style at the requested reference dimensions.</summary>
    public static SubtitleStyle DefaultStyle(int width, int height, string fontFamily = "sans-serif", double fontSize = 32, double margin = 16)
    {
        return new()
        {
            FontFamily = fontFamily,
            FontSize = fontSize,
            Alignment = TextAlignment.MIDDLE_CENTER,
            Margins = new(margin, margin, margin),
            Scaling = new() { ReferenceWidth = width, ReferenceHeight = height }
        };
    }

    /// <summary>Applies the draft to a single subtitle using the ordinary effect-instance pipeline.</summary>
    public static ProjectDocument Create(string name, string source, string text, MediaTime duration, SubtitleStyle style,
        int width, int height, int framesPerSecond, ImmutableDictionary<string, EffectScriptParameterValue>? parameters = null,
        CancellationToken cancellationToken = default, bool? generateKaraoke = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var subtitle = new SubtitleLine { Text = text, End = duration, Style = style };
        var layer = new ProjectLayer { Kind = LayerKind.SUBTITLE, SubtitleId = subtitle.Id, End = duration };
        var document = new ProjectDocument
        {
            Width = width,
            Height = height,
            FrameRate = new(framesPerSecond, 1),
            Subtitles = [subtitle],
            Layers = [layer]
        };

        var script = EffectScriptParser.Parse(source);
        var bound = EffectScriptParameterBinder.Bind(script, parameters);
        if (generateKaraoke ?? script.UsesKaraokeUnit(bound))
        {
            document = ProjectEditingOperations.GenerateSubtitleKaraokeClips(document, subtitle.Id);
        }

        return ProjectEditingOperations.AddBoundEffectInstances(document, [layer.Id], name, source, bound, null, cancellationToken);
    }
}

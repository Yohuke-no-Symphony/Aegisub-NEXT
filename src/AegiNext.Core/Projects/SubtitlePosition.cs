namespace AegiNext.Core.Projects;

/// <summary>Use the glyph normalization of anchors, the subtitle normalization of bounding boxes, and the style reference units to position the subtitle; do not stretch the text.</summary>
public sealed record SubtitlePosition : LayerPosition
{
    /// <summary>The subtitle will be positioned centered at the bottom by default; the persistent fields will be placed at the same position as the general layers.</summary>
    public SubtitlePosition()
    {
        Anchor = new(0.5, 1);
        Pivot = new(0.5, 1);
        Offset = new(0, -40);
    }

    /// <summary>Convert the alignment of the nine-grid to editable anchors; the compensation for old-style glyph baselines is provided by actual typography measurements.</summary>
    public static SubtitlePosition FromAlignment(TextAlignment alignment, SubtitleMargins margins)
    {
        var horizontal = (int)alignment % 3;
        var vertical = (int)alignment / 3;
        var anchor = new ScenePoint(horizontal / 2.0, vertical / 2.0);
        return new()
        {
            Anchor = anchor,
            Pivot = anchor,
            Offset = new(horizontal == 0 ? margins.Left : horizontal == 2 ? -margins.Right : (margins.Left - margins.Right) / 2,
                vertical == 0 ? margins.Vertical : vertical == 2 ? -margins.Vertical : 0)
        };
    }
}

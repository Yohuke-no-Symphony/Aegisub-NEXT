using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Settings;

/// <summary>时间刻度线和轨道分隔线的个人配色，使用 sRGB HEX 和可选的 Alpha 后缀。</summary>
public sealed record TimelineGridPalette
{
    public string TimeGridLine { get; init; } = "#78869A10";
    public string TrackSeparator { get; init; } = "#78869A38";

    /// <summary>验证两种线条的 HEX 配色。</summary>
    public void Validate()
    {
        if (TimeGridLine is null || !ColorHexCodec.TryParse(TimeGridLine, 1, true, out _) ||
            TrackSeparator is null || !ColorHexCodec.TryParse(TrackSeparator, 1, true, out _))
        {
            throw new InvalidDataException("时间线网格颜色必须是有效的 HEX 颜色。");
        }
    }
}

using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>为 ASS 字号换算提供排版实际使用的字体度量。</summary>
public interface IAssFontSizeResolver
{
    /// <summary>返回原生 em 大小除以 ASS 字号的比例。无法确定度量时返回 null。</summary>
    double? ResolveScale(SubtitleStyle style);

    /// <summary>报告首选字体能否覆盖这段文字。无法检查时返回 null。</summary>
    bool? HasAllGlyphs(SubtitleStyle style, string text) => null;
}

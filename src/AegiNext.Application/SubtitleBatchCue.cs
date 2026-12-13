using AegiNext.Core.Timing;

namespace AegiNext.Application;

/// <summary>待创建的字幕行及可选工程颜色标记。指定名称和色值时可导入新标记。</summary>
public sealed record SubtitleBatchCue(MediaTime Start, MediaTime End, string Text, Guid? ColorTagId = null,
    string? ColorTagName = null, string? ColorHex = null);

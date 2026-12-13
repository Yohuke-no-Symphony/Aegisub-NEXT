using System.Collections.Immutable;

namespace AegiNext.Application;

/// <summary>重建字幕时无法保留的原字幕身份及对应数据字段。</summary>
public sealed record SubtitleReplacementLoss(Guid SubtitleId, ImmutableArray<string> Fields);

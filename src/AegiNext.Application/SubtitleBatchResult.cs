using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>待提交的完整工程快照、按请求顺序创建的字幕身份和替换损失。</summary>
public sealed record SubtitleBatchResult(ProjectDocument Document, ImmutableArray<Guid> SubtitleIds,
    ImmutableArray<SubtitleReplacementLoss> Losses);

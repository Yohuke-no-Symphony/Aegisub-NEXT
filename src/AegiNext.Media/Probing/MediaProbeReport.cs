using System.Text.Json;
using AegiNext.Core.Media;

namespace AegiNext.Media.Probing;

/// <summary>
/// 本地媒体的流级探测快照；不表示已扫描所有帧或验证了 HDR 成片。
/// </summary>
public sealed record MediaProbeReport(string SourcePath, MediaAssetInfo Asset,
    FfprobeToolIdentity Tool, string Diagnostics)
{
    /// <summary>可选的源媒体元数据快照，包含 FFprobe 报告的原始字段及嵌套值。</summary>
    public JsonElement? SourceMetadata { get; init; }
}

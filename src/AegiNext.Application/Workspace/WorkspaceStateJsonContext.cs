using System.Text.Json.Serialization;

namespace AegiNext.Application.Workspace;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ProjectWorkspaceState))]
[JsonSerializable(typeof(WorkspaceTimelineViewport))]
internal sealed partial class WorkspaceStateJsonContext : JsonSerializerContext;

using System.Text.Json;
using System.Text.Json.Nodes;

namespace AegiNext.Application.Workspace;

/// <summary>Reads and updates a project's entry in the workspace sidecar in its containing folder.</summary>
public sealed class ProjectWorkspaceStateStore
{
    public const string DIRECTORY_NAME = ".aegn";
    public const string FILE_NAME = "config.user.json";
    public const int MAXIMUM_FILE_BYTES = WorkspaceStateFile.MAXIMUM_BYTES;
    private readonly string path;
    private readonly string fileName;
    private readonly Guid projectId;
    private readonly string platform;
    private static readonly WorkspaceStateJsonContext context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 32,
        AllowDuplicateProperties = false,
        Converters = { new MediaTimeJsonConverter() }
    });

    public ProjectWorkspaceStateStore(string projectFilePath, Guid projectId, string platform = "desktop")
        : this(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectFilePath))!, DIRECTORY_NAME, FILE_NAME),
            Path.GetFileName(projectFilePath), projectId, platform)
    {
    }

    public ProjectWorkspaceStateStore(string configPath, string projectFileName, Guid projectId, string platform = "desktop")
    {
        ValidateIdentity(projectFileName, projectId, platform);
        path = Path.GetFullPath(configPath);
        fileName = projectFileName;
        this.projectId = projectId;
        this.platform = platform;
    }

    public event Action<ProjectWorkspaceState>? Changed;

    /// <summary>Reads the matching project entry. A missing entry or a reused filename returns null.</summary>
    public async Task<ProjectWorkspaceState?> ReadAsync(CancellationToken cancellationToken = default) =>
        Read(await WorkspaceStateFile.ReadAsync(path, cancellationToken).ConfigureAwait(false), fileName, projectId, platform);

    /// <summary>Applies a field update while preserving entries for other projects in this folder.</summary>
    public async Task<ProjectWorkspaceState> UpdateAsync(Func<ProjectWorkspaceState, ProjectWorkspaceState> update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ProjectWorkspaceState? result = null;
        var changed = false;
        await WorkspaceStateFile.UpdateAsync(path, bytes =>
        {
            var root = Decode(bytes);
            var current = ReadEntry(root, fileName, projectId, platform);
            result = update(current ?? new()) ?? throw new InvalidOperationException("Missing project workspace state.");
            var next = WriteEntry(root, fileName, projectId, platform, result);
            changed = !bytes.AsSpan().SequenceEqual(next);
            return changed ? next : null;
        }, cancellationToken).ConfigureAwait(false);
        if (changed)
        {
            Changed?.Invoke(result!);
        }

        return result!;
    }

    /// <summary>Decodes an entry for hosts that access project files through a platform document provider.</summary>
    public static ProjectWorkspaceState? Read(ReadOnlySpan<byte> content, string fileName, Guid projectId,
        string platform = "desktop")
    {
        ValidateIdentity(fileName, projectId, platform);
        return ReadEntry(Decode(content), fileName, projectId, platform);
    }

    /// <summary>Encodes an entry from the latest document bytes, preserving siblings and other platforms' viewports.</summary>
    public static byte[] Write(ReadOnlySpan<byte> content, string fileName, Guid projectId,
        ProjectWorkspaceState state, string platform = "desktop")
    {
        ValidateIdentity(fileName, projectId, platform);
        return WriteEntry(Decode(content), fileName, projectId, platform, state);
    }

    /// <summary>Decodes the portable snapshot used by platform bridges.</summary>
    public static ProjectWorkspaceState ParseState(JsonElement element)
    {
        var state = element.Deserialize(context.ProjectWorkspaceState)
            ?? throw new InvalidDataException("Missing project workspace state.");
        state.Validate();
        return state;
    }

    /// <summary>Encodes the portable snapshot used by platform bridges.</summary>
    public static void WriteState(Utf8JsonWriter writer, ProjectWorkspaceState? state) =>
        JsonSerializer.Serialize(writer, state, context.ProjectWorkspaceState);

    /// <summary>Applies the explicitly changed fields of a deferred platform write.</summary>
    public static ProjectWorkspaceState Merge(ProjectWorkspaceState baseline, ProjectWorkspaceState value,
        IEnumerable<string> fields)
    {
        foreach (var field in fields)
        {
            baseline = field switch
            {
                "loopPlayback" => baseline with { LoopPlayback = value.LoopPlayback },
                "followPlayback" => baseline with { FollowPlayback = value.FollowPlayback },
                "position" => baseline with { Position = value.Position },
                "trackId" => baseline with { TrackId = value.TrackId },
                "cueId" => baseline with { CueId = value.CueId },
                "layerId" => baseline with { LayerId = value.LayerId },
                "timeline" => baseline with { Timeline = value.Timeline },
                "collapsedTrackIds" => baseline with
                {
                    Timeline = baseline.Timeline with { CollapsedTrackIds = value.Timeline.CollapsedTrackIds }
                },
                "expandedAnimationClips" => baseline with
                {
                    Timeline = baseline.Timeline with { ExpandedAnimationClips = value.Timeline.ExpandedAnimationClips }
                },
                "viewport" => baseline with { Viewport = value.Viewport },
                "disabledPreviewTrackIds" => baseline with { DisabledPreviewTrackIds = value.DisabledPreviewTrackIds },
                _ => throw new ArgumentException($"Unknown project workspace field: {field}.", nameof(fields))
            };
        }

        return baseline;
    }

    private static JsonObject Decode(ReadOnlySpan<byte> bytes)
    {
        WorkspaceStateFile.ValidateSize(bytes.Length);
        if (bytes.IsEmpty)
        {
            return new() { ["version"] = 1, ["projects"] = new JsonObject() };
        }

        using var document = JsonDocument.Parse(bytes.ToArray(), WorkspaceStateFile.DocumentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1 ||
            !document.RootElement.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Unsupported project workspace state.");
        }

        return JsonNode.Parse(bytes, documentOptions: WorkspaceStateFile.DocumentOptions)!.AsObject();
    }

    private static JsonObject? MatchingEntry(JsonObject root, string fileName, Guid projectId) =>
        root["projects"]![fileName] is JsonObject entry &&
        Guid.TryParse(entry["projectId"]?.ToString(), out var storedId) && storedId == projectId ? entry : null;

    private static ProjectWorkspaceState? ReadEntry(JsonObject root, string fileName, Guid projectId, string platform)
    {
        if (MatchingEntry(root, fileName, projectId) is not { } entry)
        {
            return null;
        }

        var state = entry["state"].Deserialize(context.ProjectWorkspaceState)
            ?? throw new InvalidDataException("Missing project workspace state.");
        var viewports = entry["viewports"];
        if (viewports is not null && viewports is not JsonObject)
        {
            throw new InvalidDataException("Invalid project workspace viewports.");
        }

        var viewport = viewports?[platform];
        if (viewport is not null)
        {
            state = state with { Viewport = viewport.Deserialize(context.WorkspaceTimelineViewport) };
        }

        state.Validate();
        return state;
    }

    private static byte[] WriteEntry(JsonObject root, string fileName, Guid projectId, string platform,
        ProjectWorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        var entry = MatchingEntry(root, fileName, projectId) ?? new JsonObject { ["projectId"] = projectId };
        var encoded = JsonSerializer.SerializeToNode(state, context.ProjectWorkspaceState)!.AsObject();
        encoded.Remove("viewport");
        if (entry["state"] is not JsonObject properties)
        {
            entry["state"] = encoded;
        }
        else
        {
            foreach (var property in encoded)
            {
                properties[property.Key] = property.Value?.DeepClone();
            }
            properties.Remove("viewport");
        }

        if (entry["viewports"] is not JsonObject viewports)
        {
            viewports = new();
            entry["viewports"] = viewports;
        }

        if (state.Viewport is { } viewport)
        {
            viewports[platform] = JsonSerializer.SerializeToNode(viewport, context.WorkspaceTimelineViewport);
        }
        else
        {
            viewports.Remove(platform);
        }

        root["projects"]![fileName] = entry;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new() { Indented = true }))
        {
            root.WriteTo(writer);
        }

        var bytes = buffer.ToArray();
        WorkspaceStateFile.ValidateSize(bytes.Length);
        return bytes;
    }

    private static void ValidateIdentity(string fileName, Guid projectId, string platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        if (fileName is "." or ".." || fileName.Contains('/') || fileName.Contains('\\') ||
            fileName.Any(char.IsControl) || projectId == Guid.Empty)
        {
            throw new ArgumentException("Invalid project workspace identity.");
        }
    }
}

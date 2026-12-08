using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AegiNext.Application.Workspace;

/// <summary>Typed application-wide workspace state backed by an atomic JSON file.</summary>
public sealed class WorkspaceStateStore<T> where T : class, new()
{
    private readonly string path;
    private readonly JsonTypeInfo<T> typeInfo;

    public WorkspaceStateStore(string path, JsonTypeInfo<T>? typeInfo = null)
    {
        this.path = Path.GetFullPath(path);
        this.typeInfo = typeInfo ?? (JsonTypeInfo<T>)new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            AllowDuplicateProperties = false,
            MaxDepth = 32
        }.GetTypeInfo(typeof(T));
    }

    public event Action<T>? Changed;

    /// <summary>Reads the current snapshot, or null if this profile has no state yet.</summary>
    public async Task<T?> ReadAsync(CancellationToken cancellationToken = default) =>
        Decode(await WorkspaceStateFile.ReadAsync(path, cancellationToken).ConfigureAwait(false));

    /// <summary>Applies an update to the latest snapshot and publishes the persisted result.</summary>
    public async Task<T> UpdateAsync(Func<T, T> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        T? result = null;
        var changed = false;
        await WorkspaceStateFile.UpdateAsync(path, bytes =>
        {
            var current = Decode(bytes);
            result = update(current ?? new()) ?? throw new InvalidOperationException("Missing workspace state.");
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new() { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", 1);
                writer.WritePropertyName("state");
                JsonSerializer.Serialize(writer, result, typeInfo);
                writer.WriteEndObject();
            }

            var next = buffer.ToArray();
            changed = !bytes.AsSpan().SequenceEqual(next);
            return changed ? next : null;
        }, cancellationToken).ConfigureAwait(false);
        if (changed)
        {
            Changed?.Invoke(result!);
        }

        return result!;
    }

    private T? Decode(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        using var document = JsonDocument.Parse(bytes, WorkspaceStateFile.DocumentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) ||
            number != 1 || !document.RootElement.TryGetProperty("state", out var state))
        {
            throw new InvalidDataException("Unsupported application workspace state.");
        }

        return state.Deserialize(typeInfo) ?? throw new InvalidDataException("Missing workspace state.");
    }
}

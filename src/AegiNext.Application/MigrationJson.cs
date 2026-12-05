using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace AegiNext.Application;

internal static class MigrationJson
{
    internal static JsonTypeInfo<T> TypeInfo<T>(JsonSerializerOptions options) =>
        (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));

    internal static T? Deserialize<T>(JsonNode? node, JsonSerializerOptions options,
        Func<T, JsonElement, T> restore)
    {
        if (node is null)
        {
            return default;
        }

        using var document = JsonDocument.Parse(node.ToJsonString(), new() { MaxDepth = options.MaxDepth });
        var value = document.RootElement.Deserialize(TypeInfo<T>(options));
        return value is null ? value : restore(value, document.RootElement);
    }
}

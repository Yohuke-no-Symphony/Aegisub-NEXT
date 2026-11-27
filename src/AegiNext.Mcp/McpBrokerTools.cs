using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Mcp.Protocol;
using ModelContextProtocol.Protocol;

namespace AegiNext.Mcp;

internal static class McpBrokerTools
{
    internal static readonly McpToolDefinition[] BUILT_INS =
    [
        new("list_projects", "List open AegiNext projects and desktop instances. Use the projectId and revision of the intended window.",
            McpJson.Schema("""{"type":"object","properties":{},"additionalProperties":false}"""), true),
        new("get_timing_requirements", "Read the current timing requirements configured by the user in AegiNext.",
            McpJson.Schema("""{"type":"object","properties":{},"additionalProperties":false}"""), true)
    ];

    internal static Tool ToTool(McpToolDefinition definition, bool builtIn)
    {
        var schema = definition.InputSchema;
        if (!builtIn)
        {
            var node = JsonNode.Parse(schema.GetRawText())!.AsObject();
            node["type"] = "object";
            var properties = node["properties"] as JsonObject ?? new JsonObject();
            if (node["properties"] is null)
            {
                node["properties"] = properties;
            }
            var required = node["required"] as JsonArray ?? new JsonArray();
            if (node["required"] is null)
            {
                node["required"] = required;
            }
            AddProperty(properties, required, "projectId", "string", "Open project session ID from list_projects.",
                !definition.SessionOptional);
            if (definition.SessionOptional)
            {
                AddProperty(properties, required, "instanceId", "string", "Desktop instance ID from list_projects.", false);
            }
            if (!definition.ReadOnly)
            {
                AddProperty(properties, required, "expectedRevision", "integer", "Revision returned by list_projects or the last write.",
                    !definition.SessionOptional);
                AddProperty(properties, required, "requestId", "string", "Unique UUID for this mutation. Reuse only to retry the same request.", true);
            }
            schema = JsonSerializer.SerializeToElement(node);
        }
        return new()
        {
            Name = definition.Name,
            Description = definition.Description,
            InputSchema = schema,
            Annotations = new()
            {
                ReadOnlyHint = definition.ReadOnly,
                DestructiveHint = definition.Destructive,
                IdempotentHint = definition.ReadOnly,
                OpenWorldHint = false
            }
        };
    }

    private static void AddProperty(JsonObject properties, JsonArray required, string name, string type, string description, bool isRequired)
    {
        properties[name] = new JsonObject { ["type"] = type, ["description"] = description };
        if (isRequired && !required.Any(value => value?.GetValue<string>() == name))
        {
            required.Add(name);
        }
    }

    internal static Guid? OptionalId(JsonElement input, string key)
    {
        if (!input.TryGetProperty(key, out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || id == Guid.Empty)
        {
            throw new McpOperationException("invalid_arguments", $"{key} must be a valid UUID.");
        }
        return id;
    }
}

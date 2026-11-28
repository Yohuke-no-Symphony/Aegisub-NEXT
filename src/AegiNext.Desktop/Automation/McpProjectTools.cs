using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using AegiNext.Core.Effects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private const int MAXIMUM_ITEMS = 256;
    private const string ID = """{"type":"string","format":"uuid"}""";
    private const string NULLABLE_ID = """{"type":["string","null"],"format":"uuid"}""";
    private const string IDS = """{"type":"array","items":{"type":"string","format":"uuid"},"minItems":1,"maxItems":256,"uniqueItems":true}""";
    private const string TEXT = """{"type":"string"}""";
    private const string NONEMPTY_TEXT = """{"type":"string","minLength":1}""";
    private const string INDEX = """{"type":"integer","minimum":0}""";
    private const string NUMBER = """{"type":"number"}""";
    private const string FLAG = """{"type":"boolean"}""";
    private const string TIME = """{"type":"object","description":"Exact rational seconds","properties":{"numerator":{"type":"integer"},"denominator":{"type":"integer","minimum":1}},"required":["numerator","denominator"],"additionalProperties":false}""";
    private static readonly JsonSerializerOptions ArgumentsJson = CreateJsonOptions();
    private static readonly IReadOnlyDictionary<string, McpProjectTool> Tools = TimelineTools()
        .Concat(EffectTools()).Concat(StyleTools()).Concat(AssetTools()).Concat(WorkflowTools())
        .ToDictionary(tool => tool.Definition.Name, StringComparer.Ordinal);

    internal static IReadOnlyList<McpToolDefinition> Definitions { get; } = Tools.Values.Select(tool => tool.Definition).ToArray();

    internal async Task<McpToolResult> ExecuteAsync(WorkbenchSession session, string name, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Tools.TryGetValue(name, out var tool))
        {
            throw new McpOperationException("invalid_tool", $"Unknown project tool '{name}'.");
        }

        ValidateArguments(tool.Definition.InputSchema, arguments);
        if (!tool.Definition.ReadOnly)
        {
            session.EnsureMcpProjectEditAllowed();
        }

        try
        {
            return await tool.Execute(session, arguments, cancellationToken);
        }
        catch (KeyNotFoundException error)
        {
            throw new McpOperationException("not_found", error.Message);
        }
        catch (EffectScriptException error)
        {
            throw new McpOperationException("invalid_effect_script", error.Message);
        }
        catch (Exception error) when (error is ArgumentException or JsonException or InvalidDataException or
            InvalidOperationException or OverflowException or FormatException)
        {
            throw new McpOperationException("invalid_edit", error.Message);
        }
    }

    private static McpProjectTool Read(string name, string description, Func<WorkbenchSession, JsonElement, McpToolResult> execute,
        params (string Name, string Schema, bool Required)[] properties) =>
        CreateTool(name, description, true, false, (session, arguments, _) => Task.FromResult(execute(session, arguments)), properties);

    private static McpProjectTool Write(string name, string description, Func<WorkbenchSession, JsonElement, McpToolResult> execute,
        bool destructive, params (string Name, string Schema, bool Required)[] properties) =>
        CreateTool(name, description, false, destructive, (session, arguments, _) => Task.FromResult(execute(session, arguments)), properties);

    private static McpProjectTool WriteAsync(string name, string description,
        Func<WorkbenchSession, JsonElement, CancellationToken, Task<McpToolResult>> execute, bool destructive,
        params (string Name, string Schema, bool Required)[] properties) =>
        CreateTool(name, description, false, destructive, execute, properties, longRunning: true);

    private static McpProjectTool ReadAsync(string name, string description,
        Func<WorkbenchSession, JsonElement, CancellationToken, Task<McpToolResult>> execute,
        params (string Name, string Schema, bool Required)[] properties) =>
        CreateTool(name, description, true, false, execute, properties, longRunning: true);

    private static McpProjectTool CreateTool(string name, string description, bool readOnly, bool destructive,
        Func<WorkbenchSession, JsonElement, CancellationToken, Task<McpToolResult>> execute,
        (string Name, string Schema, bool Required)[] properties, bool longRunning = false)
    {
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = properties.ToDictionary(value => value.Name, value => McpJson.Schema(value.Schema), StringComparer.Ordinal),
            required = properties.Where(value => value.Required).Select(value => value.Name).ToArray(),
            additionalProperties = false
        }, McpJson.Options);
        return new(new(name, description, schema, readOnly, destructive, LongRunning: longRunning), execute);
    }

    private static void ValidateArguments(JsonElement schema, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("Tool arguments must be an object.");
        }

        var properties = schema.GetProperty("properties");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw Invalid($"Duplicate argument '{property.Name}'.");
            }
            if (property.Name is not ("projectId" or "expectedRevision" or "requestId") &&
                !properties.TryGetProperty(property.Name, out _))
            {
                throw Invalid($"Unknown argument '{property.Name}'.");
            }
        }
        foreach (var required in schema.GetProperty("required").EnumerateArray())
        {
            if (!names.Contains(required.GetString()!))
            {
                throw Invalid($"Argument '{required.GetString()}' is required.");
            }
        }
    }

    private static (string Name, string Schema, bool Required) Required(string name, string schema) => (name, schema, true);

    private static (string Name, string Schema, bool Required) Optional(string name, string schema) => (name, schema, false);

    private static (string Name, string Schema, bool Required) Required<T>(string name) => Required(name, ObjectSchema<T>(name));

    private static (string Name, string Schema, bool Required) Optional<T>(string name) => Optional(name, ObjectSchema<T>(name));

    private static string ObjectSchema<T>(string name)
    {
        // The exporter addresses the standalone schema, which the tool embeds under properties.
        var escapedName = name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
        var propertyRoot = "#/properties/" + Uri.EscapeDataString(escapedName);
        var schemaOptions = new JsonSchemaExporterOptions
        {
            TransformSchemaNode = (_, node) =>
            {
                if (node is JsonObject schema && schema["$ref"]?.GetValue<string>() is { } reference &&
                    (reference == "#" || reference.StartsWith("#/", StringComparison.Ordinal)))
                {
                    schema["$ref"] = propertyRoot + reference[1..];
                }

                return node;
            }
        };
        return ArgumentsJson.GetJsonSchemaAsNode(typeof(T), schemaOptions).ToJsonString();
    }

    private static string Range(int min, int max) => $$"""{"type":"integer","minimum":{{min}},"maximum":{{max}}}""";

    private static string Choices(params string[] values) => JsonSerializer.Serialize(new { type = "string", @enum = values });

    private static JsonElement Require(JsonElement value, string name) => value.TryGetProperty(name, out var property)
        ? property : throw Invalid($"Argument '{name}' is required.");

    private static string String(JsonElement value, string name, bool allowEmpty = false)
    {
        var property = Require(value, name);
        var result = property.ValueKind == JsonValueKind.String ? property.GetString()! : null;
        return result is not null && (allowEmpty || !string.IsNullOrWhiteSpace(result))
            ? result : throw Invalid($"Argument '{name}' must be {(allowEmpty ? "a" : "a nonempty")} string.");
    }

    private static string? OptionalString(JsonElement value, string name) => value.TryGetProperty(name, out _) ? String(value, name) : null;

    private static Guid GuidArgument(JsonElement value, string name) => ParseGuid(Require(value, name), name);

    private static Guid? OptionalGuid(JsonElement value, string name) => value.TryGetProperty(name, out var result) && result.ValueKind != JsonValueKind.Null
        ? ParseGuid(result, name) : null;

    private static Guid ParseGuid(JsonElement value, string name) => value.ValueKind == JsonValueKind.String &&
        value.TryGetGuid(out var result) && result != Guid.Empty ? result : throw Invalid($"Argument '{name}' must be a nonempty UUID.");

    private static Guid[] GuidArray(JsonElement value, string name)
    {
        var result = ArrayArgument(value, name).Select(item => ParseGuid(item, name)).ToArray();
        if (result.Distinct().Count() != result.Length)
        {
            throw Invalid($"Argument '{name}' must contain distinct UUIDs.");
        }
        return result;
    }

    private static JsonElement.ArrayEnumerator ArrayArgument(JsonElement value, string name)
    {
        var items = Require(value, name);
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > MAXIMUM_ITEMS)
        {
            throw Invalid($"Argument '{name}' must contain between 1 and {MAXIMUM_ITEMS} items.");
        }
        return items.EnumerateArray();
    }

    private static int Integer(JsonElement value, string name, int min = 0, int max = int.MaxValue)
    {
        var property = Require(value, name);
        return property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var result) && result >= min && result <= max
            ? result : throw Invalid($"Argument '{name}' must be an integer from {min} through {max}.");
    }

    private static double FiniteNumber(JsonElement value, string name)
    {
        var property = Require(value, name);
        return property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var result) && double.IsFinite(result)
            ? result : throw Invalid($"Argument '{name}' must be a finite number.");
    }

    private static bool Boolean(JsonElement value, string name, bool fallback = false) =>
        !value.TryGetProperty(name, out var result) ? fallback : result.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid($"Argument '{name}' must be a boolean.")
        };

    private static MediaTime Time(JsonElement value, string name) => Object<MediaTime>(value, name);

    private static T EnumArgument<T>(JsonElement value, string name) where T : struct, Enum
    {
        var text = String(value, name);
        return Enum.GetNames<T>().Any(candidate => candidate.Equals(text, StringComparison.OrdinalIgnoreCase)) &&
            Enum.TryParse<T>(text, true, out var result) ? result : throw Invalid($"Argument '{name}' has an unsupported value.");
    }

    private static T Object<T>(JsonElement value, string name) => Require(value, name).Deserialize<T>(ArgumentsJson) is { } parsed
        ? parsed : throw Invalid($"Argument '{name}' must be a valid {typeof(T).Name}.");

    private static McpToolResult Result<T>(T data) => new(JsonSerializer.SerializeToElement(data, ArgumentsJson));

    private static McpOperationException Invalid(string message) => new("invalid_arguments", message);

    private static McpOperationException Missing(string kind, Guid id) => new("not_found", $"{kind} '{id}' was not found.");

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(McpJson.Options)
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectRequiredConstructorParameters = true,
            NumberHandling = JsonNumberHandling.Strict
        };
        options.Converters.Insert(0, new McpProjectTimeConverter());
        options.Converters.Insert(0, new JsonStringEnumConverter(allowIntegerValues: false));
        return options;
    }
}

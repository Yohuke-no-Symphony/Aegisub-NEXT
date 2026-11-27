using System.Text.Json;
using System.Text.Json.Serialization;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Automation;

internal sealed class McpProjectTimeConverter : JsonConverter<MediaTime>
{
    public override MediaTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var value = document.RootElement;
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != 2 ||
            !value.TryGetProperty("numerator", out var numerator) || numerator.ValueKind != JsonValueKind.Number ||
            !numerator.TryGetInt64(out var n) || !value.TryGetProperty("denominator", out var denominator) ||
            denominator.ValueKind != JsonValueKind.Number || !denominator.TryGetInt64(out var d) || d <= 0)
        {
            throw new JsonException("Time requires an Int64 numerator and a positive Int64 denominator in seconds.");
        }
        return new(n, d);
    }

    public override void Write(Utf8JsonWriter writer, MediaTime value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("numerator", value.Numerator);
        writer.WriteNumber("denominator", value.Denominator);
        writer.WriteEndObject();
    }
}

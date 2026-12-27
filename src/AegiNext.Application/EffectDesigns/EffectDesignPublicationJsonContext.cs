using System.Text.Json.Serialization;

namespace AegiNext.Application.EffectDesigns;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EffectDesignPublication))]
internal sealed partial class EffectDesignPublicationJsonContext : JsonSerializerContext
{
}

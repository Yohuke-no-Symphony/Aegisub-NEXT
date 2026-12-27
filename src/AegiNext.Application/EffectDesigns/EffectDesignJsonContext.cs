using System.Text.Json.Serialization;

namespace AegiNext.Application.EffectDesigns;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EffectDesignDocument))]
internal sealed partial class EffectDesignJsonContext : JsonSerializerContext
{
}

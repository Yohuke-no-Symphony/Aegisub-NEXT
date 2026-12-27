using System.Text.Json.Serialization;

namespace AegiNext.Application.EffectDesigns;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EffectDesignBatchFile))]
internal sealed partial class EffectDesignBatchJsonContext : JsonSerializerContext
{
}

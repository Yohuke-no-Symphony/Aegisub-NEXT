using System.Text.Json.Serialization;

namespace AegiNext.Application.EffectDesigns;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EffectDesignBlockLibrary))]
[JsonSerializable(typeof(BlockVersion))]
internal sealed partial class EffectDesignBlocksJsonContext : JsonSerializerContext
{
}

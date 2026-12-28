using System.Text.Json.Serialization;

namespace AegiNext.Application.Presets;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EffectBlockFile))]
internal sealed partial class EffectBlockJsonContext : JsonSerializerContext
{
}

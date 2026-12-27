using System.Text.Json.Serialization;

namespace AegiNext.Application.EffectDesigns;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EffectDesignWorkPackage))]
[JsonSerializable(typeof(EffectDesignBlockPackage))]
internal sealed partial class EffectDesignPackageJsonContext : JsonSerializerContext
{
}

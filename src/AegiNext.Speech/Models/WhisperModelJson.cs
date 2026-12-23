using System.Text.Json;
using System.Text.Json.Serialization;

namespace AegiNext.Speech;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(WhisperModel))]
internal partial class WhisperModelJson : JsonSerializerContext;

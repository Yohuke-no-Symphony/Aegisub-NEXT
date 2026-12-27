using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Application.Presets;

namespace AegiNext.Application.EffectDesigns;

internal static class EffectDesignStorage
{
    internal static JsonTypeInfo<T> Metadata<T>(JsonSerializerContext context)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            MaxDepth = 128,
            TypeInfoResolver = context.WithAddedModifier(info =>
            {
                // Missing identity fields must not silently acquire fresh IDs from model initializers.
                foreach (var property in info.Properties)
                {
                    property.IsRequired = true;
                }
            })
        };
        options.MakeReadOnly();
        return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
    }

    internal static async Task<T> ReadAsync<T>(string path, JsonTypeInfo<T> metadata, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RejectLink(path);
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync(stream, metadata, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The effect design file cannot be null.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid effect design file.", error);
        }
    }

    internal static Task WriteAsync<T>(string path, T value, JsonTypeInfo<T> metadata, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RejectLink(path);
        return EffectLibraryTransferFiles.WriteAtomicAsync(path, JsonSerializer.SerializeToUtf8Bytes(value, metadata),
            null, cancellationToken);
    }

    internal static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException("Symbolic links cannot be used for effect design data.");
        }
    }
}

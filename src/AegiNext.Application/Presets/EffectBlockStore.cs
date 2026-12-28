using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Presets;

/// <summary>Reads and writes a reusable effect block in the same format used by the resource library.</summary>
public static class EffectBlockStore
{
    internal const string EXTENSION = ".aegiblock";
    internal const int MAXIMUM_COUNT = 512;
    internal const int MAXIMUM_FILE_BYTES = 8 * 1024 * 1024;
    private const string FORMAT = "aeginext.block";
    private const int VERSION = 1;
    private static readonly JsonTypeInfo<EffectBlockFile> metadata = CreateMetadata();

    /// <summary>Reads one validated block from a bounded UTF-8 file.</summary>
    public static async Task<EffectBlock> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RejectLink(path);
        var bytes = await PresetFileReader.ReadAsync(path, MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        return Deserialize(bytes);
    }

    /// <summary>Atomically replaces the destination after validation and the optional commit callback.</summary>
    public static Task WriteAsync(EffectBlock block, string path, Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RejectLink(path);
        return EffectLibraryTransferFiles.WriteAtomicAsync(path, Serialize(block), beforeCommit, cancellationToken);
    }

    /// <summary>Serializes a complete block definition, including the identities used by its ports.</summary>
    public static byte[] Serialize(EffectBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        EffectDesignBlocks.Validate(block);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new(FORMAT, VERSION, block), metadata);
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The effect block exceeds the file size limit.");
        }
        return bytes;
    }

    internal static EffectBlock Deserialize(ReadOnlySpan<byte> bytes, Guid? expectedId = null)
    {
        try
        {
            var file = JsonSerializer.Deserialize(bytes, metadata);
            if (file is not { Format: FORMAT, Version: VERSION, Block: { } block } || expectedId.HasValue && block.Id != expectedId)
            {
                throw new InvalidDataException("The effect block format, file version or identity is invalid.");
            }
            EffectDesignBlocks.Validate(block);
            return block;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid effect block JSON.", error);
        }
    }

    internal static void ValidateCollection(ImmutableArray<EffectBlock> blocks)
    {
        if (blocks.IsDefault || blocks.Length > MAXIMUM_COUNT)
        {
            throw new InvalidDataException("The resource library block collection is invalid or too large.");
        }
        var ids = new HashSet<Guid>();
        foreach (var block in blocks)
        {
            if (block is null || !ids.Add(block.Id))
            {
                throw new InvalidDataException("The resource library contains a missing block or duplicate block ID.");
            }
        }
    }

    private static JsonTypeInfo<EffectBlockFile> CreateMetadata()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            MaxDepth = 128,
            TypeInfoResolver = EffectBlockJsonContext.Default.WithAddedModifier(info =>
            {
                foreach (var property in info.Properties)
                {
                    property.IsRequired = true;
                }
            })
        };
        options.MakeReadOnly();
        return (JsonTypeInfo<EffectBlockFile>)options.GetTypeInfo(typeof(EffectBlockFile));
    }

    private static void RejectLink(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException("Symbolic links cannot be used for effect blocks.");
        }
    }
}

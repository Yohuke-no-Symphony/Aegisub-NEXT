using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Core.Projects;

namespace AegiNext.Application.ColorTags;

/// <summary>Strictly verify the individual color markers JSON, and commit the changes atomically after they are fully written.</summary>
public static class SubtitleColorTagStore
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Project constants use ALL_UPPER.")]
    public const int MAXIMUM_FILE_BYTES = 8 * 1024 * 1024;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions options = CreateOptions();

    /// <summary>Read and verify the library completely. If the file does not exist, the calling party can decide on the initialization strategy to use.</summary>
    public static async Task<SubtitleColorTagLibraryDocument> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (stream.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The color tag library exceeds the budgeted size.");
        }
        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        int count;
        while ((count = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + count > MAXIMUM_FILE_BYTES)
            {
                throw new InvalidDataException("The color tag library exceeds the budgeted size.");
            }
            buffer.Write(chunk, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Deserialize(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)));
    }

    /// <summary>Write the temporary file to the same directory and perform an atomic replacement. If the operation fails before committing, the old file will be retained.</summary>
    public static Task SaveAsync(SubtitleColorTagLibraryDocument document, string path, CancellationToken cancellationToken = default)
    {
        return SaveAsync(document, path, null, cancellationToken);
    }

    /// <summary>After completing all preparations and saving the files to disk, call the commit boundary. Then, perform an atomic replacement of the library files.</summary>
    public static async Task SaveAsync(SubtitleColorTagLibraryDocument document, string path, Action? beforeCommit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = Serialize(document);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Verify and generate the complete UTF-8 JSON. Reject libraries that exceed the size budget.</summary>
    public static byte[] Serialize(SubtitleColorTagLibraryDocument document)
    {
        Validate(document);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, options);
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The color tag library exceeds the budgeted size.");
        }
        return bytes;
    }

    /// <summary>Rejection is ineffective for UTF-8, unknown or duplicate fields, missing fields, and invalid definitions.</summary>
    public static SubtitleColorTagLibraryDocument Deserialize(ReadOnlySpan<byte> json)
    {
        if (json.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The color tag library exceeds the budgeted size.");
        }
        try
        {
            _ = strictUtf8.GetCharCount(json);
            var document = JsonSerializer.Deserialize<SubtitleColorTagLibraryDocument>(json, options)
                ?? throw new JsonException("The color tag library cannot be empty.");
            Validate(document);
            return document;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The color tag library JSON is invalid.", error);
        }
    }

    internal static void Validate(SubtitleColorTagLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Version != 1)
        {
            throw new InvalidDataException("The color tag library version is not supported.");
        }
        SubtitleColorTagValidator.Validate(document.Tags);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Kind == JsonTypeInfoKind.Object)
            {
                foreach (var property in info.Properties)
                {
                    property.IsRequired = property.Get is not null && property.Set is not null;
                }
            }
        });
        return new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            MaxDepth = 8,
            AllowDuplicateProperties = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = resolver
        };
    }
}

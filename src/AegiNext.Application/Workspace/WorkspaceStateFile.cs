using System.Text.Json;

namespace AegiNext.Application.Workspace;

internal static class WorkspaceStateFile
{
    internal const int MAXIMUM_BYTES = 32 * 1024 * 1024;
    internal static JsonDocumentOptions DocumentOptions { get; } = new()
    {
        MaxDepth = 32,
        AllowDuplicateProperties = false
    };
    private static readonly SemaphoreSlim[] gates =
        Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    internal static async Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            ValidateSize(stream.Length);
            var bytes = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                throw new InvalidDataException("Empty workspace state file.");
            }

            return bytes;
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    internal static async Task UpdateAsync(string path, Func<byte[], byte[]?> update,
        CancellationToken cancellationToken)
    {
        var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var gate = gates[(uint)comparer.GetHashCode(path) % gates.Length];
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
            var desired = update(current);
            if (desired is null || current.AsSpan().SequenceEqual(desired))
            {
                return;
            }

            ValidateSize(desired.Length);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporary, desired, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    internal static void ValidateSize(long bytes)
    {
        if (bytes > MAXIMUM_BYTES)
        {
            throw new InvalidDataException("Workspace state exceeds its size limit.");
        }
    }
}

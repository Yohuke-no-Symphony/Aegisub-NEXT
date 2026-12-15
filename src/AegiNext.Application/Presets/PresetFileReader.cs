namespace AegiNext.Application.Presets;

internal static class PresetFileReader
{
    internal static async Task<byte[]> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (stream.Length > maximumBytes)
        {
            throw new InvalidDataException("The preset or font file exceeds the size budget.");
        }

        var bytes = new byte[checked((int)stream.Length)];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("The file length changes when reading the preset or font.", error);
        }
        var extra = new byte[1];
        if (await stream.ReadAsync(extra, cancellationToken).ConfigureAwait(false) != 0)
        {
            throw new InvalidDataException("The file length changes when reading the preset or font.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        return bytes;
    }
}

using System.Diagnostics;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerEmbeddingCacheLease : IDisposable
{
    private readonly FileStream stream;

    private SpeakerEmbeddingCacheLease(FileStream stream)
    {
        this.stream = stream;
        if (stream.Length == 16)
        {
            Span<byte> generation = stackalloc byte[16];
            stream.ReadExactly(generation);
            Generation = new(generation);
        }
    }

    internal Guid Generation { get; private set; }

    internal void Invalidate()
    {
        Generation = Guid.NewGuid();
        stream.Position = 0;
        stream.Write(Generation.ToByteArray());
        stream.SetLength(stream.Position);
        stream.Flush(true);
    }

    internal static async Task<SpeakerEmbeddingCacheLease> AcquireAsync(string directory, CancellationToken token)
    {
        var path = Path.Combine(directory, ".generation");
        var options = new FileStreamOptions
        {
            Access = FileAccess.ReadWrite,
            Mode = FileMode.OpenOrCreate,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (new FileInfo(path).LinkTarget is not null)
                {
                    throw new IOException("The speaker cache lease must be a regular file.");
                }
                var stream = new FileStream(path, options);
                try
                {
                    return new(stream);
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }
            catch (IOException error) when (error.HResult is 11 or 35 or unchecked((int)0x80070020) &&
                Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => stream.Dispose();
}

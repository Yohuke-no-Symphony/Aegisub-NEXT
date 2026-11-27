using System.Buffers;
using System.Security.Cryptography;

namespace AegiNext.Desktop.Automation;

internal sealed class McpSpeechModelStore(string preferencesDirectory)
{
    private const string MODEL_FILENAME = "ggml-small-q5_1.bin";
    private const long MODEL_BYTES = 190_085_487;
    private const string MODEL_SHA256 = "AE85E4A935D7A567BD102FE55AFC16BB595BDB618E11B2FC7591BC08120411BB";
    private static readonly Uri downloadUri = new("https://huggingface.co/ggerganov/whisper.cpp/resolve/87cd18b47b941d2f65d09981dad23bb7d0481c77/ggml-small-q5_1.bin");
    private static readonly HttpClient client = new() { Timeout = Timeout.InfiniteTimeSpan };

    internal string ModelPath { get; } = Path.Combine(preferencesDirectory, "models", "whisper", MODEL_FILENAME);

    internal bool IsPresent => File.Exists(ModelPath);

    internal async Task<bool> IsVerifiedAsync(CancellationToken cancellationToken)
    {
        if (!IsPresent)
        {
            return false;
        }

        await using var stream = OpenModel(ModelPath);
        return stream.Length == MODEL_BYTES && HasExpectedHash(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    internal async Task DownloadAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (await IsVerifiedAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(15));
        try
        {
            using var response = await client.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length && length != MODEL_BYTES)
            {
                throw new InvalidDataException("The download size does not match the supported Whisper model.");
            }

            await using var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            await InstallAsync(input, progress, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Whisper model download timed out.");
        }
    }

    internal async Task ImportAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = OpenModel(path);
        if (input.Length != MODEL_BYTES)
        {
            throw new InvalidDataException("The selected file size does not match the supported Whisper model.");
        }

        await InstallAsync(input, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task InstallAsync(Stream input, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (await IsVerifiedAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(ModelPath)!);
        var temporary = ModelPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var buffer = ArrayPool<byte>.Shared.Rent(256 * 1024);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var copied = 0L;
                var lastPercent = -1;
                while (true)
                {
                    var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }
                    copied += read;
                    if (copied > MODEL_BYTES)
                    {
                        throw new InvalidDataException("The selected file is larger than the supported Whisper model.");
                    }

                    hash.AppendData(buffer.AsSpan(0, read));
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    var percent = (int)(copied * 100L / MODEL_BYTES);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(percent / 100d);
                    }
                }

                if (copied != MODEL_BYTES || !HasExpectedHash(hash.GetHashAndReset()))
                {
                    throw new InvalidDataException("The file SHA-256 does not match the supported Whisper model.");
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, ModelPath, overwrite: true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            File.Delete(temporary);
        }
    }

    private static FileStream OpenModel(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
        64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static bool HasExpectedHash(byte[] hash) => Convert.ToHexString(hash).Equals(MODEL_SHA256, StringComparison.Ordinal);
}

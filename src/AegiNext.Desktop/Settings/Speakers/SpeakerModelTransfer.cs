using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;

namespace AegiNext.Desktop.Settings.Speakers;

internal sealed class SpeakerModelTransfer(HttpClient client)
{
    private static readonly TimeSpan stallTimeout = TimeSpan.FromSeconds(60);

    internal async Task StageAsync(SpeakerModelPackage package, string stage, IReadOnlyList<string>? sources,
        IProgress<long>? progress, CancellationToken token)
    {
        var localFiles = sources?.Select(path => new FileInfo(path)).ToList();
        if (localFiles is not null && localFiles.Count != package.Files.Count)
        {
            throw new InvalidDataException("The selection does not contain all required ONNX files.");
        }

        var completed = 0L;
        foreach (var file in package.Files)
        {
            token.ThrowIfCancellationRequested();
            var destination = Path.Combine(stage, file.Name);
            if (localFiles is null)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(stallTimeout);
                try
                {
                    using var response = await client.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                        .ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength is { } length && length != file.Length)
                    {
                        throw new InvalidDataException("The downloaded model has an unexpected size.");
                    }
                    await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                    await CopyVerifiedAsync(source, destination, file, completed, progress, timeout.Token,
                        () => timeout.CancelAfter(stallTimeout)).ConfigureAwait(false);
                }
                catch (OperationCanceledException error) when (!token.IsCancellationRequested && timeout.IsCancellationRequested)
                {
                    throw new TimeoutException("The model download stopped responding.", error);
                }
            }
            else
            {
                var local = localFiles.Find(item => item.Length == file.Length)
                    ?? throw new InvalidDataException("No selected file matches the expected model size.");
                localFiles.Remove(local);
                await using var source = local.OpenRead();
                await CopyVerifiedAsync(source, destination, file, completed, progress, token, null).ConfigureAwait(false);
            }
            completed += file.Length;
            progress?.Report(completed);
        }
    }

    private static async Task CopyVerifiedAsync(Stream source, string destination, SpeakerModelFile file,
        long completed, IProgress<long>? progress, CancellationToken token, Action? resetTimeout)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        var copied = 0L;
        var lastReport = Stopwatch.GetTimestamp();
        try
        {
            while (true)
            {
                resetTimeout?.Invoke();
                var read = await source.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                copied += read;
                if (copied > file.Length)
                {
                    throw new InvalidDataException("The model exceeds the expected size.");
                }
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                if (Stopwatch.GetElapsedTime(lastReport) >= TimeSpan.FromMilliseconds(150))
                {
                    progress?.Report(completed + copied);
                    lastReport = Stopwatch.GetTimestamp();
                }
            }
            if (copied != file.Length || Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Sha256)
            {
                throw new InvalidDataException("The model does not match the published SHA-256 digest.");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

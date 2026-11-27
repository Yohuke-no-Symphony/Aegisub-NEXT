using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed class McpSpeechModelStore(string preferencesDirectory, HttpClient? httpClient = null)
{
    private static readonly TimeSpan downloadStallTimeout = TimeSpan.FromSeconds(60);
    private static readonly HttpClient defaultClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    internal string DirectoryPath { get; } = Path.Combine(preferencesDirectory, "models", "whisper");
    private string SelectionPath => Path.Combine(DirectoryPath, "active-model");

    internal McpSpeechModel? ReadActiveModel()
    {
        try
        {
            using var stream = OpenForRead(SelectionPath);
            if (stream.Length is 0 or > 128)
            {
                return null;
            }

            using var reader = new StreamReader(stream);
            return McpSpeechModelCatalog.Find(reader.ReadToEnd());
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return McpSpeechModelCatalog.Default;
        }
    }

    internal string GetPath(McpSpeechModel model) => Path.Combine(DirectoryPath, model.FileName);

    internal bool IsPresent(McpSpeechModel model) => File.Exists(GetPath(model));

    internal async Task<bool> IsVerifiedAsync(McpSpeechModel model, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = OpenForRead(GetPath(model));
            return stream.Length == model.ByteLength &&
                Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)) == model.Sha256;
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    internal async Task ActivateAsync(McpSpeechModel model, CancellationToken cancellationToken)
    {
        if (!await IsVerifiedAsync(model, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidDataException("The installed Whisper model could not be verified.");
        }

        await WriteSelectionAsync(model, cancellationToken).ConfigureAwait(false);
    }

    internal async Task DownloadAsync(McpSpeechModel model, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (McpSpeechModelCatalog.Find(model.Id) != model)
        {
            throw new ArgumentException("The selected Whisper model is not in the download catalog.", nameof(model));
        }
        if (await IsVerifiedAsync(model, cancellationToken).ConfigureAwait(false))
        {
            await WriteSelectionAsync(model, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            stalled.CancelAfter(downloadStallTimeout);
            using var response = await (httpClient ?? defaultClient).GetAsync(McpSpeechModelCatalog.GetDownloadUri(model),
                HttpCompletionOption.ResponseHeadersRead, stalled.Token).ConfigureAwait(false);
            stalled.CancelAfter(Timeout.InfiniteTimeSpan);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length && length != model.ByteLength)
            {
                throw new InvalidDataException("The download size does not match the selected Whisper model.");
            }

            await using var input = await response.Content.ReadAsStreamAsync(stalled.Token).ConfigureAwait(false);
            using var staging = new McpMediaArtifactBatch(DirectoryPath);
            var temporary = staging.Stage("model.bin");
            var hash = await CopyModelAsync(input, temporary, model.ByteLength, progress, cancellationToken, stalled).ConfigureAwait(false);
            if (hash != model.Sha256)
            {
                throw new InvalidDataException("The download failed the selected Whisper model's SHA-256 check.");
            }

            await PublishAsync(model, temporary, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stalled.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Whisper model download stopped transferring data.");
        }
    }

    internal async Task<McpSpeechModel> ImportAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = OpenForRead(path);
        var length = input.Length;
        if (!McpSpeechModelCatalog.Models.Any(model => model.ByteLength == length))
        {
            throw new InvalidDataException("The selected file size does not match a supported Whisper model.");
        }

        using var staging = new McpMediaArtifactBatch(DirectoryPath);
        var temporary = staging.Stage("model.bin");
        var hash = await CopyModelAsync(input, temporary, length, progress, cancellationToken).ConfigureAwait(false);
        var model = McpSpeechModelCatalog.Match(length, hash)
            ?? throw new InvalidDataException("The file SHA-256 does not match a supported Whisper model.");
        await PublishAsync(model, temporary, cancellationToken).ConfigureAwait(false);
        return model;
    }

    private async Task PublishAsync(McpSpeechModel model, string temporary, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Move(temporary, GetPath(model), overwrite: true);
        await WriteSelectionAsync(model, cancellationToken).ConfigureAwait(false);
    }

    private Task WriteSelectionAsync(McpSpeechModel model, CancellationToken cancellationToken) =>
        McpSettingsFile.WritePrivateFileAsync(SelectionPath, Encoding.UTF8.GetBytes(model.Id), cancellationToken);

    private static async Task<string> CopyModelAsync(Stream input, string destination, long length, IProgress<double>? progress,
        CancellationToken cancellationToken, CancellationTokenSource? stalled = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(256 * 1024);
        try
        {
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var copied = 0L;
            var lastPercent = -1;
            while (true)
            {
                stalled?.CancelAfter(downloadStallTimeout);
                var read = await input.ReadAsync(buffer.AsMemory(), stalled?.Token ?? cancellationToken).ConfigureAwait(false);
                stalled?.CancelAfter(Timeout.InfiniteTimeSpan);
                if (read == 0)
                {
                    break;
                }

                copied += read;
                if (copied > length)
                {
                    throw new InvalidDataException("The file is larger than the expected Whisper model size.");
                }

                hash.AppendData(buffer.AsSpan(0, read));
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                var percent = (int)(copied * 100d / length);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress?.Report(percent / 100d);
                }
            }

            if (copied != length)
            {
                throw new InvalidDataException("The Whisper model file is incomplete.");
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static FileStream OpenForRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
        64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
}

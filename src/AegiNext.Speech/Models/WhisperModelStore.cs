using System.Buffers.Binary;
using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AegiNext.Speech;

public class WhisperModelStore(string preferencesDirectory, HttpClient? httpClient = null,
    Func<string, CancellationToken, Task<bool>>? probeModel = null)
{
    private const uint MODEL_MAGIC = 0x67676d6c;
    private const int MODEL_HEADER_BYTES = sizeof(int) * 12;
    private const int MAXIMUM_METADATA_BYTES = 4096;
    private const int MAXIMUM_MODEL_NAME_LENGTH = 255;
    private static readonly TimeSpan downloadStallTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan progressInterval = TimeSpan.FromMilliseconds(250);
    private static readonly HttpClient defaultClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    public string DirectoryPath { get; } = Path.Combine(preferencesDirectory, "models", "whisper");
    private string SelectionPath => Path.Combine(DirectoryPath, "active-model");

    public WhisperModel? ReadActiveModel()
    {
        var id = ReadSelectedModelId();
        return id is null ? null : WhisperModelCatalog.Find(id) ?? ReadLocalModel(id);
    }

    private string? ReadSelectedModelId()
    {
        try
        {
            using var stream = OpenForRead(SelectionPath);
            if (stream.Length is 0 or > 128)
            {
                return null;
            }

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return WhisperModelCatalog.Default.Id;
        }
    }

    public string GetPath(WhisperModel model)
    {
        if (Path.GetFileName(model.FileName) != model.FileName)
        {
            throw new ArgumentException("Invalid Whisper model identifier.", nameof(model));
        }
        return Path.Combine(DirectoryPath, model.FileName);
    }

    internal FileStream AcquireUsage(WhisperModel model, bool exclusive)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = GetPath(model) + ".lock";
        return new(path, FileMode.OpenOrCreate, exclusive ? FileAccess.ReadWrite : FileAccess.Read,
            exclusive ? FileShare.None : FileShare.Read);
    }

    public async Task<IDisposable> AcquireAsync(WhisperModel model, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var lease = AcquireUsage(model, false);
        try
        {
            if (!await IsVerifiedAsync(model, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidDataException("The installed Whisper model could not be verified.");
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public bool IsPresent(WhisperModel model) => File.Exists(GetPath(model));

    public IReadOnlyList<WhisperModel> ReadLocalModels()
    {
        if (!Directory.Exists(DirectoryPath))
        {
            return [];
        }

        return Directory.EnumerateFiles(DirectoryPath, WhisperModel.LOCAL_PREFIX + "*.json")
            .Select(path => ReadLocalModel(Path.GetFileNameWithoutExtension(path))).OfType<WhisperModel>()
            .Where(IsPresent).OrderBy(model => model.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(model => model.Id, StringComparer.Ordinal).ToArray();
    }

    public async Task<bool> IsVerifiedAsync(WhisperModel model, CancellationToken cancellationToken)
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

    public async Task ActivateAsync(WhisperModel model, CancellationToken cancellationToken)
    {
        using var lease = await AcquireAsync(model, cancellationToken).ConfigureAwait(false);
        await WriteSelectionAsync(model, cancellationToken).ConfigureAwait(false);
    }

    public async Task UninstallAsync(WhisperModel model, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var known = model.IsLocal ? ReadLocalModel(model.Id) : WhisperModelCatalog.Find(model.Id);
        if (known != model)
        {
            throw new ArgumentException("The selected Whisper model is not managed by this installation.", nameof(model));
        }

        using var lease = AcquireUsage(model, true);
        var removeActiveSelection = ReadActiveModel()?.Id == model.Id;
        var hadSelectionFile = File.Exists(SelectionPath);
        var metadataPath = model.IsLocal ? LocalMetadataPath(model.Id) : null;
        var selectionCleared = false;
        var metadataRemoved = false;
        try
        {
            if (removeActiveSelection)
            {
                await ClearSelectionAsync(cancellationToken).ConfigureAwait(false);
                selectionCleared = true;
            }

            if (metadataPath is not null)
            {
                File.Delete(metadataPath);
                metadataRemoved = true;
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(GetPath(model));
        }
        catch
        {
            if (metadataRemoved)
            {
                await SpeechFile.WritePrivateFileAsync(metadataPath!, JsonSerializer.SerializeToUtf8Bytes(model, WhisperModelJson.Default.WhisperModel),
                    CancellationToken.None).ConfigureAwait(false);
            }
            if (selectionCleared)
            {
                if (hadSelectionFile)
                {
                    await WriteSelectionAsync(model, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    File.Delete(SelectionPath);
                }
            }
            throw;
        }
    }

    public async Task DownloadAsync(WhisperModel model, IProgress<WhisperTransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (WhisperModelCatalog.Find(model.Id) != model)
        {
            throw new ArgumentException("The selected Whisper model is not in the download catalog.", nameof(model));
        }
        if (await IsVerifiedAsync(model, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await DownloadVerifiedAsync(WhisperModelCatalog.GetDownloadUri(model), null, model.ByteLength, model.Sha256,
            progress, cancellationToken, model).ConfigureAwait(false);
    }

    internal async Task DownloadVerifiedAsync(Uri source, string? temporary, long expectedLength, string sha256,
        IProgress<WhisperTransferProgress>? progress, CancellationToken cancellationToken, WhisperModel? model = null)
    {
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            stalled.CancelAfter(downloadStallTimeout);
            using var response = await (httpClient ?? defaultClient).GetAsync(source,
                HttpCompletionOption.ResponseHeadersRead, stalled.Token).ConfigureAwait(false);
            stalled.CancelAfter(Timeout.InfiniteTimeSpan);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length && length != expectedLength)
            {
                throw new InvalidDataException("The download size does not match the selected Whisper model.");
            }

            await using var input = await response.Content.ReadAsStreamAsync(stalled.Token).ConfigureAwait(false);
            using var staging = model is null ? null : new ModelStagingDirectory(DirectoryPath);
            temporary ??= staging!.Stage("model.bin");
            var hash = await CopyModelAsync(input, temporary, expectedLength, progress, cancellationToken, stalled).ConfigureAwait(false);
            if (hash != sha256)
            {
                throw new InvalidDataException("The Whisper download failed its SHA-256 check.");
            }
            if (model is not null)
            {
                await PublishAsync(model, temporary, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stalled.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Whisper model download stopped transferring data.");
        }
    }

    public async Task<WhisperModel> ImportAsync(string path, IProgress<WhisperTransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var input = OpenForRead(path);
        var length = input.Length;
        await ValidateHeaderAsync(input, cancellationToken).ConfigureAwait(false);

        using var staging = new ModelStagingDirectory(DirectoryPath);
        var temporary = staging.Stage("model.bin");
        var hash = await CopyModelAsync(input, temporary, length, progress, cancellationToken).ConfigureAwait(false);
        var model = WhisperModelCatalog.Match(length, hash);
        if (model is null)
        {
            var id = WhisperModel.LOCAL_PREFIX + hash;
            var previous = ReadLocalModel(id);
            if (previous is not null && await IsVerifiedAsync(previous, cancellationToken).ConfigureAwait(false))
            {
                return previous;
            }

            var name = Path.GetFileNameWithoutExtension(path).Trim();
            if (probeModel is null)
            {
                throw new InvalidDataException("A native Whisper probe is required for an unlisted model.");
            }
            var englishOnly = await probeModel(temporary, cancellationToken).ConfigureAwait(false);
            model = new(id, string.IsNullOrEmpty(name) ? "Whisper" : name, length, hash, LocalEnglishOnly: englishOnly);
        }
        await PublishAsync(model, temporary, cancellationToken).ConfigureAwait(false);
        return model;
    }

    private async Task PublishAsync(WhisperModel model, string temporary, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = AcquireUsage(model, true);
        if (ReadSelectedModelId() == model.Id && (!IsPresent(model) || model.IsLocal && ReadLocalModel(model.Id) is null))
        {
            await ClearSelectionAsync(cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        File.Move(temporary, GetPath(model), overwrite: true);
        if (model.IsLocal)
        {
            await SpeechFile.WritePrivateFileAsync(LocalMetadataPath(model.Id), JsonSerializer.SerializeToUtf8Bytes(model, WhisperModelJson.Default.WhisperModel),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private string LocalMetadataPath(string id) => Path.Combine(DirectoryPath, id + ".json");

    private WhisperModel? ReadLocalModel(string id)
    {
        if (!id.StartsWith(WhisperModel.LOCAL_PREFIX, StringComparison.Ordinal) ||
            id.Length != WhisperModel.LOCAL_PREFIX.Length + 64 ||
            !id[WhisperModel.LOCAL_PREFIX.Length..].All(character => char.IsAsciiHexDigitLower(character)))
        {
            return null;
        }

        try
        {
            using var stream = OpenForRead(LocalMetadataPath(id));
            if (stream.Length is 0 or > MAXIMUM_METADATA_BYTES)
            {
                return null;
            }

            var model = JsonSerializer.Deserialize(stream, WhisperModelJson.Default.WhisperModel);
            return model is { ByteLength: > 0, DisplayName.Length: > 0 and <= MAXIMUM_MODEL_NAME_LENGTH, Featured: false } &&
                model.Id == id && WhisperModel.LOCAL_PREFIX + model.Sha256 == id ? model : null;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return null;
        }
    }

    private Task WriteSelectionAsync(WhisperModel model, CancellationToken cancellationToken) =>
        SpeechFile.WritePrivateFileAsync(SelectionPath, Encoding.UTF8.GetBytes(model.Id), cancellationToken);

    private Task ClearSelectionAsync(CancellationToken cancellationToken) =>
        SpeechFile.WritePrivateFileAsync(SelectionPath, [], cancellationToken);

    private static async Task<string> CopyModelAsync(Stream input, string destination, long length,
        IProgress<WhisperTransferProgress>? progress, CancellationToken cancellationToken, CancellationTokenSource? stalled = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(256 * 1024);
        try
        {
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var copied = 0L;
            var reportedBytes = 0L;
            var reportTimestamp = Stopwatch.GetTimestamp();
            progress?.Report(new(0, length, 0));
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
                if (progress is not null)
                {
                    var timestamp = Stopwatch.GetTimestamp();
                    var elapsed = Stopwatch.GetElapsedTime(reportTimestamp, timestamp);
                    if (elapsed >= progressInterval || copied == length)
                    {
                        var speed = elapsed > TimeSpan.Zero ? (copied - reportedBytes) / elapsed.TotalSeconds : 0;
                        progress.Report(new(copied, length, speed));
                        reportedBytes = copied;
                        reportTimestamp = timestamp;
                    }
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

    internal static async Task ValidateHeaderAsync(FileStream input, CancellationToken cancellationToken)
    {
        var magic = new byte[sizeof(uint)];
        if (input.Length <= MODEL_HEADER_BYTES || await input.ReadAsync(magic, cancellationToken).ConfigureAwait(false) != magic.Length ||
            BinaryPrimitives.ReadUInt32LittleEndian(magic) != MODEL_MAGIC)
        {
            throw new InvalidDataException("Select a compatible whisper.cpp GGML model (.bin).");
        }

        input.Position = 0;
    }

    protected static FileStream OpenForRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
        64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
}

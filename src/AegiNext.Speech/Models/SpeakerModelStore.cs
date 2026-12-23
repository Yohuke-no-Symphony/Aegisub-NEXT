using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace AegiNext.Speech;

public class SpeakerModelStore(string preferencesDirectory, HttpClient? client = null,
    IReadOnlyList<SpeakerModelPackage>? catalog = null, Func<string, string>? localize = null)
{
    private static readonly HttpClient downloadClient = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SpeakerModelTransfer transfer = new(client ?? downloadClient);
    public IReadOnlyList<SpeakerModelPackage> Catalog { get; } = catalog ?? SpeakerModelCatalog.Packages;
    public string DirectoryPath { get; } = Path.GetFullPath(Path.Combine(preferencesDirectory, "models", "sherpa-onnx"));

    public bool IsInstalled(SpeakerModelPackage package)
    {
        return package.Files.All(file =>
        {
            var info = new FileInfo(GetFilePath(package, file));
            return info.Exists && info.Length == file.Length;
        });
    }

    public bool HasFiles(SpeakerModelPackage package) => Directory.Exists(PackagePath(package));

    public Task VerifyAsync(SpeakerModelPackage package, CancellationToken token = default) =>
        Task.Run(() =>
        {
            using var lease = AcquireEmbedding(package, token);
        }, token);

    public SpeakerEmbeddingLease AcquireEmbedding(SpeakerModelPackage package, CancellationToken token)
    {
        RequireKnown(package);
        if (package.Kind != SpeakerModelKind.EMBEDDING)
        {
            throw new ArgumentException(nameof(package));
        }
        FileStream lease;
        using (AcquireCatalogLock(token))
        {
            lease = AcquireUsage(package, false);
        }
        try
        {
            Verify(package, token);
            return new(GetFilePath(package, package.Files[0]), lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public SpeakerModelPackage? ReadActive(SpeakerModelKind kind) =>
        ReadPreferred(kind) is { } package && IsInstalled(package) ? package : null;

    public SpeakerModelPackage? ReadPreferred(SpeakerModelKind kind)
    {
        try
        {
            var path = SelectionPath(kind);
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > 128)
            {
                return null;
            }
            using var reader = new StreamReader(input);
            var id = reader.ReadToEnd();
            return Catalog.FirstOrDefault(package => package.Kind == kind && package.Id == id);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return Catalog.FirstOrDefault(package => package.Kind == kind && IsInstalled(package));
        }
    }

    public SpeakerModelLease AcquireActive(bool requireExtraction = false, bool includeExtraction = true)
    {
        if (!Directory.Exists(DirectoryPath))
        {
            throw new FileNotFoundException(localize?.Invoke("Speaker.InstallModels") ?? "Install the speaker segmentation and embedding models.");
        }
        var leases = new List<FileStream>();
        try
        {
            SpeakerModelPackage segmentation;
            SpeakerModelPackage embedding;
            SpeakerModelPackage? extraction;
            using (AcquireCatalogLock(CancellationToken.None))
            {
                segmentation = ReadActive(SpeakerModelKind.SEGMENTATION)
                    ?? throw new FileNotFoundException(localize?.Invoke("Speaker.InstallModels") ?? "Install the speaker segmentation and embedding models.");
                embedding = ReadActive(SpeakerModelKind.EMBEDDING)
                    ?? throw new FileNotFoundException(localize?.Invoke("Speaker.InstallModels") ?? "Install the speaker segmentation and embedding models.");
                extraction = includeExtraction || requireExtraction ? ReadActive(SpeakerModelKind.EXTRACTION) : null;
                if (requireExtraction && extraction is null)
                {
                    throw new FileNotFoundException(localize?.Invoke("Speaker.InstallVoxLock") ?? "Install both VoxLock weights.");
                }
                leases.Add(AcquireUsage(segmentation, false));
                leases.Add(AcquireUsage(embedding, false));
                if (extraction is not null)
                {
                    leases.Add(AcquireUsage(extraction, false));
                }
            }
            Verify(segmentation);
            Verify(embedding);
            if (extraction is not null)
            {
                Verify(extraction);
            }
            return new(GetFilePath(segmentation, segmentation.Files[0]), GetFilePath(embedding, embedding.Files[0]),
                extraction is null ? null : GetFilePath(extraction, extraction.Files[0]),
                extraction is null ? null : GetFilePath(extraction, extraction.Files[1]), leases, embedding.Id);
        }
        catch
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }
            throw;
        }
    }

    public Task DownloadAsync(SpeakerModelPackage package, IProgress<long>? progress, CancellationToken token) =>
        InstallAsync(package, null, progress, token);

    public Task ImportAsync(SpeakerModelPackage package, IReadOnlyList<string> files, IProgress<long>? progress,
        CancellationToken token) => InstallAsync(package, files, progress, token);

    public async Task ActivateAsync(SpeakerModelPackage package, CancellationToken token)
    {
        RequireKnown(package);
        using var lease = AcquireUsage(package, false);
        await Task.Run(() => Verify(package, token), token).ConfigureAwait(false);
        using var registry = AcquireCatalogLock(token);
        await WriteSelectionAsync(package.Kind, package.Id, token).ConfigureAwait(false);
    }

    public async Task RemoveAsync(SpeakerModelPackage package, CancellationToken token)
    {
        RequireKnown(package);
        using var registry = AcquireCatalogLock(token);
        using var lease = AcquireUsage(package, true);
        var destination = PackagePath(package);
        if (!Directory.Exists(destination))
        {
            return;
        }
        var selected = ReadActive(package.Kind) == package;
        var trash = NewTemporaryDirectory();
        Directory.Move(destination, trash);
        try
        {
            if (selected)
            {
                var next = Catalog.FirstOrDefault(candidate => candidate.Kind == package.Kind && IsInstalled(candidate));
                await WriteSelectionAsync(package.Kind, next?.Id ?? string.Empty, token).ConfigureAwait(false);
            }
        }
        catch
        {
            Directory.Move(trash, destination);
            throw;
        }
        Directory.Delete(trash, true);
    }

    private async Task InstallAsync(SpeakerModelPackage package, IReadOnlyList<string>? sources,
        IProgress<long>? progress, CancellationToken token)
    {
        RequireKnown(package);
        token.ThrowIfCancellationRequested();
        var stage = NewTemporaryDirectory();
        Directory.CreateDirectory(stage);
        try
        {
            await transfer.StageAsync(package, stage, sources, progress, token).ConfigureAwait(false);
            using var registry = AcquireCatalogLock(token);
            if (IsInstalled(package))
            {
                try
                {
                    using var reader = AcquireUsage(package, false);
                    Verify(package, token);
                    return;
                }
                catch (InvalidDataException)
                {
                    // Repair the installed copy from the fully verified staging directory.
                }
            }
            using var lease = AcquireUsage(package, true);
            var select = ReadActive(package.Kind) is null;
            var destination = PackagePath(package);
            var previous = Directory.Exists(destination) ? NewTemporaryDirectory() : null;
            if (previous is not null)
            {
                Directory.Move(destination, previous);
            }
            try
            {
                Directory.Move(stage, destination);
                if (select)
                {
                    await WriteSelectionAsync(package.Kind, package.Id, token).ConfigureAwait(false);
                }
            }
            catch
            {
                if (Directory.Exists(destination))
                {
                    Directory.Move(destination, stage);
                }
                if (previous is not null)
                {
                    Directory.Move(previous, destination);
                }
                throw;
            }
            if (previous is not null)
            {
                Directory.Delete(previous, true);
            }
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    private void Verify(SpeakerModelPackage package, CancellationToken token = default)
    {
        foreach (var file in package.Files)
        {
            token.ThrowIfCancellationRequested();
            using var input = File.OpenRead(GetFilePath(package, file));
            if (input.Length != file.Length || Convert.ToHexStringLower(SHA256.HashData(input)) != file.Sha256)
            {
                throw new InvalidDataException("An installed speaker model failed its integrity check.");
            }
        }
    }

    private FileStream AcquireCatalogLock(CancellationToken token)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = Path.Combine(DirectoryPath, ".catalog.lock");
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when (error.HResult is 11 or 35 or unchecked((int)0x80070020) &&
                Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(15);
            }
        }
    }

    private FileStream AcquireUsage(SpeakerModelPackage package, bool exclusive)
    {
        var path = Path.Combine(DirectoryPath, "." + package.Id + ".lock");
        if (exclusive)
        {
            return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        return new(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
    }

    private void RequireKnown(SpeakerModelPackage package)
    {
        if (!Catalog.Contains(package))
        {
            throw new ArgumentException("The model is not in the trusted catalog.", nameof(package));
        }
    }

    private Task WriteSelectionAsync(SpeakerModelKind kind, string id, CancellationToken token) =>
        SpeechFile.WritePrivateFileAsync(SelectionPath(kind), Encoding.UTF8.GetBytes(id), token);

    private string SelectionPath(SpeakerModelKind kind) => Path.Combine(DirectoryPath, "active-" + kind.ToString().ToLowerInvariant());
    private string PackagePath(SpeakerModelPackage package) => Path.Combine(DirectoryPath, package.Id);
    private string GetFilePath(SpeakerModelPackage package, SpeakerModelFile file) => Path.Combine(PackagePath(package), file.Name);
    private string NewTemporaryDirectory() => Path.Combine(DirectoryPath, ".temporary-" + Guid.NewGuid().ToString("N"));
}

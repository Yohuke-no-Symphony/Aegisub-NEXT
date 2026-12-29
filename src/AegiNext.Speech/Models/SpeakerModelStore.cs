using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace AegiNext.Speech;

public class SpeakerModelStore(string preferencesDirectory, HttpClient? client = null,
    IReadOnlyList<SpeakerModelPackage>? catalog = null, Func<string, string>? localize = null,
    string? applicationModelsDirectory = null)
{
    private static readonly HttpClient downloadClient = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SpeakerModelTransfer transfer = new(client ?? downloadClient);
    public IReadOnlyList<SpeakerModelPackage> Catalog { get; } = catalog ?? SpeakerModelCatalog.Packages;
    public string DirectoryPath { get; } = Path.GetFullPath(Path.Combine(preferencesDirectory, "models", "sherpa-onnx"));
    public string ApplicationModelsDirectory { get; } = applicationModelsDirectory ?? SpeakerModelCatalog.ApplicationModelsDirectory;

    public bool IsInstalled(SpeakerModelPackage package)
    {
        return package.Files.All(file => SpeakerModelCatalog.IsComplete(GetFilePath(package, file), file));
    }

    public bool HasFiles(SpeakerModelPackage package) => Directory.Exists(PackagePath(package));

    public Task VerifyAsync(SpeakerModelPackage package, CancellationToken token = default) =>
        Task.Run(() =>
        {
            using var lease = AcquireSingle(package, token);
        }, token);

    public SpeakerEmbeddingLease AcquireEmbedding(SpeakerModelPackage package, CancellationToken token)
    {
        if (package.Kind != SpeakerModelKind.EMBEDDING)
        {
            throw new ArgumentException(nameof(package));
        }
        return AcquireSingle(package, token);
    }

    public sealed record ExtractionLease(SpeakerEmbeddingLease Enrollment, string ChunkPath) : IDisposable
    {
        public void Dispose() => Enrollment.Dispose();
    }

    public ExtractionLease? TryAcquireExtraction(CancellationToken token)
    {
        try
        {
            if (ReadActive(SpeakerModelKind.EXTRACTION) is not { } package)
            {
                return null;
            }
            // The usage lock and verification cover both files of the package.
            var chunk = GetFilePath(package, package.Files[1]);
            return new(AcquireSingle(package, token), chunk);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Trace.TraceWarning($"Optional VoxLock model unavailable: {error}");
            return null;
        }
    }

    private SpeakerEmbeddingLease AcquireSingle(SpeakerModelPackage package, CancellationToken token)
    {
        RequireKnown(package);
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
        // The application models are discovered by the workers, independently of sherpa's active-* files.
        if (Catalog.FirstOrDefault(package => package.Kind == kind && package.InApplicationDirectory) is { } bundled)
        {
            return bundled;
        }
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
            return Catalog.FirstOrDefault(package => package.Kind == kind && package.Id == id)
                ?? (kind == SpeakerModelKind.EMBEDDING && id.Length > 0
                    ? Catalog.FirstOrDefault(package => package.Kind == kind && IsInstalled(package)) : null);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return Catalog.FirstOrDefault(package => package.Kind == kind && IsInstalled(package));
        }
    }

    public SpeakerModelLease AcquireActive(bool requireExtraction = false, bool includeExtraction = true)
    {
        SpeakerModelCatalog.RequireAnalysisWeights(ApplicationModelsDirectory, localize);
        if (!Directory.Exists(DirectoryPath))
        {
            throw new FileNotFoundException(localize?.Invoke("SpeechAnalysis.JointNeedsCam") ?? "Install the CAM++ embedding model.");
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
                    ?? throw new FileNotFoundException("The Nemotron 3 segmentation model is unavailable.");
                embedding = Catalog.FirstOrDefault(package => package.Id == SpeakerModelCatalog.CAM_PLUS_ID && IsInstalled(package))
                    ?? ReadActive(SpeakerModelKind.EMBEDDING)
                    ?? throw new FileNotFoundException(localize?.Invoke("SpeechAnalysis.JointNeedsCam") ?? "Install the CAM++ embedding model.");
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
        RequireSelectable(package);
        using var lease = AcquireUsage(package, false);
        await Task.Run(() => Verify(package, token), token).ConfigureAwait(false);
        using var registry = AcquireCatalogLock(token);
        await WriteSelectionAsync(package.Kind, package.Id, token).ConfigureAwait(false);
    }

    public async Task RemoveAsync(SpeakerModelPackage package, CancellationToken token)
    {
        RequireSelectable(package);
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
        if (sources is null && !package.CanDownload)
        {
            throw new InvalidOperationException("This model requires local ONNX files.");
        }
        var stage = package.InApplicationDirectory
            ? Path.Combine(ApplicationModelsDirectory, ".temporary-" + Guid.NewGuid().ToString("N"))
            : NewTemporaryDirectory();
        Directory.CreateDirectory(stage);
        try
        {
            await transfer.StageAsync(package, stage, sources, progress, token).ConfigureAwait(false);
            using var registry = AcquireCatalogLock(token);
            if (package.InApplicationDirectory)
            {
                InstallApplicationFiles(package, stage);
                return;
            }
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

    private void InstallApplicationFiles(SpeakerModelPackage package, string stage)
    {
        var destination = PackagePath(package);
        if (!Directory.Exists(destination))
        {
            Directory.Move(stage, destination);
            return;
        }

        // Repair only the named weights. Keep the distribution's licenses, notices and other files.
        var installed = new Stack<(string Path, string? Backup)>();
        try
        {
            foreach (var file in package.Files)
            {
                var target = Path.Combine(destination, file.Name);
                var source = Path.Combine(stage, file.Name);
                if (Directory.Exists(target))
                {
                    throw new IOException($"A directory occupies the model path: {target}");
                }
                if (File.Exists(target))
                {
                    var backup = source + ".previous";
                    File.Move(target, backup);
                    installed.Push((target, backup));
                    File.Move(source, target);
                }
                else
                {
                    File.Move(source, target);
                    installed.Push((target, null));
                }
            }
        }
        catch
        {
            while (installed.TryPop(out var entry))
            {
                if (entry.Backup is null)
                {
                    File.Delete(entry.Path);
                }
                else
                {
                    File.Move(entry.Backup, entry.Path, overwrite: true);
                }
            }
            throw;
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

    private void RequireSelectable(SpeakerModelPackage package)
    {
        RequireKnown(package);
        if (package.InApplicationDirectory)
        {
            throw new InvalidOperationException("The model is loaded directly from the application directory.");
        }
    }

    private Task WriteSelectionAsync(SpeakerModelKind kind, string id, CancellationToken token) =>
        SpeechFile.WritePrivateFileAsync(SelectionPath(kind), Encoding.UTF8.GetBytes(id), token);

    private string SelectionPath(SpeakerModelKind kind) => Path.Combine(DirectoryPath, "active-" + kind.ToString().ToLowerInvariant());
    private string PackagePath(SpeakerModelPackage package) =>
        Path.Combine(package.InApplicationDirectory ? ApplicationModelsDirectory : DirectoryPath, package.Id);
    private string GetFilePath(SpeakerModelPackage package, SpeakerModelFile file) => Path.Combine(PackagePath(package), file.Name);
    private string NewTemporaryDirectory() => Path.Combine(DirectoryPath, ".temporary-" + Guid.NewGuid().ToString("N"));
}

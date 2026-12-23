using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Inference;

namespace AegiNext.Speech;

public static class WhisperAccelerationAssets
{
    private const string RECEIPT = ".aeginext-encoder";
    private static readonly SemaphoreSlim installation = new(1, 1);

    public static WhisperAccelerationPackage? ForActiveModel(WhisperModelStore store)
    {
        if (store.ReadActiveModel() is not { } model || !store.IsPresent(model))
        {
            return null;
        }
        var variant = InferenceHardware.IsAppleSilicon ? WhisperAccelerationPackage.COREML :
            InferenceHardware.HasIntelNpu ? WhisperAccelerationPackage.OPENVINO :
            InferenceHardware.HasAmdNpu ? WhisperAccelerationPackage.VITISAI : null;
        return variant is null ? null : WhisperAccelerationPackage.Find(model, variant);
    }

    public static BackendCapability GetCapability(WhisperModelStore store, WhisperModel model, string variant)
    {
        var backend = variant == WhisperAccelerationPackage.COREML ? InferenceBackend.CoreML : InferenceBackend.Npu;
        if (WhisperAccelerationPackage.Find(model, variant) is not { } package)
        {
            return new(backend, false, "encoder_incompatible");
        }
        var path = Path.Combine(store.DirectoryPath, package.TargetName);
        var present = variant == WhisperAccelerationPackage.COREML
            ? HasCoreMLFiles(path) && File.Exists(Path.Combine(path, RECEIPT))
            : HasSize(path, package.ByteLength - package.WeightsLength) &&
              (package.WeightsLength == 0 || HasSize(Path.ChangeExtension(path, ".bin"), package.WeightsLength));
        return present ? new(backend, true) : new(backend, false, "encoder_missing", true);
    }

    public static async Task<bool> VerifyAsync(WhisperModelStore store, WhisperModel model, string variant,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (WhisperAccelerationPackage.Find(model, variant) is not { } package ||
            !GetCapability(store, model, variant).IsAvailable)
        {
            return false;
        }
        var path = Path.Combine(store.DirectoryPath, package.TargetName);
        if (variant == WhisperAccelerationPackage.COREML)
        {
            var receipt = await File.ReadAllTextAsync(Path.Combine(path, RECEIPT), cancellationToken).ConfigureAwait(false);
            return receipt == await ReceiptAsync(path, package, cancellationToken).ConfigureAwait(false);
        }
        return await HashAsync(path, cancellationToken).ConfigureAwait(false) == package.Sha256 &&
            (package.WeightsSha256 is null ||
             await HashAsync(Path.ChangeExtension(path, ".bin"), cancellationToken).ConfigureAwait(false) == package.WeightsSha256);
    }

    public static async Task InstallAsync(WhisperModelStore store, WhisperAccelerationPackage package,
        IProgress<WhisperTransferProgress> progress, CancellationToken cancellationToken)
    {
        await installation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (package != ForActiveModel(store) || !await store.IsVerifiedAsync(package.Model, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidDataException("The selected model or encoder has changed.");
            }
            if (await VerifyAsync(store, package.Model, package.Variant, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            using var staging = new ModelStagingDirectory(store.DirectoryPath);
            var firstLength = package.ByteLength - package.WeightsLength;
            var target = staging.Stage(package.TargetName);
            var download = package.Variant == WhisperAccelerationPackage.COREML ? staging.Stage(package.FileName) : target;
            await store.DownloadVerifiedAsync(package.Source, download, firstLength, package.Sha256,
                new WhisperProgressReporter(progress, 0, package.ByteLength), cancellationToken).ConfigureAwait(false);

            if (package.WeightsSha256 is { } hash)
            {
                await store.DownloadVerifiedAsync(new(package.Source, "openvino_encoder_model.bin"),
                    Path.ChangeExtension(target, ".bin"), package.WeightsLength, hash,
                    new WhisperProgressReporter(progress, firstLength, package.ByteLength), cancellationToken).ConfigureAwait(false);
            }
            if (package.Variant == WhisperAccelerationPackage.COREML)
            {
                await ExtractAsync(download, target, cancellationToken).ConfigureAwait(false);
                await WriteReceiptAsync(target, package, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (store.ReadActiveModel() != package.Model || !store.IsPresent(package.Model))
            {
                throw new InvalidDataException("The active Whisper model changed during installation.");
            }
            using var lease = store.AcquireUsage(package.Model, true);
            Publish(target, Path.Combine(store.DirectoryPath, package.TargetName), package);
        }
        finally
        {
            installation.Release();
        }
    }

    public static async Task ExtractAsync(string archive, string directory, CancellationToken token)
    {
        var prefix = Path.GetFileName(directory) + "/";
        using var zip = ZipFile.OpenRead(archive);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal) ||
                entry.FullName.Contains("//", StringComparison.Ordinal) ||
                entry.FullName.IndexOfAny(['\\', ':', '\0']) >= 0 ||
                entry.FullName.Split('/').Any(segment => segment is ".." or ".") ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
            {
                throw new InvalidDataException("Unexpected Core ML archive entry.");
            }
            if (entry.Name.Length == 0)
            {
                continue;
            }
            var path = Path.Combine(directory, entry.FullName[prefix.Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var input = entry.Open();
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous);
            await input.CopyToAsync(output, token).ConfigureAwait(false);
        }
        if (!HasCoreMLFiles(directory))
        {
            throw new InvalidDataException("The Core ML encoder bundle is incomplete.");
        }
    }

    public static async Task WriteReceiptAsync(string directory, WhisperAccelerationPackage package, CancellationToken token)
    {
        var receipt = await ReceiptAsync(directory, package, token).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, RECEIPT), receipt, token).ConfigureAwait(false);
    }

    private static async Task<string> ReceiptAsync(string directory, WhisperAccelerationPackage package, CancellationToken token)
    {
        var receipt = new StringBuilder(package.Sha256);
        foreach (var path in Files(directory).Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetRelativePath(directory, path);
            if (name != RECEIPT)
            {
                var hash = await HashAsync(path, token).ConfigureAwait(false);
                receipt.Append('\n').Append(hash).Append(' ').Append(name);
            }
        }
        return receipt.ToString();
    }

    private static IEnumerable<string> Files(string directory)
    {
        foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            if (item.LinkTarget is not null)
            {
                throw new InvalidDataException("Unexpected link in a Core ML model.");
            }
            if (item is DirectoryInfo)
            {
                foreach (var path in Files(item.FullName))
                {
                    yield return path;
                }
            }
            else
            {
                yield return item.FullName;
            }
        }
    }

    private static bool HasCoreMLFiles(string directory) =>
        new DirectoryInfo(directory) is { Exists: true, LinkTarget: null } &&
        File.Exists(Path.Combine(directory, "coremldata.bin")) &&
        File.Exists(Path.Combine(directory, "weights", "weight.bin"));

    private static bool HasSize(string path, long expected) =>
        new FileInfo(path) is { Exists: true, LinkTarget: null } file && file.Length == expected;

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    private static void Publish(string source, string destination, WhisperAccelerationPackage package)
    {
        if (package.Variant == WhisperAccelerationPackage.COREML)
        {
            var backup = source + ".previous";
            if (Directory.Exists(destination))
            {
                Directory.Move(destination, backup);
            }
            try
            {
                Directory.Move(source, destination);
            }
            catch
            {
                if (Directory.Exists(backup))
                {
                    Directory.Move(backup, destination);
                }
                throw;
            }
            return;
        }
        if (package.WeightsLength == 0)
        {
            File.Move(source, destination, overwrite: true);
            return;
        }

        var weights = Path.ChangeExtension(destination, ".bin");
        var previous = source + ".previous";
        if (File.Exists(weights))
        {
            File.Move(weights, previous);
        }
        try
        {
            File.Move(Path.ChangeExtension(source, ".bin"), weights);
            File.Move(source, destination, overwrite: true);
        }
        catch
        {
            if (File.Exists(previous))
            {
                File.Move(previous, weights, overwrite: true);
            }
            else
            {
                File.Delete(weights);
            }
            throw;
        }
    }
}

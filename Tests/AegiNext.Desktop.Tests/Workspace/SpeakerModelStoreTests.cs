using System.Net;
using System.Security.Cryptography;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Tests.Updates;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerModelStoreTests
{
    [Fact]
    public async Task InstalledSelectionsPersistAndRunningTasksKeepTheirFiles()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var first = new SpeakerModelPackage(SpeakerModelKind.SEGMENTATION, "first", "First", FileSpec("a.onnx", [1]));
        var second = new SpeakerModelPackage(SpeakerModelKind.SEGMENTATION, "second", "Second", FileSpec("b.onnx", [2]));
        var embedding = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "embedding", "Embedding", FileSpec("c.onnx", [3]));
        var extraction = new SpeakerModelPackage(SpeakerModelKind.EXTRACTION, "voxlock", "VoxLock",
            FileSpec("enroll.onnx", [4, 5]), FileSpec("extract.onnx", [6, 7, 8]));
        SpeakerModelPackage[] catalog = [first, second, embedding, extraction];
        var store = new SpeakerModelStore(temporary.Path, catalog: catalog);
        var otherWindow = new SpeakerModelStore(temporary.Path, catalog: catalog);
        await ImportAsync(store, first, temporary.Path, [1]);
        await ImportAsync(store, second, temporary.Path, [2]);
        await ImportAsync(store, embedding, temporary.Path, [3]);
        Assert.Throws<FileNotFoundException>(() => store.AcquireActive(true));
        var extract = Path.Combine(temporary.Path, "local-extract.onnx");
        var enroll = Path.Combine(temporary.Path, "local-enroll.onnx");
        await File.WriteAllBytesAsync(extract, [6, 7, 8]);
        await File.WriteAllBytesAsync(enroll, [4, 5]);
        await store.ImportAsync(extraction, [extract, enroll], null, CancellationToken.None);

        using (var diarization = store.AcquireActive(includeExtraction: false))
        {
            Assert.Null(diarization.ExtractionPath);
            Assert.Null(diarization.EnrollmentPath);
            await otherWindow.RemoveAsync(extraction, CancellationToken.None);
        }
        await store.ImportAsync(extraction, [extract, enroll], null, CancellationToken.None);
        using (var running = store.AcquireActive(true))
        {
            Assert.EndsWith("a.onnx", running.SegmentationPath, StringComparison.Ordinal);
            Assert.Equal(new byte[] { 4, 5 }, await File.ReadAllBytesAsync(running.EnrollmentPath!));
            await ImportAsync(otherWindow, first, temporary.Path, [1]);
            await otherWindow.ActivateAsync(second, CancellationToken.None);
            using var next = otherWindow.AcquireActive(true);
            Assert.EndsWith("b.onnx", next.SegmentationPath, StringComparison.Ordinal);
            await Assert.ThrowsAsync<IOException>(() => otherWindow.RemoveAsync(first, CancellationToken.None));
            Assert.True(File.Exists(running.SegmentationPath));
        }
        await otherWindow.RemoveAsync(second, CancellationToken.None);
        Assert.Same(first, store.ReadActive(SpeakerModelKind.SEGMENTATION));
        await otherWindow.RemoveAsync(extraction, CancellationToken.None);
        using var withoutExtraction = store.AcquireActive();
        Assert.Null(withoutExtraction.ExtractionPath);
        Assert.Empty(Directory.EnumerateDirectories(store.DirectoryPath, ".temporary-*"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanceledOrCorruptSecondDownloadLeavesThePreviouslyInstalledPairIntact(bool cancel)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        using var cancellation = new CancellationTokenSource();
        var pair = new SpeakerModelPackage(SpeakerModelKind.EXTRACTION, "voxlock", "VoxLock",
            FileSpec("enroll.onnx", [1]), FileSpec("extract.onnx", [2, 3]));
        using var handler = new UpdateHttpMessageHandler((request, _) =>
        {
            var isFirst = request.RequestUri!.AbsolutePath.EndsWith("enroll.onnx", StringComparison.Ordinal);
            if (!isFirst && cancel)
            {
                cancellation.Cancel();
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(isFirst ? [1] : [9, 9])
            });
        });
        using var client = new HttpClient(handler);
        var store = new SpeakerModelStore(temporary.Path, client, [pair]);
        var first = Path.Combine(temporary.Path, "one.onnx");
        var second = Path.Combine(temporary.Path, "two.onnx");
        await File.WriteAllBytesAsync(first, [1]);
        await File.WriteAllBytesAsync(second, [2, 3]);
        await store.ImportAsync(pair, [first, second], null, CancellationToken.None);

        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DownloadAsync(pair, null, cancellation.Token));
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadAsync(pair, null, cancellation.Token));
        }
        Assert.Same(pair, store.ReadActive(SpeakerModelKind.EXTRACTION));
        Assert.Equal(new byte[] { 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(store.DirectoryPath, pair.Id, "extract.onnx")));
        Assert.Empty(Directory.EnumerateDirectories(store.DirectoryPath, ".temporary-*"));
    }

    [Fact]
    public async Task AModelDirectoryRestoredWithoutLockFilesCanBeActivatedAndLeased()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var model = new SpeakerModelPackage(SpeakerModelKind.SEGMENTATION, "segments", "Segments", FileSpec("seg.onnx", [1]));
        var voice = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "voices", "Voices", FileSpec("voice.onnx", [2]));
        var store = new SpeakerModelStore(temporary.Path, catalog: [model, voice]);
        foreach (var package in new[] { model, voice })
        {
            var directory = Path.Combine(store.DirectoryPath, package.Id);
            Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(Path.Combine(directory, package.Files[0].Name), package == model ? [1] : [2]);
        }
        await store.ActivateAsync(voice, CancellationToken.None);
        using var running = store.AcquireActive();
        Assert.True(File.Exists(running.SegmentationPath));
        Assert.True(File.Exists(running.EmbeddingPath));
        await Assert.ThrowsAsync<IOException>(() => store.RemoveAsync(voice, CancellationToken.None));
    }

    [Fact]
    public async Task DamagedWeightsCannotBeActivatedOrPassedToNativeInference()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var first = new SpeakerModelPackage(SpeakerModelKind.SEGMENTATION, "first", "First", FileSpec("model.onnx", [1]));
        var embedding = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "embedding", "Embedding", FileSpec("spk.onnx", [2]));
        var store = new SpeakerModelStore(temporary.Path, catalog: [first, embedding]);
        await ImportAsync(store, first, temporary.Path, [1]);
        await ImportAsync(store, embedding, temporary.Path, [2]);
        await File.WriteAllBytesAsync(Path.Combine(store.DirectoryPath, first.Id, "model.onnx"), [9]);
        Assert.Throws<InvalidDataException>(() => store.AcquireActive(false));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ActivateAsync(first, CancellationToken.None));
        await ImportAsync(store, first, temporary.Path, [1]);
        using var repaired = store.AcquireActive(false);
        Assert.True(File.Exists(repaired.SegmentationPath));
    }

    private static SpeakerModelFile FileSpec(string name, byte[] bytes) => new(name, "https://example.test/" + name,
        bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));

    private static async Task ImportAsync(SpeakerModelStore store, SpeakerModelPackage model, string root, byte[] bytes)
    {
        var path = Path.Combine(root, "import-" + model.Id + ".onnx");
        await File.WriteAllBytesAsync(path, bytes);
        await store.ImportAsync(model, [path], null, CancellationToken.None);
    }
}

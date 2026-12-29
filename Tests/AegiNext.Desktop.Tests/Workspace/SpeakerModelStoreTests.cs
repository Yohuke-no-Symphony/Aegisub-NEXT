using System.Net;
using System.Security.Cryptography;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Tests.Updates;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerModelStoreTests
{
    [Fact]
    public async Task ApplicationWeightsIgnoreOldSelectionsAndDoNotOverwriteThem()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var files = Path.Combine(root.Path, "models-app");
        var package = new SpeakerModelPackage(SpeakerModelKind.SEGMENTATION, "nemotron3", "Nemotron 3",
            FileSpec("offline.onnx", [1, 2, 3])) { InApplicationDirectory = true };
        var store = new SpeakerModelStore(root.Path, catalog: [package], applicationModelsDirectory: files);
        Directory.CreateDirectory(store.DirectoryPath);
        var selection = Path.Combine(store.DirectoryPath, "active-segmentation");
        await File.WriteAllTextAsync(selection, "retired-segmentation");
        Assert.Null(store.ReadActive(SpeakerModelKind.SEGMENTATION));
        await ImportAsync(store, package, root.Path, [1, 2, 3]);
        Assert.Same(package, store.ReadActive(SpeakerModelKind.SEGMENTATION));
        Assert.Equal("retired-segmentation", await File.ReadAllTextAsync(selection));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RemoveAsync(package, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ActivateAsync(package, default));
        Assert.True(File.Exists(Path.Combine(files, package.Id, "offline.onnx")));
    }

    [Fact]
    public async Task ApplicationPairRepairKeepsNoticesAndRollsBackIfTheSecondPathIsBlocked()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var files = Path.Combine(root.Path, "models-app");
        var package = new SpeakerModelPackage(SpeakerModelKind.OVERLAP, "sond", "SOND",
            FileSpec("sond.onnx", [1, 2]), FileSpec("sv.onnx", [3])) { InApplicationDirectory = true };
        var store = new SpeakerModelStore(root.Path, catalog: [package], applicationModelsDirectory: files);
        var target = Directory.CreateDirectory(Path.Combine(files, package.Id)).FullName;
        var notice = Path.Combine(target, "NOTICE.txt");
        var first = Path.Combine(target, "sond.onnx");
        await File.WriteAllTextAsync(notice, "license");
        await File.WriteAllBytesAsync(first, [9]);
        var blocked = Directory.CreateDirectory(Path.Combine(target, "sv.onnx"));
        var network = Path.Combine(root.Path, "network");
        var encoder = Path.Combine(root.Path, "encoder");
        await File.WriteAllBytesAsync(network, [1, 2]);
        await File.WriteAllBytesAsync(encoder, [3]);
        Assert.False(store.IsInstalled(package));
        await Assert.ThrowsAnyAsync<IOException>(() => store.ImportAsync(package, [encoder, network], null, default));
        Assert.Equal(new byte[] { 9 }, await File.ReadAllBytesAsync(first));
        blocked.MoveTo(Path.Combine(root.Path, "unblocked"));
        await store.ImportAsync(package, [network, encoder], null, default);
        Assert.True(store.IsInstalled(package));
        Assert.Equal("license", await File.ReadAllTextAsync(notice));
        Assert.Empty(Directory.EnumerateDirectories(files, ".temporary-*"));
    }

    [Fact]
    public async Task InstalledSelectionsPersistAndRunningTasksKeepTheirFiles()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var first = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "first", "First", FileSpec("a.onnx", [1]));
        var second = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "second", "Second", FileSpec("b.onnx", [2]));
        var extraction = new SpeakerModelPackage(SpeakerModelKind.EXTRACTION, "voxlock", "VoxLock",
            FileSpec("enroll.onnx", [4, 5]), FileSpec("extract.onnx", [6, 7, 8]));
        SpeakerModelPackage[] catalog = [first, second, extraction];
        var store = new SpeakerModelStore(temporary.Path, catalog: catalog);
        var otherWindow = new SpeakerModelStore(temporary.Path, catalog: catalog);
        await ImportAsync(store, first, temporary.Path, [1]);
        await ImportAsync(store, second, temporary.Path, [2]);
        Assert.Null(store.TryAcquireExtraction(default));
        var extract = Path.Combine(temporary.Path, "local-extract.onnx");
        var enroll = Path.Combine(temporary.Path, "local-enroll.onnx");
        await File.WriteAllBytesAsync(extract, [6, 7, 8]);
        await File.WriteAllBytesAsync(enroll, [4, 5]);
        await store.ImportAsync(extraction, [extract, enroll], null, CancellationToken.None);

        using (var running = store.AcquireEmbedding(first, default))
        {
            Assert.EndsWith("a.onnx", running.Path, StringComparison.Ordinal);
            await otherWindow.RemoveAsync(extraction, CancellationToken.None);
            await store.ImportAsync(extraction, [extract, enroll], null, CancellationToken.None);
            using var vox = store.TryAcquireExtraction(default);
            Assert.NotNull(vox);
            Assert.Equal(new byte[] { 4, 5 }, await File.ReadAllBytesAsync(vox.Enrollment.Path));
            Assert.Equal(new byte[] { 6, 7, 8 }, await File.ReadAllBytesAsync(vox.ChunkPath));
            await Assert.ThrowsAsync<IOException>(() => otherWindow.RemoveAsync(extraction, default));
            await ImportAsync(otherWindow, first, temporary.Path, [1]);
            await otherWindow.ActivateAsync(second, CancellationToken.None);
            using var next = otherWindow.AcquireEmbedding(store.ReadActive(SpeakerModelKind.EMBEDDING)!, default);
            Assert.EndsWith("b.onnx", next.Path, StringComparison.Ordinal);
            await Assert.ThrowsAsync<IOException>(() => otherWindow.RemoveAsync(first, CancellationToken.None));
            Assert.True(File.Exists(running.Path));
        }
        await otherWindow.RemoveAsync(second, CancellationToken.None);
        Assert.Same(first, store.ReadActive(SpeakerModelKind.EMBEDDING));
        await otherWindow.RemoveAsync(extraction, CancellationToken.None);
        Assert.Null(store.TryAcquireExtraction(default));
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
        var voice = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "voices", "Voices", FileSpec("voice.onnx", [2]));
        var store = new SpeakerModelStore(temporary.Path, catalog: [voice]);
        var directory = Directory.CreateDirectory(Path.Combine(store.DirectoryPath, voice.Id));
        await File.WriteAllBytesAsync(Path.Combine(directory.FullName, voice.Files[0].Name), [2]);
        await store.ActivateAsync(voice, CancellationToken.None);
        using var running = store.AcquireEmbedding(voice, default);
        Assert.True(File.Exists(running.Path));
        await Assert.ThrowsAsync<IOException>(() => store.RemoveAsync(voice, CancellationToken.None));
    }

    [Fact]
    public async Task DamagedWeightsCannotBeActivatedOrPassedToNativeInference()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var first = new SpeakerModelPackage(SpeakerModelKind.EMBEDDING, "first", "First", FileSpec("model.onnx", [1]));
        var store = new SpeakerModelStore(temporary.Path, catalog: [first]);
        await ImportAsync(store, first, temporary.Path, [1]);
        await File.WriteAllBytesAsync(Path.Combine(store.DirectoryPath, first.Id, "model.onnx"), [9]);
        Assert.Throws<InvalidDataException>(() => store.AcquireEmbedding(first, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ActivateAsync(first, CancellationToken.None));
        await ImportAsync(store, first, temporary.Path, [1]);
        using var repaired = store.AcquireEmbedding(first, default);
        Assert.True(File.Exists(repaired.Path));
    }

    [Fact]
    public void AnalysisRequiresBothOverlapWeightsAndTheOfflineModelEvenAfterSuccessfulValidation()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var nemotron = SpeakerModelCatalog.Nemotron;
        var sond = SpeakerModelCatalog.Sond;
        var folder = Directory.CreateDirectory(Path.Combine(root.Path, nemotron.Id));
        Check("SpeechAnalysis.NemotronMissing", nemotron.Files[0].Name);
        WriteSize(folder, nemotron.Files[0]);
        Check("SpeechAnalysis.SondMissing", "sond.onnx, sv.onnx");
        var overlap = Directory.CreateDirectory(Path.Combine(root.Path, sond.Id));
        WriteSize(overlap, SpeakerModelCatalog.SondNetwork);
        Check("SpeechAnalysis.SondMissing", "sv.onnx");
        WriteSize(overlap, SpeakerModelCatalog.SondEncoder);
        SpeakerModelCatalog.RequireAnalysisWeights(root.Path, key => Localization.Get(key));
        File.WriteAllBytes(Path.Combine(overlap.FullName, "sond.onnx"), [1]);
        Check("SpeechAnalysis.SondMissing", "sond.onnx");
        File.Delete(Path.Combine(folder.FullName, nemotron.Files[0].Name));
        Check("SpeechAnalysis.NemotronMissing", nemotron.Files[0].Name);

        static void WriteSize(DirectoryInfo directory, SpeakerModelFile file)
        {
            using var output = File.Create(Path.Combine(directory.FullName, file.Name));
            output.SetLength(file.Length);
        }

        void Check(string key, string files)
        {
            var error = Assert.Throws<InvalidOperationException>(() => SpeakerModelCatalog.RequireAnalysisWeights(root.Path, key => Localization.Get(key)));
            Assert.Equal(Localization.Format(key, files), error.Message);
            Assert.Contains(files, error.Message);
        }
    }

    [Fact]
    public void NemotronBlockClipsContextAndRetainsSimultaneousTracks()
    {
        const int hop = SpeakerNemotron.HOP;
        const int tracks = SpeakerNemotron.TRACKS;
        var logits = Enumerable.Repeat(-5f, 32 * tracks).ToArray();
        for (var frame = 0; frame < 32; frame++)
        {
            logits[frame * tracks] = 3;
            if (frame >= 8 && frame < 20)
            {
                logits[frame * tracks + 7] = 4;
            }
        }
        var intervals = NemotronActivity.Intervals(logits, -4 * hop, 0, 24 * hop);
        Assert.Equal([(0, 0L, 24L * hop), (7, 4L * hop, 16L * hop)],
            intervals.Select(i => (i.Speaker, i.StartSample, i.EndSample)).ToArray());
        Assert.Equal(2, SpeakerActivityMap.Split(intervals).Count(turn => turn.IsOverlap));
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

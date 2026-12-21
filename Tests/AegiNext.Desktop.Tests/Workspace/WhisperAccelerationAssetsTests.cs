using System.IO.Compression;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Tests.Updates;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class WhisperAccelerationAssetsTests
{
    [Theory]
    [InlineData("coreml", "ggml-small-encoder.mlmodelc")]
    [InlineData("vitisai", "ggml-small-q5_1-encoder-vitisai.rai")]
    [InlineData("openvino", "ggml-small-q5_1-encoder-openvino.xml")]
    public async Task CatalogUsesPinnedOfficialFilesAndProbesOffline(string variant, string target)
    {
        using var temp = new TemporaryWorkbenchDirectory();
        using var handler = new UpdateHttpMessageHandler((_, _) => throw new InvalidOperationException());
        using var client = new HttpClient(handler);
        var store = new McpSpeechModelStore(temp.Path, client);
        var model = McpSpeechModelCatalog.Default;
        var package = Assert.IsType<WhisperAccelerationPackage>(WhisperAccelerationPackage.Find(model, variant));
        Assert.Equal(target, package.TargetName);
        Assert.Equal("https", package.Source.Scheme);
        Assert.Matches("/resolve/[0-9a-f]{40}/", package.Source.AbsolutePath);
        Assert.Matches("^[0-9a-f]{64}$", package.Sha256);
        Assert.Null(WhisperAccelerationPackage.Find(model with { Sha256 = "different" }, variant));
        var capability = WhisperAccelerationAssets.GetCapability(store, model, variant);
        Assert.False(capability.IsAvailable);
        Assert.True(capability.CanInstall);
        Assert.False(await WhisperAccelerationAssets.VerifyAsync(store, model, variant, CancellationToken.None));
        Assert.Empty(handler.Requests);
        Assert.False(Directory.Exists(store.DirectoryPath));
    }

    [Fact]
    public async Task InvalidDigestDoesNotPublishAnEncoder()
    {
        using var temp = new TemporaryWorkbenchDirectory();
        using var handler = new UpdateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent([1, 2, 3]) }));
        using var client = new HttpClient(handler);
        var store = new McpSpeechModelStore(temp.Path, client);
        using (var staging = new McpMediaArtifactBatch(store.DirectoryPath))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadVerifiedAsync(new("https://example.org/test"),
                staging.Stage("weights.bin"), 3, new string('0', 64), null, CancellationToken.None));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(store.DirectoryPath));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("weights/../../escape")]
    [InlineData("weights/../model.mil")]
    [InlineData("weights/absolute:stream")]
    public async Task ExtractionRejectsAmbiguousPaths(string relativePath)
    {
        using var temp = new TemporaryWorkbenchDirectory();
        var archive = Path.Combine(temp.Path, "encoder.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            zip.CreateEntry("tiny.mlmodelc/" + relativePath);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            WhisperAccelerationAssets.ExtractAsync(archive, Path.Combine(temp.Path, "tiny.mlmodelc"), CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(temp.Path, "escape")));
    }

    [Fact]
    public async Task CoreMLContentsAreCheckedAfterExtraction()
    {
        using var temp = new TemporaryWorkbenchDirectory();
        var store = new McpSpeechModelStore(temp.Path);
        Directory.CreateDirectory(store.DirectoryPath);
        var model = McpSpeechModelCatalog.Default;
        var package = WhisperAccelerationPackage.Find(model, "coreml")!;
        var archive = Path.Combine(temp.Path, "tiny.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "coremldata.bin", "weights/weight.bin", "model.mil" })
            {
                await using var stream = zip.CreateEntry(package.TargetName + "/" + name).Open();
                stream.WriteByte(1);
            }
        }
        var path = Path.Combine(store.DirectoryPath, package.TargetName);
        await WhisperAccelerationAssets.ExtractAsync(archive, path, CancellationToken.None);
        await WhisperAccelerationAssets.WriteReceiptAsync(path, package, CancellationToken.None);
        Assert.True(await WhisperAccelerationAssets.VerifyAsync(store, model, "coreml", CancellationToken.None));
        await File.WriteAllBytesAsync(Path.Combine(path, "weights/weight.bin"), [2]);
        Assert.False(await WhisperAccelerationAssets.VerifyAsync(store, model, "coreml", CancellationToken.None));
    }
}

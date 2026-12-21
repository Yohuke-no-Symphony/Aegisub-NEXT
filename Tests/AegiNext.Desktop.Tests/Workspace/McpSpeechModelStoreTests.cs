using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Tests.Updates;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class McpSpeechModelStoreTests
{
    [Theory]
    [InlineData("auto")]
    [InlineData("cpu")]
    [InlineData("gpu")]
    [InlineData("npu")]
    [InlineData("coreml")]
    public async Task ComputePreferencePersistsIndependentlyOfAvailableDevices(string value)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var store = new McpSpeechModelStore(temporary.Path);
        var mode = Enum.Parse<McpSpeechComputeMode>(value, ignoreCase: true);

        await store.SaveComputeModeAsync(mode, CancellationToken.None);

        Assert.Equal(value, await File.ReadAllTextAsync(Path.Combine(store.DirectoryPath, "compute-mode")));
        Assert.Equal(mode, new McpSpeechModelStore(temporary.Path).ReadComputeMode());
    }

    [Fact]
    public async Task InvalidComputeModeUsesAutomaticAndCanceledSaveKeepsThePreviousMode()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var store = new McpSpeechModelStore(temporary.Path);
        Assert.Equal(McpSpeechComputeMode.AUTO, store.ReadComputeMode());
        Directory.CreateDirectory(store.DirectoryPath);
        await File.WriteAllTextAsync(Path.Combine(store.DirectoryPath, "compute-mode"), "unknown");
        Assert.Equal(McpSpeechComputeMode.AUTO, store.ReadComputeMode());
        await store.SaveComputeModeAsync(McpSpeechComputeMode.CPU, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveComputeModeAsync(McpSpeechComputeMode.GPU, cancellation.Token));

        Assert.Equal(McpSpeechComputeMode.CPU, new McpSpeechModelStore(temporary.Path).ReadComputeMode());
        Assert.Equal(McpSpeechModelCatalog.Default, store.ReadActiveModel());
        Assert.Single(Directory.EnumerateFiles(store.DirectoryPath));
    }

    [Fact]
    public void CatalogKeepsTheLegacyFileAndContainsVerifiedMultilingualAndEnglishChoices()
    {
        var models = McpSpeechModelCatalog.Models;
        Assert.Equal("ggml-small-q5_1.bin", McpSpeechModelCatalog.Default.FileName);
        Assert.Contains(models, model => model.Id == "large-v3-turbo-q5_0" && model.Featured && !model.EnglishOnly);
        Assert.Contains(models, model => model.Id == "large-v3" && model.ByteLength > int.MaxValue);
        Assert.Contains(models, model => model.Id == "medium.en-q8_0" && model.EnglishOnly && !model.Featured);
        Assert.Equal(models.Count, models.Select(model => model.Id).Distinct().Count());
        Assert.All(models, model => Assert.Same(model, McpSpeechModelCatalog.Match(model.ByteLength, model.Sha256)));
    }

    [Fact]
    public async Task IncompleteDownloadDoesNotReplaceTheActiveSelectionOrLeaveStagingFiles()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var replacement = Assert.IsType<McpSpeechModel>(McpSpeechModelCatalog.Find("tiny-q5_1"));
        using var handler = new UpdateHttpMessageHandler((_, _) =>
        {
            var content = new ByteArrayContent([1, 2, 3]);
            content.Headers.ContentLength = replacement.ByteLength;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var client = new HttpClient(handler);
        var store = new McpSpeechModelStore(temporary.Path, client);
        var original = McpSpeechModelCatalog.Default;
        Directory.CreateDirectory(store.DirectoryPath);
        await File.WriteAllTextAsync(Path.Combine(store.DirectoryPath, "active-model"), original.Id);
        await File.WriteAllTextAsync(store.GetPath(original), "original");

        await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadAsync(replacement, null, CancellationToken.None));

        Assert.Equal(McpSpeechModelCatalog.GetDownloadUri(replacement), Assert.Single(handler.Requests));
        Assert.Equal(original, new McpSpeechModelStore(temporary.Path).ReadActiveModel());
        Assert.Equal("original", await File.ReadAllTextAsync(store.GetPath(original)));
        Assert.False(store.IsPresent(replacement));
        Assert.Empty(Directory.EnumerateDirectories(store.DirectoryPath));
    }

    [Fact]
    public async Task CanceledDownloadLeavesTheLegacySelectionInPlace()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new UpdateHttpMessageHandler(async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(HttpStatusCode.OK);
        });
        using var client = new HttpClient(handler);
        var store = new McpSpeechModelStore(temporary.Path, client);
        var replacement = Assert.IsType<McpSpeechModel>(McpSpeechModelCatalog.Find("medium-q5_0"));

        var download = store.DownloadAsync(replacement, null, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        Assert.Equal(McpSpeechModelCatalog.Default, store.ReadActiveModel());
        Assert.False(Directory.Exists(store.DirectoryPath));
    }

    [Fact]
    public async Task ReimportReportsTransferredBytesAndKeepsTheActiveSelection()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var store = new McpSpeechModelStore(temporary.Path);
        Directory.CreateDirectory(store.DirectoryPath);
        var active = McpSpeechModelCatalog.Default;
        await File.WriteAllTextAsync(store.GetPath(active), "legacy");
        var sourcePath = Path.Combine(temporary.Path, "import.bin");
        var content = new byte[512 * 1024];
        BinaryPrimitives.WriteUInt32LittleEndian(content, 0x67676d6c);
        await File.WriteAllBytesAsync(sourcePath, content);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var imported = new McpSpeechModel(McpSpeechModel.LOCAL_PREFIX + hash, "Imported model", content.Length, hash);
        await File.WriteAllBytesAsync(store.GetPath(imported), content);
        await File.WriteAllBytesAsync(Path.Combine(store.DirectoryPath, imported.Id + ".json"),
            JsonSerializer.SerializeToUtf8Bytes(imported, McpJson.Options));
        var completed = new TaskCompletionSource<McpSpeechTransferProgress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new Progress<McpSpeechTransferProgress>(sample =>
        {
            if (sample.BytesTransferred == sample.TotalBytes)
            {
                completed.TrySetResult(sample);
            }
        });

        Assert.Equal(imported, await store.ImportAsync(sourcePath, progress, CancellationToken.None));
        var transfer = await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(content.LongLength, transfer.BytesTransferred);
        Assert.Equal(content.LongLength, transfer.TotalBytes);
        Assert.Equal(100, transfer.Percent);
        Assert.True(double.IsFinite(transfer.BytesPerSecond) && transfer.BytesPerSecond > 0);
        Assert.Equal(active, store.ReadActiveModel());
        Assert.False(File.Exists(Path.Combine(store.DirectoryPath, "active-model")));
    }

    [Fact]
    public async Task UninstallingTheLegacyActiveModelKeepsOtherFilesAndDisablesFallback()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var store = new McpSpeechModelStore(temporary.Path);
        var active = McpSpeechModelCatalog.Default;
        var other = McpSpeechModelCatalog.Models[0];
        Directory.CreateDirectory(store.DirectoryPath);
        var unrelated = Path.Combine(store.DirectoryPath, "user-model.bin");
        await File.WriteAllTextAsync(store.GetPath(active), "legacy");
        await File.WriteAllTextAsync(store.GetPath(other), "other model");
        await File.WriteAllTextAsync(unrelated, "unmanaged");
        Assert.Equal(active, store.ReadActiveModel());

        await store.UninstallAsync(active, CancellationToken.None);

        Assert.False(store.IsPresent(active));
        Assert.Equal("other model", await File.ReadAllTextAsync(store.GetPath(other)));
        Assert.Equal("unmanaged", await File.ReadAllTextAsync(unrelated));
        Assert.Equal(0, new FileInfo(Path.Combine(store.DirectoryPath, "active-model")).Length);
        await File.WriteAllTextAsync(store.GetPath(active), "reinstalled");
        Assert.Null(store.ReadActiveModel());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteFailureRestoresTheSelectionAndLocalModelMetadata(bool imported)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var store = new McpSpeechModelStore(temporary.Path);
        var hash = new string('a', 64);
        var active = imported
            ? new McpSpeechModel(McpSpeechModel.LOCAL_PREFIX + hash, "Imported model", 5, hash)
            : McpSpeechModelCatalog.Default;
        var selectionPath = Path.Combine(store.DirectoryPath, "active-model");
        Directory.CreateDirectory(store.GetPath(active));
        if (imported)
        {
            var metadata = JsonSerializer.SerializeToUtf8Bytes(active, McpJson.Options);
            await File.WriteAllBytesAsync(Path.Combine(store.DirectoryPath, active.Id + ".json"), metadata);
            await File.WriteAllTextAsync(selectionPath, active.Id);
        }

        var error = await Record.ExceptionAsync(() => store.UninstallAsync(active, CancellationToken.None));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal(active, store.ReadActiveModel());
        Assert.Equal(imported, File.Exists(selectionPath));
        Assert.True(Directory.Exists(store.GetPath(active)));
    }
}

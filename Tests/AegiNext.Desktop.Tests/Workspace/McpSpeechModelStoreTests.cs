using System.Net;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Tests.Updates;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class McpSpeechModelStoreTests
{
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
}

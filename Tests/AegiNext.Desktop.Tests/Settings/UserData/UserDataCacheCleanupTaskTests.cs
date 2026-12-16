using AegiNext.Application.Tasks;
using AegiNext.Desktop.Rendering;
using AegiNext.Desktop.Settings.UserData;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Tests.Settings.UserData;

public sealed class UserDataCacheCleanupTaskTests
{
    [Fact]
    public async Task ClearAllReportsActualBytesAndLeavesBlockedCacheAvailableForRetry()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var tasks = new AegiTaskService();
        var fonts = Directory.CreateDirectory(FontNamePreviewCache.GetDirectoryPath(root.Path)).FullName;
        var voices = Directory.CreateDirectory(SpeakerEmbeddingCache.GetDirectoryPath(root.Path)).FullName;
        await using var previews = new FontNamePreviewCache(fonts, new FontNamePreviewTestRenderer());
        await using var embeddings = new SpeakerEmbeddingCache(root.Path);
        var digest = new string('a', 64);
        var preview = Path.Combine(fonts, digest + ".afnp");
        var embedding = Path.Combine(voices, digest + ".aemb");
        await File.WriteAllBytesAsync(preview, new byte[123]);
        await File.WriteAllBytesAsync(embedding, new byte[456]);
        var snapshot = UserDataUsageScanner.Scan(root.Path, default);
        var blocked = Directory.CreateDirectory(Path.Combine(voices, ".generation"));
        var result = await tasks.Submit(new UserDataCacheCleanupTask(root.Path, previews, embeddings,
            UserDataCacheKind.ALL, snapshot)).Completion;
        Assert.Equal((123L, 1), result);
        Assert.False(File.Exists(preview));
        Assert.True(File.Exists(embedding));
        var remaining = UserDataUsageScanner.Scan(root.Path, default);
        Assert.Equal(456, remaining.CacheBytes);
        blocked.Delete();
        var retry = await tasks.Submit(new UserDataCacheCleanupTask(root.Path, previews, embeddings,
            UserDataCacheKind.SPEAKER_EMBEDDINGS, remaining)).Completion;
        Assert.Equal((456L, 0), retry);
        Assert.Equal(0, UserDataUsageScanner.Scan(root.Path, default).CacheBytes);
    }
}

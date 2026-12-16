using AegiNext.Desktop.Settings.UserData;

namespace AegiNext.Desktop.Tests.Settings.UserData;

public sealed class UserDataUsageScannerTests
{
    [Fact]
    public void ScanCountsEveryFileOnceAndOnlyOffersOwnedPreviewsForCleanup()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var key = new string('A', 64) + ".afnp";
        void Add(string name, int length)
        {
            var path = Path.Combine(root.Path, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[length]);
        }

        Add("preferences.json", 10);
        Add("layouts.json", 11);
        Add("mcp/clients.json", 12);
        Add("recent-projects.json", 13);
        Add("config.user.json", 14);
        Add("effect-library/voices/voice.wav", 25);
        Add("export-presets.aegiexports", 20);
        Add("speakers/legacy/voice.wav", 2);
        Add("fonts/custom.font", 30);
        Add("models/whisper/model.bin", 41);
        Add("models/sherpa-onnx/active/model.onnx", 42);
        Add("automation/artifacts/session/audio.wav", 50);
        Add("logs/debug.log", 60);
        Add(".settings-restore/backups/entry/preferences.json", 2);
        Add("layouts.json.corrupt-20260301", 3);
        Add("effect-library.legacy-123/manifest.json", 4);
        Add("caches/fonts/v1/" + key, 70);
        Add("caches/fonts/v1/bogus.afnp", 1);
        Add("caches/fonts/v1/" + key + ".tmp", 2);
        Add("caches/fonts/v1/sub/" + key, 3);
        Add("caches/fonts/v2/" + key, 4);
        Add("caches/audio/identity/index.bin", 5);
        Add("unrecognized/preferences.json", 6);
        Add(".hidden", 7);
        Add("empty", 0);

        var snapshot = UserDataUsageScanner.Scan(root.Path, CancellationToken.None);

        Assert.False(snapshot.IsIncomplete);
        Assert.Equal(60, snapshot.Bytes[UserDataCategory.SETTINGS]);
        Assert.Equal(47, snapshot.Bytes[UserDataCategory.LIBRARY]);
        Assert.Equal(30, snapshot.Bytes[UserDataCategory.FONTS]);
        Assert.Equal(83, snapshot.Bytes[UserDataCategory.SPEECH_MODELS]);
        Assert.Equal(50, snapshot.Bytes[UserDataCategory.AUTOMATION]);
        Assert.Equal(69, snapshot.Bytes[UserDataCategory.LOGS_AND_BACKUPS]);
        Assert.Equal(70, snapshot.CacheBytes);
        Assert.Equal(28, snapshot.Bytes[UserDataCategory.OTHER]);
        Assert.Equal(437, snapshot.TotalBytes);
    }

    [Fact]
    public void BothManagedCachesHaveCountsAndSizesWithoutDoubleCountingModelsOrRecordings()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var key = new string('a', 64);
        void Add(string name, int length)
        {
            var path = Path.Combine(root.Path, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[length]);
        }

        Add($"caches/fonts/v1/{key}.afnp", 27);
        Add($"caches/speaker-embeddings/v1/{key}.aemb", 31);
        Add($"caches/speaker-embeddings/v1/{new string('b', 64)}.aemb", 39);
        Add("caches/speaker-embeddings/v1/unknown.aemb", 4);
        Add($"caches/speaker-embeddings/v1/{key}.aemb.tmp", 5);
        Add($"caches/speaker-embeddings/v2/{key}.aemb", 6);
        Add($"caches/speaker-embeddings/v1/nested/{key}.aemb", 7);
        Add($"effect-library/voice-models/{key}.aevm", 100);
        Add($"effect-library/voices/{key}.wav", 200);
        Add("models/sherpa-onnx/active/embedding.onnx", 300);

        var snapshot = UserDataUsageScanner.Scan(root.Path, default);
        Assert.Equal((27L, 1), snapshot.FontPreviews);
        Assert.Equal((70L, 2), snapshot.SpeakerEmbeddings);
        Assert.Equal(97, snapshot.CacheBytes);
        Assert.Equal(300, snapshot.Bytes[UserDataCategory.LIBRARY]);
        Assert.Equal(300, snapshot.Bytes[UserDataCategory.SPEECH_MODELS]);
        Assert.Equal(22, snapshot.Bytes[UserDataCategory.OTHER]);
        Assert.Equal(719, snapshot.TotalBytes);
    }

    [Fact]
    public void MissingRootDoesNotGetCreatedAndCancellationIsHonored()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var missing = Path.Combine(root.Path, "profile");
        var snapshot = UserDataUsageScanner.Scan(missing, CancellationToken.None);
        Assert.Equal(0, snapshot.TotalBytes);
        Assert.Equal(0, snapshot.CacheBytes);
        Assert.False(snapshot.IsIncomplete);
        Assert.False(Directory.Exists(missing));
        Assert.Throws<OperationCanceledException>(() => UserDataUsageScanner.Scan(missing, new(true)));
    }

    [Fact]
    public void DirectoryAndFileLinksDoNotCountTheirTargets()
    {
        using var root = new TemporaryWorkbenchDirectory();
        using var outside = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(outside.Path, "sample");
        File.WriteAllBytes(path, new byte[40]);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(root.Path, "caches"), outside.Path);
            File.CreateSymbolicLink(Path.Combine(root.Path, "example"), path);
            Directory.CreateSymbolicLink(Path.Combine(root.Path, "loop"), root.Path);
        }
        catch (Exception error) when (OperatingSystem.IsWindows() && error is IOException or UnauthorizedAccessException)
        {
            return;
        }

        File.WriteAllBytes(Path.Combine(root.Path, "preferences.json"), new byte[3]);
        var snapshot = UserDataUsageScanner.Scan(root.Path, CancellationToken.None);

        Assert.Equal(3, snapshot.TotalBytes);
        Assert.Equal(0, snapshot.CacheBytes);
    }
}

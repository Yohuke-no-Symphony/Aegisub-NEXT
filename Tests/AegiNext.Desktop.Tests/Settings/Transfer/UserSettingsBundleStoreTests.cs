using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Tests.Settings.Transfer;

/// <summary>Verify the complete round-trip process and strict, bounded ZIP retrieval of versioned user settings packages.</summary>
[Collection("Workspace session")]
public sealed class UserSettingsBundleStoreTests
{
    private static readonly string[] archiveFileNames =
    [
        "layouts.json", "manifest.json", "preferences.json", "subtitle-color-tags.json"
    ];

    /// <summary>The officially set and named layout presets are fully compatible with the current set of package formats.</summary>
    [Fact]
    public async Task CompleteBundleRoundTripsThroughMemoryAndAtomicFile()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var bundle = UserSettingsTransferTestData.CreateBundle();
        var bytes = UserSettingsBundleStore.Serialize(bundle);
        var entries = UserSettingsTransferTestData.ReadArchive(bytes);

        Assert.Equal(4, entries.Count);
        Assert.Equal(6, UserSettingsBundleStore.CURRENT_VERSION);
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, JsonNode.Parse(entries["manifest.json"])!["version"]!.GetValue<int>());
        Assert.Equal(archiveFileNames,
            entries.Keys.Order(StringComparer.Ordinal).ToArray());
        UserSettingsTransferTestData.AssertBundleEqual(bundle, UserSettingsBundleStore.Deserialize(bytes));
        var path = Path.Combine(directory.Path, "settings.aegisettings");
        await UserSettingsBundleStore.SaveAsync(bundle, path);
        UserSettingsTransferTestData.AssertBundleEqual(bundle, await UserSettingsBundleStore.LoadAsync(path));
        Assert.Single(Directory.GetFiles(directory.Path));
    }

    /// <summary>The old configuration package retains the original version of the file. Manual loading does not generate any effect materials.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void LegacySettingsPreserveSourceVersionAndOnlyReturnSettings(int version)
    {
        var imported = UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.CreateLegacyArchive(version));

        Assert.Equal(version, imported.SourceVersion);
        Assert.Equal(version == 1, imported.ColorTags is null);
        Assert.Equal("zh-CN", imported.Preferences.Language);
        Assert.DoesNotContain("subtitle-styles.aegistyles", UserSettingsBundleStore.SerializeFiles(imported).Keys);
        Assert.DoesNotContain("effect-scripts.json", UserSettingsBundleStore.SerializeFiles(imported).Keys);
        Assert.DoesNotContain("export-presets.aegiexports", UserSettingsBundleStore.SerializeFiles(imported).Keys);
        Assert.Equal(version >= 4, imported.Mcp is not null);
        Assert.Single(imported.Layouts.Presets);
    }

    [Fact]
    public void DefaultBundleContainsEmptyPersonalLibraries()
    {
        var bundle = UserSettingsBundleStore.Deserialize(UserSettingsBundleStore.Serialize(new()));

        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, bundle.SourceVersion);
        Assert.DoesNotContain("export-presets.aegiexports", UserSettingsBundleStore.SerializeFiles(bundle).Keys);
        Assert.NotNull(bundle.ColorTags);
        Assert.Empty(bundle.ColorTags.Tags);
        Assert.Empty(bundle.Layouts.Presets);
    }

    /// <summary>Lists with unknown, duplicate, missing, or non-integer versions will be rejected as invalid packages.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"version\":4}")]
    [InlineData("{\"version\":\"1\"}")]
    [InlineData("{\"version\":true}")]
    [InlineData("{\"version\":1,\"version\":1}")]
    [InlineData("{\"version\":1,\"other\":0}")]
    public void InvalidManifestIsRejected(string manifest)
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        entries["manifest.json"] = Encoding.UTF8.GetBytes(manifest);

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(entries)));
    }

    /// <summary>Illegal UTF-8 lists do not reveal the types of decoding errors that occur.</summary>
    [Fact]
    public void InvalidUtf8ManifestReturnsControlledFormatError()
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        entries["manifest.json"] = [0xFF];

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(entries)));
    }

    /// <summary>The entry name must match exactly. Any paths or entries with unknown case sensitivity cannot be used as configuration values.</summary>
    [Theory]
    [InlineData("../preferences.json")]
    [InlineData("preferences.json/")]
    [InlineData("folder/preferences.json")]
    [InlineData("PREFERENCES.JSON")]
    [InlineData("C:\\preferences.json")]
    public void UnknownAndPathEntriesAreRejected(string name)
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        var preferences = entries["preferences.json"];
        entries.Remove("preferences.json");
        entries[name] = preferences;

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(entries)));
    }

    /// <summary>Repetitive or missing configuration entries cannot form a complete set of settings.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateAndMissingEntriesAreRejected(bool duplicate)
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        var altered = duplicate ? entries.Concat([new("preferences.json", entries["preferences.json"])]) :
            entries.Where(value => value.Key != "preferences.json");

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(altered)));
    }

    /// <summary>If any part of the document is incomplete, the entire package should be rejected. No partial settings will be accepted.</summary>
    [Theory]
    [InlineData("preferences.json")]
    [InlineData("export-presets.aegiexports")]
    [InlineData("layouts.json")]
    [InlineData("subtitle-color-tags.json")]
    public void IncompleteComponentRejectsEntireBundle(string name)
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        entries[name] = "{}"u8.ToArray();

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(entries)));
    }

    /// <summary>The old versions of the packages have been resequenced to match the current version. In cases where tags are missing, it is still recommended to keep the local libraries intact.</summary>
    [Fact]
    public void VersionOneBundleRetainsMissingTagLibraryAcrossReserialization()
    {
        var legacy = UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.CreateLegacyArchive(1));
        var restaged = UserSettingsBundleStore.Serialize(legacy);
        var restagedEntries = UserSettingsTransferTestData.ReadArchive(restaged);

        Assert.Null(legacy.ColorTags);
        Assert.Equal(1, legacy.SourceVersion);
        Assert.Null(UserSettingsBundleStore.Deserialize(restaged).ColorTags);
        Assert.False(restagedEntries.ContainsKey("subtitle-color-tags.json"));
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, JsonNode.Parse(restagedEntries["manifest.json"])!["version"]!.GetValue<int>());
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, UserSettingsBundleStore.Deserialize(restaged).SourceVersion);
        Assert.False(UserSettingsBundleStore.SerializeFiles(legacy).ContainsKey("subtitle-color-tags.json"));
    }

    /// <summary>Each version only accepts the complete set of files as stated for that version.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyManifestVersionRequiresItsExactFileSet(int version)
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsTransferTestData.CreateLegacyArchive(version));
        entries.Remove("effect-scripts.json");

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(entries)));
    }

    /// <summary>High-compression entries still adhere to the capacity limitations after decompression, even if the directory indicates a smaller size.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpandedEntryBudgetIsEnforcedBeyondDeclaredLength(bool forgedLength)
    {
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        entries["preferences.json"] = new byte[65537];
        var bytes = UserSettingsTransferTestData.WriteArchive(entries);
        if (forgedLength)
        {
            RewriteDeclaredLength(bytes, "preferences.json", 1);
        }

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(bytes));
    }

    /// <summary>The oversized package was rejected before the stream reading process began. Saving has been canceled, and the existing files remain intact.</summary>
    [Fact]
    public async Task FileBudgetAndCancellationPreserveExistingDestination()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var large = Path.Combine(directory.Path, "large.aegisettings");
        using (var stream = File.Create(large))
        {
            stream.SetLength((long)UserSettingsBundleStore.MAXIMUM_FILE_BYTES + 1);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => UserSettingsBundleStore.LoadAsync(large));
        var path = Path.Combine(directory.Path, "unchanged.aegisettings");
        var original = "existing bytes"u8.ToArray();
        await File.WriteAllBytesAsync(path, original);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UserSettingsBundleStore.SaveAsync(new(), path, cancellation.Token));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    private static void RewriteDeclaredLength(byte[] bytes, string entryName, uint length)
    {
        for (var index = 0; index + 46 < bytes.Length; index++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index, 4)) != 0x02014B50)
            {
                continue;
            }
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(index + 28, 2));
            if (index + 46 + nameLength <= bytes.Length &&
                Encoding.UTF8.GetString(bytes, index + 46, nameLength) == entryName)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(index + 24, 4), length);
                return;
            }
        }
        throw new InvalidOperationException("Test archive entry was not found.");
    }
}

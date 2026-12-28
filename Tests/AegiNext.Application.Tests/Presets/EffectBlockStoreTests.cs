using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;

namespace AegiNext.Application.Tests.Presets;

public sealed class EffectBlockStoreTests
{
    [Fact]
    public async Task LibraryRefreshPreservesBlockOrderBindingsAndConcurrentStyleUpdates()
    {
        using var directory = new TemporaryProjectDirectory();
        using var first = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var second = new EffectLibraryRepository(first.DirectoryPath);
        var a = Block("A");
        var b = Block("B");
        await first.UpdateBlocksAsync(_ => [a, b]);
        await second.UpdateStylesAsync(styles => styles with { Presets = [new(Guid.NewGuid(), "Local", new())] });
        await first.RefreshAsync();
        await first.ReorderAsync(first.Snapshot.Revision, EffectLibraryItemKind.BLOCK, [b.Id, a.Id]);
        await second.LoadAsync();

        Assert.Equal([b.Id, a.Id], second.Snapshot.Blocks.Select(item => item.Id));
        Assert.Equal(EffectBlockStore.Serialize(a), EffectBlockStore.Serialize(second.Snapshot.Blocks[1]));
        Assert.Equal("Local", Assert.Single(second.Snapshot.Styles.Presets).Name);
        var revision = second.Snapshot.Revision;
        await second.UpdateBlocksAsync(blocks => blocks);
        Assert.Equal(revision, second.Snapshot.Revision);

        await second.UpdateBlocksAsync(_ => []);
        await first.RefreshAsync();
        Assert.Empty(first.Snapshot.Blocks);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(first.DirectoryPath, "blocks"), "*.aegiblock"));
        using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(first.ManifestPath));
        Assert.False(manifest.RootElement.TryGetProperty("blocks", out _));
        Assert.True(manifest.RootElement.GetProperty("version").GetInt32() < 7);
    }

    [Fact]
    public async Task DuplicateIdsAndCorruptEntriesPreserveTheCommittedSnapshot()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var block = Block("A");
        await repository.UpdateBlocksAsync(_ => [block]);
        var snapshot = repository.Snapshot;
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.UpdateBlocksAsync(items => items.Add(block)));
        var file = Assert.Single(Directory.GetFiles(Path.Combine(repository.DirectoryPath, "blocks"), "*.aegiblock"));
        await File.AppendAllTextAsync(file, " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync());
        Assert.Same(snapshot, repository.Snapshot);
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 6)]
    [InlineData(true, false, 7)]
    [InlineData(true, true, 7)]
    public void PackagesPreserveVoiceImportScopeAndUseTheExistingFormatWithoutBlocks(bool includeBlock, bool partial, int version)
    {
        var block = Block("Delay");
        var bytes = EffectLibraryPackageStore.Serialize(new()
        {
            Voices = [new(new() { Name = "Voice" }, []) { IsPartial = partial }],
            Blocks = includeBlock ? [block] : []
        });
        using var buffer = new MemoryStream(bytes);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        using var stream = archive.GetEntry("manifest.json")!.Open();
        using var manifest = JsonDocument.Parse(stream);
        Assert.Equal(version, manifest.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(includeBlock, manifest.RootElement.TryGetProperty("blocks", out _));
        var package = EffectLibraryPackageStore.Deserialize(bytes);
        Assert.Equal(partial, Assert.Single(package.Voices).IsPartial);
        if (includeBlock)
        {
            Assert.NotNull(archive.GetEntry($"blocks/{block.Id:N}.aegiblock"));
            Assert.Equal(EffectBlockStore.Serialize(block), EffectBlockStore.Serialize(Assert.Single(package.Blocks)));
        }
        else
        {
            Assert.Empty(package.Blocks);
        }
    }

    [Fact]
    public async Task FailedStandaloneExportPreservesOriginalAndMissingIdentityIsRejected()
    {
        using var directory = new TemporaryProjectDirectory();
        var file = Path.Combine(directory.Path, "delay.aegiblock");
        var block = Block("Original");
        await EffectBlockStore.WriteAsync(block, file);
        await Assert.ThrowsAsync<IOException>(() => EffectBlockStore.WriteAsync(Block("Other"), file,
            () => throw new IOException("Commit failed.")));
        var read = await EffectBlockStore.ReadAsync(file);
        Assert.Equal(block.Id, read.Id);
        Assert.Equal(Assert.Single(block.Ports), Assert.Single(read.Ports));
        Assert.Single(Directory.EnumerateFiles(directory.Path));
        var document = JsonNode.Parse(await File.ReadAllBytesAsync(file))!;
        document["block"]!.AsObject().Remove("id");
        await File.WriteAllTextAsync(file, document.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => EffectBlockStore.ReadAsync(file));
    }

    private static EffectBlock Block(string name)
    {
        var delay = new EffectDesignNode { Kind = "delay", Text = "delay 100ms" };
        return new()
        {
            Name = name,
            Color = "#443399",
            Nodes = [delay],
            Ports = [new() { Name = "Duration", NodeId = delay.Id, DefaultValue = "100ms" }]
        };
    }
}

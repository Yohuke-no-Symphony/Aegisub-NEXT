using System.Text.Json.Nodes;
using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignPackageTests
{
    [Fact]
    public async Task PortableWorkKeepsLocalEditsAndPinnedOriginalButNoPersonalPublicationOrUnrelatedVersions()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(Path.Combine(directory.Path, "empty"));
        var path = Path.Combine(directory.Path, "work.aegidesign");
        var inner = new BlockVersion { Name = "Inner", Nodes = [new() { Kind = "delay", Text = "delay 80ms" }] };
        var outer = new BlockVersion { Name = "Outer", Nodes = [EffectDesignBlocks.Instantiate(inner)] };
        var live = EffectDesignBlocks.Instantiate(outer);
        var edited = live with { Children = [live.Children[0] with { Children = [new() { Kind = "delay", Text = "delay 120ms" }] }] };
        var document = new EffectDesignDocument
        {
            Name = "Shared",
            PresetId = Guid.NewGuid(),
            Revision = Guid.NewGuid(),
            PublishedName = "private-name",
            PublishedSource = "private-source",
            Nodes = [edited],
            Versions = [outer, new() { Name = "Unrelated" }, inner]
        };
        await EffectDesignPackage.WriteAsync(path, document);
        var json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("Unrelated", json);
        Assert.DoesNotContain("private-", json);
        Assert.DoesNotContain(document.PresetId.Value.ToString(), json);

        var copy = await store.ResolveVersionsAsync(await EffectDesignPackage.ReadAsync(path));
        Assert.NotEqual(document.WorkId, copy.WorkId);
        Assert.NotEqual((await EffectDesignPackage.ReadAsync(path)).WorkId, copy.WorkId);
        Assert.Equal(Guid.Empty, copy.Revision);
        Assert.Null(copy.PresetId);
        Assert.Equal(2, copy.Versions.Length);
        Assert.Equal("delay 120ms", copy.Nodes[0].Children[0].Children[0].Text);
        Assert.Equal("delay 80ms", Assert.Single(copy.Versions, v => v.VersionId == inner.VersionId).Nodes[0].Text);
        await store.SaveAsync(copy);
        Assert.Empty(await store.ListVersionsAsync());
        await store.AddVersionAsync(inner, copy.Versions);
        Assert.Equal(inner.VersionId, Assert.Single(await store.ListVersionsAsync()).VersionId);
    }

    [Fact]
    public async Task PortableBlockIncludesOnlyRequiredDependenciesAndCanBeEditedWithoutTheSourceLibrary()
    {
        using var directory = new TemporaryProjectDirectory();
        var path = Path.Combine(directory.Path, "block.aegiblock");
        var child = new BlockVersion { Name = "Child", Nodes = [new() { Kind = "delay", Text = "delay 80ms" }] };
        var root = new BlockVersion { Name = "Root", Nodes = [EffectDesignBlocks.Instantiate(child)] };
        await EffectDesignPackage.WriteBlockAsync(path, root, [child, root, new() { Name = "Unrelated" }]);
        var imported = await EffectDesignPackage.ReadBlockAsync(path);
        Assert.Equal(root.VersionId, imported.Root.VersionId);
        Assert.Equal(child.VersionId, Assert.Single(imported.Versions).VersionId);
        var (document, version) = EffectDesignBlocks.Include(new(), imported.Root, imported.Versions);
        Assert.Equal(2, document.Versions.Length);
        Assert.Equal(root.VersionId, EffectDesignBlocks.Instantiate(version).VersionId);
        await Assert.ThrowsAsync<InvalidDataException>(() => EffectDesignPackage.ReadAsync(path));

        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        json["versions"] = new JsonArray();
        await File.WriteAllTextAsync(path, json.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => EffectDesignPackage.ReadBlockAsync(path));
    }

    [Fact]
    public async Task CancellationAndDanglingReferencesNeverReplaceAnExistingPackage()
    {
        using var directory = new TemporaryProjectDirectory();
        var path = Path.Combine(directory.Path, "existing.aegidesign");
        var document = new EffectDesignDocument { Name = "Initial" };
        await EffectDesignPackage.WriteAsync(path, document);
        var before = await File.ReadAllBytesAsync(path);
        var missing = new EffectDesignNode { Kind = "group", VersionId = Guid.NewGuid() };
        await Assert.ThrowsAsync<InvalidDataException>(() => EffectDesignPackage.WriteAsync(path, document with { Nodes = [missing] }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            EffectDesignPackage.WriteAsync(path, document with { Name = "New" }, new CancellationToken(true)));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }
}

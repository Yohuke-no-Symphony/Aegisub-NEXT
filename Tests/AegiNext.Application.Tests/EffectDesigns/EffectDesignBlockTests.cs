using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignBlockTests
{
    [Fact]
    public async Task LocalChangesStayAtOneInstanceAndCreatingAVersionRetainsOriginAndInputIdentity()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var delay = new EffectDesignNode { Kind = "delay", Text = "delay 80ms" };
        var port = new BlockPort { Name = "停顿", NodeId = delay.Id, DefaultValue = "80ms", Value = "80ms" };
        var original = await store.AddVersionAsync(new() { Name = "果冻弹跳", Nodes = [delay], Ports = [port] });
        var first = EffectDesignBlocks.Instantiate(original);
        var second = EffectDesignBlocks.Instantiate(original);
        Assert.NotEqual(first.Children[0].Id, second.Children[0].Id);
        Assert.Equal(first.Children[0].Id, first.Ports[0].NodeId);
        var local = first with
        {
            Children = [first.Children[0] with { Text = "delay 120ms" }],
            Ports = [first.Ports[0] with { Value = "120ms" }]
        };
        var work = await store.SaveAsync(new() { Name = "夜空", Nodes = [local, second], Versions = [original] });
        var saved = await new EffectDesignStore(directory.Path).LoadAsync(work.WorkId);
        var next = await store.AddVersionAsync(EffectDesignBlocks.CreateVersion(saved.Nodes[0], original, "1.1"));
        Assert.Equal(original.BranchId, next.BranchId);
        Assert.NotEqual(original.VersionId, next.VersionId);
        Assert.Equal(delay.Id, next.Nodes[0].Id);
        Assert.Equal(delay.Id, next.Ports[0].NodeId);
        Assert.Equal(port.PortId, next.Ports[0].PortId);
        Assert.Equal("delay 120ms", next.Nodes[0].Text);
        Assert.Equal("delay 80ms", saved.Nodes[1].Children[0].Text);
        Assert.Equal("delay 80ms", (await store.ListVersionsAsync())[0].Nodes[0].Text);
        Assert.Equal("delay 80ms", EffectDesignBlocks.Restore(local, original).Children[0].Text);
    }

    [Fact]
    public async Task CollisionsInNestedDefinitionsAreRemappedBeforeComparingTheirParentsAndDeduplicatedOnRetry()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var node = new EffectDesignNode { Kind = "delay", Text = "delay 80ms" };
        var inner = new BlockVersion { Name = "Inner", Nodes = [node] };
        var outer = new BlockVersion { Name = "Outer", Nodes = [EffectDesignBlocks.Instantiate(inner)] };
        await store.AddVersionAsync(outer, [inner]);
        var fork = inner with { Nodes = [node with { Text = "delay 120ms" }] };
        var foreign = new EffectDesignDocument { Nodes = [EffectDesignBlocks.Instantiate(outer)], Versions = [outer, fork] };
        var resolved = await store.ResolveVersionsAsync(foreign);
        Assert.Equal(2, (await store.ListVersionsAsync()).Length);
        Assert.NotEqual(outer.VersionId, resolved.Nodes[0].VersionId);
        Assert.NotEqual(inner.VersionId, resolved.Nodes[0].Children[0].VersionId);
        var saved = await store.AddVersionAsync(outer, [fork]);
        var retry = await store.AddVersionAsync(outer, [fork]);
        var catalog = await store.ListVersionsAsync();
        Assert.Equal(4, catalog.Length);
        Assert.NotEqual(outer.BranchId, saved.BranchId);
        Assert.Equal(saved.VersionId, retry.VersionId);
        var nested = Assert.Single(catalog, v => v.VersionId == saved.Nodes[0].VersionId);
        Assert.Equal("delay 120ms", nested.Nodes[0].Text);
        Assert.NotEqual(inner.BranchId, nested.BranchId);
        Assert.Equal(saved.VersionId, (await store.ResolveVersionsAsync(foreign)).Nodes[0].VersionId);
    }

    [Fact]
    public async Task InvalidDefinitionsCannotAlterExistingLibraryAndDraftMayKeepUnboundReferences()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var stable = await store.AddVersionAsync(new() { Name = "Existing" });
        var a = new BlockVersion { Name = "A" };
        var b = new BlockVersion { Name = "B", Nodes = [EffectDesignBlocks.Instantiate(a)] };
        a = a with { Nodes = [EffectDesignBlocks.Instantiate(b)] };
        await Assert.ThrowsAsync<InvalidDataException>(() => store.AddVersionAsync(a));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.AddVersionAsync(a, [b]));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.AddVersionAsync(new()
        {
            Name = "Missing input",
            Ports = [new() { Name = "Height", NodeId = Guid.NewGuid() }]
        }));
        var broken = EffectDesignPortsTests.Height();
        await Assert.ThrowsAsync<InvalidDataException>(() => store.AddVersionAsync(broken with
        {
            Ports = [broken.Ports[0] with { Index = 99 }]
        }));
        Assert.Equal(stable.VersionId, Assert.Single(await store.ListVersionsAsync()).VersionId);
        var draft = await store.SaveAsync(new() { Nodes = [EffectDesignBlocks.Instantiate(a)] });
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.RequiredVersions(draft));
    }
}

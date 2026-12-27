using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignStoreTests
{
    [Fact]
    public async Task EmptySlotsAndInvalidFormulaDraftsSurviveRestart()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var node = new EffectDesignNode { Kind = "if", Text = "if", HasElse = true };
        var draft = new EffectDesignDocument { Name = "夜空", Nodes = [node], SelectedId = node.Id, Collapsed = [node.Id] };
        draft = draft with { Drafts = draft.Drafts.Add(node.Id, "clip.duration < ") };

        var saved = await store.SaveAsync(draft);
        var reloaded = Assert.Single(await new EffectDesignStore(directory.Path).ListAsync());

        Assert.NotEqual(Guid.Empty, saved.Revision);
        Assert.Equal(saved.Revision, reloaded.Revision);
        Assert.Equal(node.Id, reloaded.SelectedId);
        Assert.Equal(node.Id, Assert.Single(reloaded.Collapsed));
        Assert.True(Assert.Single(reloaded.Nodes).HasElse);
        Assert.Equal("clip.duration < ", reloaded.Drafts[node.Id]);
        Assert.True(store.IsManagedPath(Path.Combine(directory.Path, "sub", "readme")));
        Assert.False(store.IsManagedPath(directory.Path + "-copy"));
    }

    [Fact]
    public async Task CompetingWritersCannotReplaceNewerDrafts()
    {
        using var directory = new TemporaryProjectDirectory();
        var first = new EffectDesignStore(directory.Path);
        var second = new EffectDesignStore(directory.Path);
        var initial = new EffectDesignDocument { Name = "First" };
        var saved = await first.SaveAsync(initial);
        await Assert.ThrowsAsync<InvalidOperationException>(() => second.SaveAsync(initial));
        var writes = new[] { first.SaveAsync(saved with { Name = "A" }), second.SaveAsync(saved with { Name = "B" }) };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.WhenAll(writes));

        var winner = await Assert.Single(writes, w => w.IsCompletedSuccessfully);
        var reloaded = await first.LoadAsync(saved.WorkId);
        Assert.Equal(winner.Revision, reloaded.Revision);
        Assert.Equal(winner.Name, reloaded.Name);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.SaveAsync(winner, new CancellationToken(true)));
        var node = new EffectDesignNode { Kind = "if" };
        await Assert.ThrowsAsync<InvalidDataException>(() => first.SaveAsync(winner with { Nodes = [node, node] }));
        Assert.Equal(winner.Revision, (await second.LoadAsync(saved.WorkId)).Revision);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"schemaVersion\":1,\"schemaVersion\":2}")]
    [InlineData(null)]
    public async Task InvalidOrFutureWorksStayUntouchedAndRecoverAsIndependentCopies(string? replacement)
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var first = await store.SaveAsync(new() { Name = "Recoverable" });
        var newer = await store.SaveAsync(first with { Name = "Newest" });
        var path = Assert.Single(Directory.GetFiles(directory.Path, "*.json"));
        var content = replacement ?? (await File.ReadAllTextAsync(path)).Replace("\"schemaVersion\":1", "\"schemaVersion\":2");
        await File.WriteAllTextAsync(path, content);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(newer));
        var copy = await store.RecoverCopyAsync(first.WorkId);
        Assert.Equal(first.Name, copy.Name);
        Assert.NotEqual(first.WorkId, copy.WorkId);
        Assert.Equal(Guid.Empty, copy.Revision);
        await store.SaveAsync(copy);
        Assert.Equal(first.WorkId, Assert.Single(await store.ListDamagedAsync()));
        Assert.Equal(copy.WorkId, Assert.Single(await store.ListAsync()).WorkId);
        Assert.Equal(content, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task InterruptedBackupLeavesCurrentWorkUntouched()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var saved = await store.SaveAsync(new() { Name = "Initial" });
        Directory.CreateDirectory(Assert.Single(Directory.GetFiles(directory.Path, "*.json")) + ".bak");
        await Assert.ThrowsAnyAsync<IOException>(() => store.SaveAsync(saved with { Name = "Modified" }));
        Assert.Equal(saved.Revision, (await store.LoadAsync(saved.WorkId)).Revision);
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }
}

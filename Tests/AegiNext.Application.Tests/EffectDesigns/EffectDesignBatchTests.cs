using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignBatchTests
{
    [Fact]
    public async Task SixCleanAndTwoAutoMergedApplyImmediatelyTwoConflictsSurviveRestartAndRollbackProtectsSubsequentEdits()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var original = Original();
        var target = Next(original);
        var first = await store.SaveAsync(Work(original, "First", ["", "", "", ""]));
        var second = await store.SaveAsync(Work(original, "Second", ["", "", "0.3 opacity 0.5", "0.4 opacity 0.5"]));
        var third = await store.SaveAsync(Work(original, "Third", ["0.5 opacity 0.9", "0.5 opacity 0.8"]));

        var batch = await store.UpdateAsync(target, [original, target]);
        Assert.Equal(10, batch.Items.Length);
        Assert.Equal(8, batch.Items.Count(i => i.Applied));
        Assert.Equal(2, batch.Items.Count(i => !i.Conflicts.IsEmpty));
        Assert.DoesNotContain(batch.Items, i => i.Skipped);
        Assert.Equal(third.Revision, (await store.LoadAsync(third.WorkId)).Revision);
        var updated = await store.LoadAsync(second.WorkId);
        Assert.Contains(updated.Nodes.Walk(), n => n.Text == "at 0.3 opacity 0.7");
        Assert.Contains(updated.Nodes.Walk(), n => n.Text == "at 0.4 opacity 0.7");

        var restarted = new EffectDesignStore(directory.Path);
        var pending = Assert.Single(await restarted.ListBatchesAsync()).Items.First(i => !i.Conflicts.IsEmpty);
        var choices = pending.Conflicts.ToDictionary(c => c.Id, _ => true);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            restarted.ResolveAsync(batch.BatchId, pending.WorkId, pending.NodeId, new Dictionary<Guid, bool>()));
        var resolved = await restarted.ResolveAsync(batch.BatchId, pending.WorkId, pending.NodeId, choices);
        Assert.Equal(9, resolved.Items.Count(i => i.Applied));
        Assert.Single(resolved.Items, i => !i.Conflicts.IsEmpty);
        var withEdit = await store.SaveAsync(updated with { Name = "Keep me" });
        var result = await restarted.RollbackAsync(batch.BatchId);
        Assert.Equal(5, result.Items.Count(i => i.RolledBack));
        Assert.Equal(4, result.Items.Count(i => i.Skipped));
        Assert.Single(result.Items, i => !i.Conflicts.IsEmpty);
        Assert.Equal(withEdit.Revision, (await store.LoadAsync(second.WorkId)).Revision);
        Assert.DoesNotContain((await store.LoadAsync(first.WorkId)).Nodes.Walk(), n => n.VersionId == target.VersionId);
        Assert.DoesNotContain((await store.LoadAsync(third.WorkId)).Nodes.Walk(), n => n.VersionId == target.VersionId);
        Assert.Equal(5, (await store.RollbackAsync(batch.BatchId)).Items.Count(i => i.RolledBack));
    }

    [Fact]
    public async Task IndependentOccurrencesInOneWorkCanAdvanceWhileAStaleConflictCannotOverwriteEdits()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var original = Original();
        var target = Next(original);
        var selected = await store.SaveAsync(Work(original, "One", ["", "0.5 opacity 0.2"]));
        var excluded = await store.SaveAsync(Work(original, "Two", [""]));
        var batch = await store.UpdateAsync(target, [target], [selected.WorkId]);
        Assert.Single(batch.Items, i => i.Applied);
        var conflict = Assert.Single(batch.Items, i => !i.Conflicts.IsEmpty);
        var current = await store.LoadAsync(selected.WorkId);
        Assert.Single(current.Nodes.Walk(), n => n.VersionId == original.VersionId);
        Assert.Single(current.Nodes.Walk(), n => n.VersionId == target.VersionId);
        Assert.Equal(excluded.Revision, (await store.LoadAsync(excluded.WorkId)).Revision);
        var newer = await store.SaveAsync(current with { Name = "Edited" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ResolveAsync(batch.BatchId, selected.WorkId,
            conflict.NodeId, conflict.Conflicts.ToDictionary(c => c.Id, _ => false)));
        Assert.Equal(newer.Revision, (await store.LoadAsync(selected.WorkId)).Revision);
    }

    [Fact]
    public async Task InvalidExpansionAndIncompleteInputsPreserveTheWholeWork()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var original = Original();
        var target = Next(original);
        var invalid = target with { Nodes = [new() { Kind = "at", Text = "at" }] };
        var selected = await store.SaveAsync(Work(original, "One", [""]));
        var result = await store.UpdateAsync(invalid, []);
        Assert.True(Assert.Single(result.Items).Skipped);
        Assert.Equal(selected.Revision, (await store.LoadAsync(selected.WorkId)).Revision);
        var draft = await store.SaveAsync(selected with { Drafts = selected.Drafts.Add(selected.Nodes[0].Id, "effect") });
        Assert.True(Assert.Single((await store.UpdateAsync(target, [])).Items).Skipped);
        Assert.Equal(draft.Revision, (await store.LoadAsync(draft.WorkId)).Revision);
    }

    private static BlockVersion Original() => new()
    {
        Name = "Pulse",
        Nodes =
        [
            new() { Kind = "at", Text = "at 0 opacity 0" },
            new() { Kind = "at", Text = "at 0.5 opacity 0.5" },
            new() { Kind = "at", Text = "at 1 opacity 0" }
        ]
    };

    private static BlockVersion Next(BlockVersion original) => original with
    {
        VersionId = Guid.NewGuid(),
        Version = "1.1",
        Nodes = original.Nodes.SetItem(1, original.Nodes[1] with { Text = "at 0.5 opacity 0.7" })
    };

    private static EffectDesignDocument Work(BlockVersion version, string name, string[] overrides)
    {
        var nodes = EffectDesignScript.Import("effect \"test-batch\" version 3\nshort-clip compress\nscope title current\n" +
            "segment test fixed 80ms\nat 0 opacity 0\nat 1 opacity 0\nend\nend");
        var segments = overrides.Select((text, index) =>
        {
            var group = EffectDesignBlocks.Instantiate(version);
            if (text.Length > 0)
            {
                group = group with { Children = group.Children.SetItem(1, group.Children[1] with { Text = "at " + text }) };
            }
            return new EffectDesignNode { Kind = "segment", Text = $"segment pulse-{index} fixed 80ms", Children = [group] };
        });
        return new()
        {
            Name = name,
            Nodes = nodes.SetItem(2, nodes[2] with { Children = [.. segments] }),
            Versions = [version]
        };
    }

    [Fact]
    public async Task ReviewedBatchSkipsAChangedWorkAndRejectsAnUnrecognizedTarget()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(directory.Path);
        var original = await store.AddVersionAsync(Original());
        var incoming = Next(original);
        var first = await store.SaveAsync(Work(original, "One", [""]));
        var second = await store.SaveAsync(Work(original, "Two", [""]));
        var reviewed = new Dictionary<Guid, Guid> { [first.WorkId] = first.Revision, [second.WorkId] = second.Revision };
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.UpdateCheckedAsync(incoming, [incoming], reviewed));
        var target = await store.AddVersionAsync(incoming);
        var changed = await store.SaveAsync(first with { Name = "Changed after preview" });
        var batch = await store.UpdateCheckedAsync(target, await store.ListVersionsAsync(), reviewed);
        Assert.True(Assert.Single(batch.Items, i => i.WorkId == first.WorkId).Skipped);
        Assert.True(Assert.Single(batch.Items, i => i.WorkId == second.WorkId).Applied);
        Assert.Equal(changed.Revision, (await store.LoadAsync(first.WorkId)).Revision);
        Assert.NotEqual(second.Revision, (await store.LoadAsync(second.WorkId)).Revision);
    }
}

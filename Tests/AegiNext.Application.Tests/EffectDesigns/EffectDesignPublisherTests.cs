using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignPublisherTests
{
    [Fact]
    public async Task RepeatedClicksAndSubsequentDraftsLeaveOnePersonalPresetAndExistingInstancesUnchanged()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(Path.Combine(directory.Path, "designs"));
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "presets"));
        var saved = await store.SaveAsync(Work());
        var publications = await Task.WhenAll(EffectDesignPublisher.PublishAsync(store, repository, saved),
            EffectDesignPublisher.PublishAsync(store, repository, saved));
        var published = publications[0];
        Assert.Equal(published.Revision, publications[1].Revision);
        Assert.NotEqual(saved.Revision, published.Revision);
        var preset = Assert.Single(repository.Snapshot.Effects.Presets);
        Assert.Equal(published.PresetId, preset.Id);
        Assert.Equal(published.PublishedSource, preset.Source);
        Assert.Contains("karaoke-lift", published.Nodes[0].Text);
        Assert.NotEqual("karaoke-lift", EffectScriptParser.Parse(preset.Source).Id);
        var project = EffectScriptPreviewSceneBuilder.Create(preset.Name, preset.Source, "夜空", new MediaTime(1),
            EffectScriptPreviewSceneBuilder.DefaultStyle(1280, 720), 1280, 720, 30);
        var modified = await store.SaveAsync(published with { Nodes = EffectDesignScript.Import(BuiltinEffectScripts.Get("smart-in").Source) });
        Assert.Equal(preset, Assert.Single(repository.Snapshot.Effects.Presets));

        var updated = await EffectDesignPublisher.PublishAsync(store, repository, modified);
        Assert.Equal(preset.Id, updated.PresetId);
        Assert.NotEqual(preset.Source, updated.PublishedSource);
        Assert.Equal(EffectScriptParser.Parse(preset.Source).Id, EffectScriptParser.Parse(updated.PublishedSource!).Id);
        Assert.Equal(preset.Source, Assert.Single(project.Layers[0].Effects).Source);
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("delete")]
    [InlineData("edit")]
    public async Task ExternalChangesRequireAnIndependentCopy(string operation)
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(Path.Combine(directory.Path, "designs"));
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "presets"));
        using var second = new EffectLibraryRepository(repository.DirectoryPath);
        using var external = new EffectScriptPresetLibrary(second);
        var published = await EffectDesignPublisher.PublishAsync(store, repository, await store.SaveAsync(Work()));
        var original = Assert.Single(repository.Snapshot.Effects.Presets);
        if (operation == "delete")
        {
            await external.RemoveAsync(original.Id);
        }
        else
        {
            await external.UpsertAsync(operation == "rename"
                ? original with { Name = "External" }
                : original with { Source = original.Source + "\n# External edit" });
        }

        var modified = await store.SaveAsync(published with { Name = "New copy" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => EffectDesignPublisher.PublishAsync(store, repository, modified));
        Assert.Equal(second.Snapshot.Revision, repository.Snapshot.Revision);
        Assert.Equal(modified.Revision, (await store.LoadAsync(modified.WorkId)).Revision);
        var fresh = await EffectDesignPublisher.PublishAsNewAsync(store, repository, modified);
        Assert.NotEqual(original.Id, fresh.PresetId);
        Assert.NotEqual(EffectScriptParser.Parse(original.Source).Id, EffectScriptParser.Parse(fresh.PublishedSource!).Id);
        Assert.Equal(operation == "delete" ? 1 : 2, repository.Snapshot.Effects.Presets.Length);
    }

    [Fact]
    public async Task ACommittedPresetWithAnInterruptedReceiptRecoversWithoutLosingNewerEdits()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(Path.Combine(directory.Path, "designs"));
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "presets"));
        var saved = await store.SaveAsync(Work());
        var blockedBackup = Assert.Single(Directory.GetFiles(store.DirectoryPath, "work-*.json")) + ".bak";
        Directory.CreateDirectory(blockedBackup);
        await Assert.ThrowsAsync<EffectDesignReceiptException>(() => EffectDesignPublisher.PublishAsync(store, repository, saved));
        var preset = Assert.Single(repository.Snapshot.Effects.Presets);
        Assert.Single(Directory.GetFiles(store.DirectoryPath, "publication-*.json"));
        Directory.Delete(blockedBackup);
        var newer = await store.SaveAsync(saved with { Name = "Editing while recovering" });
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        Assert.Equal(1, await EffectDesignPublisher.RecoverAsync(store, reopened));
        Assert.Equal(0, await EffectDesignPublisher.RecoverAsync(store, reopened));
        var recovered = await store.LoadAsync(saved.WorkId);
        Assert.Equal(newer.Name, recovered.Name);
        Assert.Equal(preset.Id, recovered.PresetId);
        Assert.Equal(preset.Name, recovered.PublishedName);
        Assert.Equal(preset, Assert.Single(reopened.Snapshot.Effects.Presets));
        Assert.Empty(Directory.GetFiles(store.DirectoryPath, "publication-*.json"));
    }

    [Fact]
    public async Task InvalidDraftStaleRevisionAndRejectedLibraryCommitNeverPublish()
    {
        using var directory = new TemporaryProjectDirectory();
        var store = new EffectDesignStore(Path.Combine(directory.Path, "designs"));
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "presets"));
        var initial = await store.SaveAsync(Work());
        var draft = await store.SaveAsync(initial with { Drafts = initial.Drafts.Add(initial.Nodes[0].Id, "x +") });
        await Assert.ThrowsAsync<InvalidDataException>(() => EffectDesignPublisher.PublishAsync(store, repository, draft));
        var restored = await store.SaveAsync(draft with { Drafts = draft.Drafts.Clear() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => EffectDesignPublisher.PublishAsync(store, repository, initial));
        Assert.Empty(repository.Snapshot.Effects.Presets);
        var published = await EffectDesignPublisher.PublishAsync(store, repository, restored);
        var duplicateName = await store.SaveAsync(Work());
        await Assert.ThrowsAsync<InvalidDataException>(() => EffectDesignPublisher.PublishAsync(store, repository, duplicateName));
        Assert.Equal(0, await EffectDesignPublisher.RecoverAsync(store, repository));
        Assert.Null((await store.LoadAsync(duplicateName.WorkId)).PresetId);
        Assert.Equal(published.PresetId, Assert.Single(repository.Snapshot.Effects.Presets).Id);
    }

    private static EffectDesignDocument Work() => new()
    {
        Name = "Night Sky",
        Nodes = EffectDesignScript.Import(BuiltinEffectScripts.Get("karaoke-lift").Source)
    };
}

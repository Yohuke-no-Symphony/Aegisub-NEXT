using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;

namespace AegiNext.Application.Tests.Presets;

public sealed class EffectBlockTransferTests
{
    [Fact]
    public async Task LibraryAndIndependentFilesPreserveNestedBlocksAndResolveConflicts()
    {
        using var directory = new TemporaryProjectDirectory();
        using var source = new EffectLibraryRepository(Path.Combine(directory.Path, "source"));
        using var destination = new EffectLibraryRepository(Path.Combine(directory.Path, "target"));
        var exporter = new EffectLibraryTransferService(source, new TestFontFamilySource(), new TestFontFamilyValidator());
        var importer = new EffectLibraryTransferService(destination, new TestFontFamilySource(), new TestFontFamilyValidator());
        var frame = new EffectDesignNode { Kind = "at", Text = "at 0 opacity 0" };
        var block = new EffectBlock
        {
            Name = "淡入",
            Nodes = [new() { Kind = "group", Text = "透明度", Children = [frame] }]
        };
        await source.UpdateBlocksAsync(_ => [block]);
        var path = Path.Combine(directory.Path, "all.aegilibrary");
        await exporter.ExportAllPackageAsync(path);
        var plan = await importer.AnalyzeImportAsync([path]);
        Assert.Equal(EffectLibraryItemKind.BLOCK, Assert.Single(plan.Rows).Kind);
        await importer.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision>());
        var imported = Assert.Single(destination.Snapshot.Blocks);
        Assert.Equal(block.Id, imported.Id);
        Assert.Equal(frame.Text, imported.Nodes.Single().Children.Single().Text);
        await exporter.ExportIndependentAsync([], [], directory.Path, blocks: [block]);
        var file = Assert.Single(Directory.GetFiles(directory.Path, "*.aegiblock"));
        Assert.Equal(EffectLibraryImportStatus.IDENTICAL, Assert.Single((await importer.AnalyzeImportAsync([file])).Rows).Status);
        var replacement = block with { Id = Guid.NewGuid(), Nodes = [frame] };
        await exporter.ExportBlockAsync(replacement, file);
        var change = await importer.AnalyzeImportAsync([file]);
        var row = Assert.Single(change.Rows);
        Assert.True(row.CanReplace);
        await importer.CommitImportAsync(change, new Dictionary<int, EffectLibraryImportDecision>
        {
            [row.Index] = EffectLibraryImportDecision.REPLACE
        });
        var saved = Assert.Single(destination.Snapshot.Blocks);
        Assert.Equal(block.Id, saved.Id);
        Assert.Equal("at", Assert.Single(saved.Nodes).Kind);
    }
}

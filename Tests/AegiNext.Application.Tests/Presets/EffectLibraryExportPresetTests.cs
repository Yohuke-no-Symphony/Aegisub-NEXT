using System.IO.Compression;
using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Tests.Presets;

public sealed class EffectLibraryExportPresetTests
{
    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(true, false, 3)]
    [InlineData(false, true, 4)]
    [InlineData(true, true, 4)]
    public void PackageUsesLowestCompatibleVersion(bool voice, bool export, int expected)
    {
        var first = Preset("Zulu");
        var second = Preset("Alpha");
        var package = new EffectLibraryPackage
        {
            Voices = voice ? [new(new() { Name = "Voice" }, [])] : [],
            ExportPresets = new() { Presets = export ? [first, second] : [] }
        };
        var bytes = EffectLibraryPackageStore.Serialize(package);
        using var buffer = new MemoryStream(bytes);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        using var stream = archive.GetEntry("manifest.json")!.Open();
        using var manifest = JsonDocument.Parse(stream);
        Assert.Equal(expected, manifest.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(export, manifest.RootElement.TryGetProperty("exportPresets", out _));
        var read = EffectLibraryPackageStore.Deserialize(bytes);
        Assert.Equal(package.ExportPresets.Presets.ToArray(), read.ExportPresets.Presets.ToArray());
        Assert.Equal(package.Voices.Select(item => item.Speaker), read.Voices.Select(item => item.Speaker));
    }

    [Fact]
    public async Task LegacyFileIsUntouchedAndSharedFacadeUpdatesOnlyTheCurrentLibrary()
    {
        using var directory = new TemporaryProjectDirectory();
        var legacy = Path.Combine(directory.Path, "export-presets.aegiexports");
        await VideoExportPresetStore.SaveAsync(new() { Presets = [Preset("Legacy")] }, legacy);
        var original = await File.ReadAllBytesAsync(legacy);
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Local", new());
        await repository.UpdateStylesAsync(_ => new() { Presets = [style] });
        using var presets = new VideoExportPresetLibrary(repository);
        await presets.LoadAsync();
        Assert.Empty(presets.Snapshot.Presets);
        var preset = Preset("New");
        await presets.UpsertAsync(preset);
        Assert.Same(repository.Snapshot.ExportPresets, presets.Snapshot);
        Assert.Equal(style.Id, Assert.Single(repository.Snapshot.Styles.Presets).Id);
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        await reopened.LoadAsync();
        Assert.Equal(preset, Assert.Single(reopened.Snapshot.ExportPresets.Presets));
        await presets.RemoveAsync(preset.Id);
        await reopened.RefreshAsync();
        Assert.Empty(reopened.Snapshot.ExportPresets.Presets);
        Assert.Equal(original, await File.ReadAllBytesAsync(legacy));
    }

    [Fact]
    public async Task CorruptExportEntryCannotPublishOrEraseThePreviousSnapshot()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var presets = new VideoExportPresetLibrary(repository);
        var first = Preset("One");
        await presets.UpsertAsync(first);
        var entry = Assert.Single(Directory.EnumerateFiles(Path.Combine(repository.DirectoryPath, "exports"), "*.aegiexports"));
        Assert.StartsWith(first.Id.ToString("N") + "-", Path.GetFileName(entry), StringComparison.Ordinal);
        var snapshot = repository.Snapshot;
        var manifest = await File.ReadAllBytesAsync(repository.ManifestPath);
        await File.AppendAllTextAsync(entry, " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => presets.UpsertAsync(Preset("Two")));
        Assert.Same(snapshot, repository.Snapshot);
        Assert.Equal(manifest, await File.ReadAllBytesAsync(repository.ManifestPath));
        await Assert.ThrowsAsync<InvalidDataException>(() => presets.ExportAsync(entry));
    }

    [Fact]
    public async Task AnotherWriterInvalidatesReorderAndConcurrentEditsUseTheLatestSnapshot()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var first = new VideoExportPresetLibrary(repository);
        using var external = new EffectLibraryRepository(repository.DirectoryPath);
        using var second = new VideoExportPresetLibrary(external);
        var a = Preset("A");
        var b = Preset("B");
        var c = Preset("C");
        await first.UpsertAsync(a);
        var revision = repository.Snapshot.Revision;
        await second.UpsertAsync(b);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.ReorderAsync(revision, EffectLibraryItemKind.EXPORT_PRESET, [a.Id]));
        await first.UpsertAsync(c);
        await external.RefreshAsync();
        Assert.Equal([a, b, c], second.Snapshot.Presets.ToArray());
    }

    [Fact]
    public async Task ConcurrentReordersPublishOneOrderAndRefreshTheRejectedWriter()
    {
        using var directory = new TemporaryProjectDirectory();
        using var first = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var second = new EffectLibraryRepository(first.DirectoryPath);
        var a = Preset("Zulu");
        var b = Preset("Alpha");
        var c = Preset("Bravo");
        await first.UpdateAsync(Guid.Empty, snapshot => snapshot with
        {
            ExportPresets = new() { Presets = [a, b, c] }
        });
        await second.LoadAsync();
        var revision = first.Snapshot.Revision;
        var firstChanges = new List<EffectLibraryChangedEventArgs>();
        var secondChanges = new List<EffectLibraryChangedEventArgs>();
        first.Changed += (_, change) => firstChanges.Add(change);
        second.Changed += (_, change) => secondChanges.Add(change);

        var left = first.ReorderAsync(revision, EffectLibraryItemKind.EXPORT_PRESET, [b.Id, a.Id, c.Id]);
        var right = second.ReorderAsync(revision, EffectLibraryItemKind.EXPORT_PRESET, [a.Id, c.Id, b.Id]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.WhenAll(left, right));

        Assert.DoesNotContain("import", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(left.IsCompletedSuccessfully, right.IsCompletedSuccessfully);
        var expected = left.IsCompletedSuccessfully ? new[] { b, a, c } : new[] { a, c, b };
        Assert.Equal(expected, first.Snapshot.ExportPresets.Presets);
        Assert.Equal(expected, second.Snapshot.ExportPresets.Presets);
        Assert.Equal(first.Snapshot.Revision, second.Snapshot.Revision);
        Assert.NotEqual(revision, first.Snapshot.Revision);
        await first.RefreshAsync();
        await second.RefreshAsync();
        Assert.Equal(revision, Assert.Single(firstChanges).Previous.Revision);
        Assert.Equal(revision, Assert.Single(secondChanges).Previous.Revision);
        Assert.Same(first.Snapshot, firstChanges[0].Current);
        Assert.Same(second.Snapshot, secondChanges[0].Current);
        using var reopened = new EffectLibraryRepository(first.DirectoryPath);
        await reopened.LoadAsync();
        Assert.Equal(first.Snapshot.Revision, reopened.Snapshot.Revision);
        Assert.Equal(expected, reopened.Snapshot.ExportPresets.Presets);
    }

    [Fact]
    public async Task CancelledAndFailedReordersPreserveManifestAndAllowRetry()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var a = Preset("One");
        var b = Preset("Two");
        await repository.UpdateAsync(Guid.Empty, snapshot => snapshot with
        {
            ExportPresets = new() { Presets = [a, b] }
        });
        var before = repository.Snapshot;
        var manifest = await File.ReadAllBytesAsync(repository.ManifestPath);
        var changes = 0;
        repository.Changed += (_, _) => changes++;
        var order = new[] { b.Id, a.Id };
        const EffectLibraryItemKind kind = EffectLibraryItemKind.EXPORT_PRESET;
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.ReorderAsync(before.Revision, kind, order, cancelled.Token));
        var entry = Assert.Single(Directory.EnumerateFiles(Path.Combine(repository.DirectoryPath, "exports"), $"{a.Id:N}-*.aegiexports"));
        var content = await File.ReadAllBytesAsync(entry);
        await File.AppendAllTextAsync(entry, " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.ReorderAsync(before.Revision, kind, order));

        Assert.Equal(0, changes);
        Assert.Same(before, repository.Snapshot);
        Assert.Equal(manifest, await File.ReadAllBytesAsync(repository.ManifestPath));
        Assert.Empty(Directory.GetDirectories(repository.DirectoryPath, ".staging-*"));
        await File.WriteAllBytesAsync(entry, content);
        await repository.ReorderAsync(before.Revision, kind, order);
        Assert.Equal(1, changes);
        Assert.Equal(order, Ids(repository.Snapshot, kind));
    }

    [Fact]
    public async Task MixedImportCommitsAllResourcesOnceAndFailurePreservesTheOldRevision()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var service = new EffectLibraryTransferService(repository, new TestFontFamilySource(), new TestFontFamilyValidator());
        var path = Path.Combine(directory.Path, "mixed.aegilibrary");
        var single = Path.Combine(directory.Path, "standalone.aegiexports");
        var first = Preset("Packaged");
        var second = Preset("Standalone");
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Packaged", new());
        await service.ExportPackageAsync([style], [Effect("personal")], path, includeFonts: false,
            voices: [new(new() { Name = "Voice" }, [])], exportPresets: [first]);
        await service.ExportPresetAsync(second, single);
        var plan = await service.AnalyzeImportAsync([path, single]);
        Assert.Equal(5, plan.Rows.Length);
        Assert.Equal([first.Name, second.Name], plan.Rows.Where(row => row.Kind == EffectLibraryItemKind.EXPORT_PRESET).Select(row => row.Name));
        await File.WriteAllBytesAsync(single, [0xff]);
        var previous = repository.Snapshot;
        var changes = 0;
        repository.Changed += (_, _) => changes++;
        await Assert.ThrowsAsync<IOException>(() => service.CommitImportAsync(plan,
            new Dictionary<int, EffectLibraryImportDecision>(), () => throw new IOException("Before publish")));
        Assert.Same(previous, repository.Snapshot);
        Assert.Equal(0, changes);
        Assert.False(File.Exists(repository.ManifestPath));

        await service.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Equal(1, changes);
        Assert.Equal([first, second], repository.Snapshot.ExportPresets.Presets.ToArray());
        Assert.Equal(style.Id, Assert.Single(repository.Snapshot.Styles.Presets).Id);
        Assert.Single(repository.Snapshot.Voices);
        Assert.Single(repository.Snapshot.Effects.Presets);
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        await reopened.LoadAsync();
        Assert.Equal([first, second], reopened.Snapshot.ExportPresets.Presets.ToArray());
        Assert.Equal(repository.Snapshot.Revision, reopened.Snapshot.Revision);
    }

    [Fact]
    public async Task PresetConflictsMatchByNameOrIdentityPreservePositionAndRequireExplicitReplacement()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var service = new EffectLibraryTransferService(repository, new TestFontFamilySource(), new TestFontFamilyValidator());
        var first = Preset("First");
        var second = Preset("Second");
        await repository.UpdateAsync(Guid.Empty, snapshot => snapshot with { ExportPresets = new() { Presets = [first, second] } });
        var path = Path.Combine(directory.Path, "import.aegiexports");
        await service.ExportPresetAsync(Preset(first.Name), path);
        var identical = await service.AnalyzeImportAsync([path]);
        Assert.Equal(EffectLibraryImportStatus.IDENTICAL, Assert.Single(identical.Rows).Status);
        await service.ExportPresetAsync(first with { Name = second.Name }, path);
        var ambiguous = Assert.Single((await service.AnalyzeImportAsync([path])).Rows);
        Assert.Equal(EffectLibraryImportConflictReason.MULTIPLE_TARGETS, ambiguous.ConflictReason);
        Assert.False(ambiguous.CanReplace);
        var replacement = Preset("FIRST") with { Settings = new() { Quality = 26 } };
        await service.ExportPresetAsync(replacement, path);
        var plan = await service.AnalyzeImportAsync([path]);
        var conflict = Assert.Single(plan.Rows);
        Assert.True(conflict.CanReplace);
        Assert.Equal(first.Id, conflict.TargetId);
        var before = repository.Snapshot;
        await service.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Same(before, repository.Snapshot);
        await service.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision> { [0] = EffectLibraryImportDecision.REPLACE });
        Assert.Equal([replacement with { Id = first.Id }, second], repository.Snapshot.ExportPresets.Presets.ToArray());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision>()));
    }

    [Fact]
    public async Task MultipleVersionsAcrossPackageAndStandaloneFileCannotBothBeImported()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var service = new EffectLibraryTransferService(repository, new TestFontFamilySource(), new TestFontFamilyValidator());
        var path = Path.Combine(directory.Path, "mixed.aegilibrary");
        var file = Path.Combine(directory.Path, "solo.aegiexports");
        var first = Preset("One");
        await service.ExportPackageAsync([], [], path, exportPresets: [first]);
        await service.ExportPresetAsync(first with { Settings = new() { Quality = 26 } }, file);
        var plan = await service.AnalyzeImportAsync([path, file]);
        Assert.All(plan.Rows, row => Assert.NotNull(row.ConflictGroupId));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CommitImportAsync(plan,
            plan.Rows.ToDictionary(row => row.Index, _ => EffectLibraryImportDecision.IMPORT)));
        Assert.Empty(repository.Snapshot.ExportPresets.Presets);
    }

    [Fact]
    public async Task ReorderAllKindsPersistsSelectionOrderAndRejectsStaleDuplicateAndPartialLists()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var initial = new EffectLibrarySnapshot
        {
            Styles = new() { Presets = [new(Guid.NewGuid(), "A", new()), new(Guid.NewGuid(), "B", new())] },
            Effects = new() { Presets = [Effect("first"), Effect("second")] },
            Blocks =
            [
                new() { Name = "A", Nodes = [new() { Kind = "at", Text = "at 0 opacity base" }] },
                new() { Name = "B", Nodes = [new() { Kind = "at", Text = "at 1 opacity base" }] }
            ],
            Voices = [new(new() { Name = "One" }, []), new(new() { Name = "Two" }, [])],
            ExportPresets = new() { Presets = [Preset("First"), Preset("Last")] }
        };
        await repository.UpdateAsync(Guid.Empty, _ => initial);
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        foreach (var kind in Enum.GetValues<EffectLibraryItemKind>())
        {
            var before = repository.Snapshot;
            var ids = Ids(before, kind);
            await repository.ReorderAsync(before.Revision, kind, ids);
            Assert.Same(before, repository.Snapshot);
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.ReorderAsync(before.Revision, kind, [ids[0]]));
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.ReorderAsync(before.Revision, kind, [ids[0], ids[0]]));
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.ReorderAsync(before.Revision, kind, [ids[0], Guid.NewGuid()]));
            Assert.Same(before, repository.Snapshot);
            await repository.ReorderAsync(before.Revision, kind, [ids[1], ids[0]]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => repository.ReorderAsync(before.Revision, kind, ids));
            await reopened.RefreshAsync();
            Assert.Equal([ids[1], ids[0]], Ids(reopened.Snapshot, kind));
        }
        var service = new EffectLibraryTransferService(repository, new TestFontFamilySource(), new TestFontFamilyValidator());
        var output = Path.Combine(directory.Path, "ordered.aegilibrary");
        await service.ExportAllPackageAsync(output, includeFonts: false);
        var package = await EffectLibraryPackageStore.LoadAsync(output);
        Assert.Equal(initial.ExportPresets.Presets.Reverse(), package.ExportPresets.Presets);
        Assert.Equal(initial.Styles.Presets.Reverse().Select(style => style.Id), package.Styles.Presets.Select(style => style.Id));
        Assert.Equal(initial.Effects.Presets.Reverse(), package.Effects.Presets);
        Assert.Equal(initial.Blocks.Reverse().Select(item => item.Id), package.Blocks.Select(item => item.Id));
        Assert.Equal(initial.Voices.Reverse().Select(item => item.Speaker.Id), package.Voices.Select(item => item.Speaker.Id));
        var independent = Path.Combine(directory.Path, "independent");
        await service.ExportIndependentAsync([], [], independent, exportPresets: package.ExportPresets.Presets);
        var files = service.GetIndependentDestinations([], [], independent, exportPresets: package.ExportPresets.Presets);
        Assert.Equal(2, files.Count);
        Assert.Equal(package.ExportPresets.Presets[0], Assert.Single((await VideoExportPresetStore.LoadAsync(files[0])).Presets));
    }

    private static Guid[] Ids(EffectLibrarySnapshot snapshot, EffectLibraryItemKind kind) => kind switch
    {
        EffectLibraryItemKind.BLOCK => snapshot.Blocks.Select(item => item.Id).ToArray(),
        EffectLibraryItemKind.STYLE => snapshot.Styles.Presets.Select(item => item.Id).ToArray(),
        EffectLibraryItemKind.EFFECT => snapshot.Effects.Presets.Select(item => item.Id).ToArray(),
        EffectLibraryItemKind.VOICE => snapshot.Voices.Select(item => item.Speaker.Id).ToArray(),
        EffectLibraryItemKind.EXPORT_PRESET => snapshot.ExportPresets.Presets.Select(item => item.Id).ToArray(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static VideoExportPreset Preset(string name) => new(Guid.NewGuid(), name, new());

    private static EffectScriptPreset Effect(string name) =>
        new(Guid.NewGuid(), name, BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", $"\"{name}\"", StringComparison.Ordinal));
}

using AegiNext.Application.Presets;
using AegiNext.Core.Presets;

namespace AegiNext.Application.Tests.Presets;

/// <summary>The commit boundary for the batch import of style exchange files.</summary>
public sealed class SubtitleStyleBatchImportTests
{
    /// <summary>All styles of multiple files can be read back from the disk after being committed at once.</summary>
    [Fact]
    public async Task MultipleFilesCommitAllPresetsAndCanBeReadBack()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.aegistyles");
        using var library = new SubtitleStylePresetLibrary(libraryPath);
        var retained = Preset("Existing");
        var first = Preset("First");
        var second = Preset("Second");
        var third = Preset("Third");
        await library.UpsertAsync(retained);
        var firstPath = Path.Combine(directory.Path, "first.aegistyles");
        var secondPath = Path.Combine(directory.Path, "second.aegistyles");
        await TestStylePackageStore.SaveAsync(new() { Presets = [first, second] }, firstPath);
        await TestStylePackageStore.SaveAsync(new() { Presets = [third] }, secondPath);

        await library.ImportAsync([firstPath, secondPath]);

        Assert.Equal(new[] { retained.Id, first.Id, second.Id, third.Id }, library.Snapshot.Presets.Select(item => item.Id));
        var readBack = await TestStyleLibraryStorage.LoadAsync(libraryPath);
        Assert.Equal(library.Snapshot.Presets.Select(item => item.Id), readBack.Presets.Select(item => item.Id));
    }

    /// <summary>Any subsequent damage to the files must ensure that the portions of the files that have already been read are not lost.</summary>
    [Fact]
    public async Task LaterInvalidFilePreservesSnapshotAndDisk()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.aegistyles");
        using var library = new SubtitleStylePresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("Existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath));
        var firstPath = Path.Combine(directory.Path, "first.aegistyles");
        var secondPath = Path.Combine(directory.Path, "invalid.aegistyles");
        await TestStylePackageStore.SaveAsync(new() { Presets = [Preset("Valid")] }, firstPath);
        await File.WriteAllTextAsync(secondPath, "invalid JSON");

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ImportAsync([firstPath, secondPath]));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath)));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>If there are duplicates in file names or identities, the entire batch will be rejected.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CrossFileConflictsPreserveSnapshotAndDisk(bool duplicateId)
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.aegistyles");
        using var library = new SubtitleStylePresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("Existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath));
        var first = Preset("Imported");
        var second = duplicateId ? first with { Name = "Other" } : Preset("IMPORTED");
        var firstPath = Path.Combine(directory.Path, "first.aegistyles");
        var secondPath = Path.Combine(directory.Path, "second.aegistyles");
        await TestStylePackageStore.SaveAsync(new() { Presets = [first] }, firstPath);
        await TestStylePackageStore.SaveAsync(new() { Presets = [second] }, secondPath);

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ImportAsync([firstPath, secondPath]));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath)));
    }

    /// <summary>Canceling the commit does not change the existing commits at all.</summary>
    [Fact]
    public async Task CancellationAndEmptyBatchPreserveSnapshotAndDisk()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.aegistyles");
        using var library = new SubtitleStylePresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("Existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath));
        var firstPath = Path.Combine(directory.Path, "first.aegistyles");
        await TestStylePackageStore.SaveAsync(new() { Presets = [Preset("Imported")] }, firstPath);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => library.ImportAsync([firstPath], cancellation.Token));
        await library.ImportAsync(Array.Empty<string>());

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath)));
    }

    /// <summary>When the database is modified during file selection, the export still uses the previously captured snapshot.</summary>
    [Fact]
    public async Task SnapshotExportPreservesCapturedContentAfterLibraryChanges()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.aegistyles");
        using var library = new SubtitleStylePresetLibrary(libraryPath);
        var captured = Preset("Captured");
        await library.UpsertAsync(TestStyleLibraryStorage.Captured(captured));
        var changed = captured with { Name = "Changed", Style = captured.Style with { FontSize = 99 } };
        await library.UpsertAsync(changed);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath));
        var destination = Path.Combine(directory.Path, "selected.aegistyles");

        await library.ExportAsync(captured, destination);

        var exported = Assert.Single((await TestStylePackageStore.LoadAsync(destination)).Presets);
        Assert.Equal(captured, exported);
        Assert.Equal(changed, Assert.Single(library.Snapshot.Presets));
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath)));
    }

    /// <summary>Exporting a single snapshot prohibits writing back to the current database. Illegal content will not be replaced by existing targets.</summary>
    [Fact]
    public async Task SnapshotExportCannotOverwriteLibraryAndInvalidContentPreservesDestination()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.aegistyles");
        using var library = new SubtitleStylePresetLibrary(libraryPath);
        var preset = Preset("Existing");
        await library.UpsertAsync(preset);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath));
        var destination = Path.Combine(directory.Path, "existing.aegistyles");
        await File.WriteAllTextAsync(destination, "Retain existing target");

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportAsync(preset, libraryPath));
        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportAsync(preset with { Id = Guid.Empty }, destination));

        Assert.Equal("Retain existing target", await File.ReadAllTextAsync(destination));
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(TestStyleLibraryStorage.ManifestPath(libraryPath)));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    private static SubtitleStylePreset Preset(string name)
    {
        return new(Guid.NewGuid(), name, new());
    }
}

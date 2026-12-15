using AegiNext.Export;
using AegiNext.Export.Presets;

namespace AegiNext.Export.Tests.Presets;

/// <summary>The complete submission, conflict handling, and lifecycle verification of the personal rendered video export preset library.</summary>
public sealed class VideoExportPresetLibraryTests
{
    /// <summary>When the local database is missing, only an empty collection will be published, and no user files will be created.</summary>
    [Fact]
    public async Task MissingLibraryLoadsEmptyWithoutCreatingAFile()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "nested", "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);

        await library.LoadAsync();

        Assert.Empty(library.Snapshot.Presets);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.Throws<ArgumentException>(() => new VideoExportPresetLibrary("relative.aegiexports"));
    }

    /// <summary>Concurrent commits do not result in the loss of items. Modifications, subset exports, and deletions can be read back from the disk.</summary>
    [Fact]
    public async Task ConcurrentUpsertsEditExportAndRemovePreserveWholeLibrary()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var first = Preset("First");
        var second = Preset("Second");

        await Task.WhenAll(library.UpsertAsync(first), library.UpsertAsync(second));

        Assert.Equal(2, library.Snapshot.Presets.Length);
        var changed = first with
        {
            Name = "Renamed",
            Settings = first.Settings with { RateControlMode = VideoRateControlMode.VBR, VideoBitrate = 12500000 }
        };
        await library.UpsertAsync(changed);
        Assert.Equal(changed, library.Snapshot.Presets.Single(item => item.Id == first.Id));
        var destination = Path.Combine(directory.Path, "selected.aegiexports");
        await library.ExportAsync(destination, [first.Id]);
        Assert.Equal(changed, Assert.Single((await VideoExportPresetStore.LoadAsync(destination)).Presets));
        await library.RemoveAsync(second.Id);
        Assert.Equal(changed, Assert.Single(library.Snapshot.Presets));
        using var readBack = new VideoExportPresetLibrary(path);
        await readBack.LoadAsync();
        Assert.Equal(changed, Assert.Single(readBack.Snapshot.Presets));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>For the first operation, please load the existing libraries first. Local files that are damaged cannot be overwritten through modification operations.</summary>
    [Fact]
    public async Task FirstMutationLoadsExistingLibraryAndRefusesCorruptFiles()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        var existing = Preset("Existing");
        await VideoExportPresetStore.SaveAsync(new() { Presets = [existing] }, path);
        using (var library = new VideoExportPresetLibrary(path))
        {
            await library.UpsertAsync(Preset("Added"));
            Assert.Equal(2, library.Snapshot.Presets.Length);
            Assert.Contains(library.Snapshot.Presets, item => item.Id == existing.Id);
        }

        await File.WriteAllTextAsync(path, "invalid JSON");
        using var corrupted = new VideoExportPresetLibrary(path);
        await Assert.ThrowsAsync<InvalidDataException>(() => corrupted.UpsertAsync(Preset("Cannot overwrite")));
        Assert.Empty(corrupted.Snapshot.Presets);
        Assert.Equal("invalid JSON", await File.ReadAllTextAsync(path));
    }

    /// <summary>After the entire input file passes the verification, it will be committed once, maintaining the existing preset and import order.</summary>
    [Fact]
    public async Task MultipleFilesImportAllPresetsAndReadBackInOrder()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var retained = Preset("Existing");
        var first = Preset("First");
        var second = Preset("Second");
        var third = Preset("Third");
        await library.UpsertAsync(retained);
        var firstPath = Path.Combine(directory.Path, "first.aegiexports");
        var secondPath = Path.Combine(directory.Path, "second.aegiexports");
        await VideoExportPresetStore.SaveAsync(new() { Presets = [first, second] }, firstPath);
        await VideoExportPresetStore.SaveAsync(new() { Presets = [third] }, secondPath);

        await library.ImportAsync([firstPath, secondPath]);

        Assert.Equal(new[] { retained, first, second, third }, library.Snapshot.Presets.ToArray());
        Assert.Equal(library.Snapshot.Presets.ToArray(),
            (await VideoExportPresetStore.LoadAsync(path)).Presets.ToArray());
    }

    /// <summary>Any subsequent damage to the files will not result in the recorded portions of the read files being saved properly.</summary>
    [Fact]
    public async Task LaterInvalidFilePreservesSnapshotAndDisk()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        await library.UpsertAsync(Preset("Existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(path);
        var firstPath = Path.Combine(directory.Path, "valid.aegiexports");
        var secondPath = Path.Combine(directory.Path, "invalid.aegiexports");
        await VideoExportPresetStore.SaveAsync(new() { Presets = [Preset("Imported")] }, firstPath);
        await File.WriteAllTextAsync(secondPath, "invalid JSON");

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ImportAsync([firstPath, secondPath]));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>Rejection due to conflicts with existing libraries or identities. No silent replacement is allowed.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ImportConflictsPreserveSnapshotAndDisk(bool duplicateId, bool conflictsWithExisting)
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var existing = Preset("Existing");
        await library.UpsertAsync(existing);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(path);
        var first = conflictsWithExisting ? existing : Preset("Imported");
        var second = duplicateId ? first with { Name = "Other" } : Preset(first.Name.ToUpperInvariant());
        var firstPath = Path.Combine(directory.Path, "first.aegiexports");
        var secondPath = Path.Combine(directory.Path, "second.aegiexports");
        await VideoExportPresetStore.SaveAsync(new() { Presets = [first] }, firstPath);
        await VideoExportPresetStore.SaveAsync(new() { Presets = [second] }, secondPath);

        var inputs = conflictsWithExisting ? new[] { secondPath } : new[] { firstPath, secondPath };
        await Assert.ThrowsAsync<InvalidDataException>(() => library.ImportAsync(inputs));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    /// <summary>Commitments to the database remain intact even if the commits are canceled, empty batches are created, illegal modifications occur, or deletions are performed for reasons unknown.</summary>
    [Fact]
    public async Task CancellationEmptyBatchAndInvalidMutationsPreserveSnapshotAndDisk()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var existing = Preset("Existing");
        await library.UpsertAsync(existing);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(path);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            library.UpsertAsync(Preset("Cancelled"), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => library.ImportAsync([path], cancellation.Token));
        await library.ImportAsync(Array.Empty<string>());
        await Assert.ThrowsAsync<InvalidDataException>(() => library.UpsertAsync(Preset("EXISTING")));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            library.UpsertAsync(existing with { Settings = existing.Settings with { Quality = 52 } }));
        await Assert.ThrowsAsync<InvalidDataException>(() => library.RemoveAsync(Guid.NewGuid()));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>When the library changes during file selection, single exports still use the previously captured immutable content.</summary>
    [Fact]
    public async Task SnapshotExportUsesCapturedContentAndDoesNotModifyLibrary()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var captured = Preset("Captured");
        await library.UpsertAsync(captured);
        var changed = captured with { Name = "Changed", Settings = captured.Settings with { Quality = 30 } };
        await library.UpsertAsync(changed);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(path);
        var destination = Path.Combine(directory.Path, "selected.aegiexports");

        await library.ExportPresetAsync(captured, destination);

        Assert.Equal(captured, Assert.Single((await VideoExportPresetStore.LoadAsync(destination)).Presets));
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    /// <summary>Exporting multiple preset collections does not affect the presets in the same file, as subsequent library modifications and input collection changes will not impact those presets.</summary>
    [Fact]
    public async Task BatchSnapshotExportCapturesSelectionAndDoesNotReadOrModifyLibrary()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var first = Preset("Captured first");
        var second = Preset("Captured second");
        await library.UpsertAsync(first);
        await library.UpsertAsync(second);
        var captured = new List<VideoExportPreset> { first, second };
        await library.UpsertAsync(first with { Name = "Updated first", Settings = first.Settings with { Quality = 30 } });
        await library.RemoveAsync(second.Id);
        var snapshot = library.Snapshot;
        await File.WriteAllTextAsync(path, "Unavailable current library");
        var destination = Path.Combine(directory.Path, "selection.aegiexports");

        var export = library.ExportPresetsAsync(captured, destination);
        captured.Clear();
        await export;

        Assert.Equal(new[] { first, second }, (await VideoExportPresetStore.LoadAsync(destination)).Presets.ToArray());
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal("Unavailable current library", await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>In the illegal batch, any identity conflicts, name conflicts, or parameter errors will not allow replacing existing exported targets.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task InvalidBatchSnapshotExportPreservesTargetAndLibrary(int invalidContent)
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var existing = Preset("Existing");
        await library.UpsertAsync(existing);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(path);
        var first = Preset("Captured");
        var second = invalidContent switch
        {
            0 => first with { Name = "Other name" },
            1 => Preset("CAPTURED"),
            _ => Preset("Invalid settings") with { Settings = new() { Quality = 52 } }
        };
        var destination = Path.Combine(directory.Path, "retained.aegiexports");
        await File.WriteAllTextAsync(destination, "Retained target");

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportPresetsAsync([first, second], destination));

        Assert.Equal("Retained target", await File.ReadAllTextAsync(destination));
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>Real parent directory symbolic links cannot bypass the protection based on absolute library paths. The Windows operating system must allow the creation of symbolic links.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParentDirectorySymbolicLinkCannotOverwriteLibrary(bool libraryUsesAlias)
    {
        using var directory = new ExportPresetTestDirectory();
        var physicalDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "physical")).FullName;
        var aliasDirectory = Path.Combine(directory.Path, "alias");
        Directory.CreateSymbolicLink(aliasDirectory, physicalDirectory);
        try
        {
            var physicalPath = Path.Combine(physicalDirectory, "exports.aegiexports");
            var aliasPath = Path.Combine(aliasDirectory, "exports.aegiexports");
            var libraryPath = libraryUsesAlias ? aliasPath : physicalPath;
            var destination = libraryUsesAlias ? physicalPath : aliasPath;
            Assert.True(Path.IsPathFullyQualified(libraryPath));
            Assert.True(Path.IsPathFullyQualified(destination));
            using var library = new VideoExportPresetLibrary(libraryPath);
            var first = Preset("Retained first");
            var second = Preset("Retained second");
            await library.UpsertAsync(first);
            await library.UpsertAsync(second);
            var snapshot = library.Snapshot;
            var bytes = await File.ReadAllBytesAsync(physicalPath);

            await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportAsync(destination, [first.Id]));
            await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportPresetAsync(first, destination));
            await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportPresetsAsync([first], destination));

            Assert.Same(snapshot, library.Snapshot);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(physicalPath));
            Assert.Equal(new[] { first, second }, (await VideoExportPresetStore.LoadAsync(physicalPath)).Presets.ToArray());
            Assert.Empty(Directory.GetFiles(physicalDirectory, "*.tmp"));
        }
        finally
        {
            Directory.Delete(aliasDirectory);
        }
    }

    /// <summary>Subsets or snapshots cannot cover the current database. Illegal exports cannot replace existing targets.</summary>
    [Fact]
    public async Task ExportCannotOverwriteLibraryOrReplaceTargetWithInvalidContent()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var existing = Preset("Existing");
        await library.UpsertAsync(existing);
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(path);
        var destination = Path.Combine(directory.Path, "retained.aegiexports");
        await File.WriteAllTextAsync(destination, "Retained target");

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportAsync(path, []));
        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportPresetAsync(existing, path));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            library.ExportPresetAsync(existing with { Id = Guid.Empty }, destination));
        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportAsync(destination, [Guid.NewGuid()]));

        Assert.Equal("Retained target", await File.ReadAllTextAsync(destination));
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>If the disk commit fails, it is not possible to publish the data that needs to be written to the snapshot in advance.</summary>
    [Fact]
    public async Task CommitFailureRetainsPublishedSnapshotAndCleansTemporaryFiles()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        await library.UpsertAsync(Preset("Existing"));
        var snapshot = library.Snapshot;
        File.Delete(path);
        Directory.CreateDirectory(path);

        await Assert.ThrowsAsync<IOException>(() => library.UpsertAsync(Preset("Failed")));

        Assert.Same(snapshot, library.Snapshot);
        Assert.True(Directory.Exists(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>Load the damaged file and retain the memory snapshot of the last successful release, along with the original damaged file.</summary>
    [Fact]
    public async Task FailedReloadKeepsLastSuccessfulSnapshotAndPreservesCorruptFile()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        await library.UpsertAsync(Preset("Existing"));
        var snapshot = library.Snapshot;
        await File.WriteAllTextAsync(path, "invalid JSON");

        await Assert.ThrowsAsync<InvalidDataException>(() => library.LoadAsync());

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal("invalid JSON", await File.ReadAllTextAsync(path));
    }

    /// <summary>Rejecting the release when the operation is in progress does not cause any damage to the current operation or subsequent commits.</summary>
    [Fact]
    public async Task ActiveExportRejectsDisposeAndLibraryRemainsUsableAfterCompletion()
    {
        using var directory = new ExportPresetTestDirectory();
        var path = Path.Combine(directory.Path, "exports.aegiexports");
        using var library = new VideoExportPresetLibrary(path);
        var preset = Preset("Exported");
        await library.UpsertAsync(preset);
        var destination = Path.Combine(directory.Path, "selected.aegiexports");

        await library.ExportAsync(destination, EnumerateSelectionWhileActive(library, preset.Id));

        Assert.Equal(preset, Assert.Single((await VideoExportPresetStore.LoadAsync(destination)).Presets));
        await library.UpsertAsync(Preset("After completion"));
        Assert.Equal(2, library.Snapshot.Presets.Length);
    }

    /// <summary>The released database refuses new operations, resulting in repeated security breaches.</summary>
    [Fact]
    public async Task DisposedLibraryRejectsFurtherOperations()
    {
        using var directory = new ExportPresetTestDirectory();
        var library = new VideoExportPresetLibrary(Path.Combine(directory.Path, "exports.aegiexports"));
        library.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => library.LoadAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => library.UpsertAsync(Preset("Disposed")));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => library.ImportAsync(Array.Empty<string>()));
        library.Dispose();
    }

    private static VideoExportPreset Preset(string name)
    {
        return new(Guid.NewGuid(), name, new());
    }

    private static IEnumerable<Guid> EnumerateSelectionWhileActive(VideoExportPresetLibrary library, Guid id)
    {
        Assert.Throws<InvalidOperationException>(library.Dispose);
        yield return id;
    }
}

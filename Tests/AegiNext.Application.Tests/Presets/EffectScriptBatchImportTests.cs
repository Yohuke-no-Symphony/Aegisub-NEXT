using AegiNext.Application.Presets;
using AegiNext.Core.Effects;

namespace AegiNext.Application.Tests.Presets;

/// <summary>Script for batch importing and exporting persistent contracts based on the selected snapshots.</summary>
public sealed class EffectScriptBatchImportTests
{
    private static readonly string[] expectedImportedNames = ["existing", "first", "second"];

    /// <summary>A commit includes all the input scripts, and the name comes from the script identifier.</summary>
    [Fact]
    public async Task MultipleFilesCommitAllScriptsAndCanBeReadBack()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.json");
        using var library = new EffectScriptPresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("existing"));
        var firstPath = Path.Combine(directory.Path, "first.aegifx");
        var secondPath = Path.Combine(directory.Path, "second.aegifx");
        await EffectScriptPresetStore.WriteScriptAsync(Preset("first").Source, firstPath);
        await EffectScriptPresetStore.WriteScriptAsync(Preset("second").Source, secondPath);

        await library.ImportAsync([firstPath, secondPath]);

        Assert.Equal(expectedImportedNames, library.Snapshot.Presets.Select(item => item.Name));
        var readBack = await EffectScriptPresetStore.LoadAsync(libraryPath);
        Assert.Equal(library.Snapshot.Presets.Select(item => item.Id), readBack.Presets.Select(item => item.Id));
    }

    /// <summary>Subsequent illegal scripts will not allow the parts of previously read scripts to be stored in the database.</summary>
    [Fact]
    public async Task LaterInvalidFilePreservesSnapshotAndDisk()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.json");
        using var library = new EffectScriptPresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(libraryPath);
        var firstPath = Path.Combine(directory.Path, "first.aegifx");
        var secondPath = Path.Combine(directory.Path, "invalid.aegifx");
        await EffectScriptPresetStore.WriteScriptAsync(Preset("valid").Source, firstPath);
        await File.WriteAllTextAsync(secondPath, "invalid source");

        await Assert.ThrowsAsync<EffectScriptException>(() => library.ImportAsync([firstPath, secondPath]));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(libraryPath));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>If there is any duplication in the script identifiers between files, or if certain files are marked as containing built-in scripts, then the entire batch will be rejected.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CrossFileConflictsPreserveSnapshotAndDisk(bool builtin)
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.json");
        using var library = new EffectScriptPresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(libraryPath);
        var firstPath = Path.Combine(directory.Path, "first.aegifx");
        var secondPath = Path.Combine(directory.Path, "second.aegifx");
        await EffectScriptPresetStore.WriteScriptAsync(Preset("imported").Source, firstPath);
        await EffectScriptPresetStore.WriteScriptAsync(builtin ? BuiltinEffectScripts.Get("fade-in").Source : Preset("imported").Source, secondPath);

        await Assert.ThrowsAsync<InvalidDataException>(() => library.ImportAsync([firstPath, secondPath]));

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(libraryPath));
    }

    /// <summary>Cancel the snapshot and retain the disk content for empty inputs.</summary>
    [Fact]
    public async Task CancellationAndEmptyBatchPreserveSnapshotAndDisk()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.json");
        using var library = new EffectScriptPresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(libraryPath);
        var input = Path.Combine(directory.Path, "input.aegifx");
        await EffectScriptPresetStore.WriteScriptAsync(Preset("imported").Source, input);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => library.ImportAsync([input], cancellation.Token));
        await library.ImportAsync(Array.Empty<string>());

        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(libraryPath));
    }

    /// <summary>The selected snapshot supports both built-in sources and external personal sources, and writing back to the current database is prohibited.</summary>
    [Fact]
    public async Task SnapshotExportAllowsBuiltinAndPersonalSourcesWithoutChangingLibrary()
    {
        using var directory = new TemporaryProjectDirectory();
        var libraryPath = Path.Combine(directory.Path, "library.json");
        using var library = new EffectScriptPresetLibrary(libraryPath);
        await library.UpsertAsync(Preset("existing"));
        var snapshot = library.Snapshot;
        var bytes = await File.ReadAllBytesAsync(libraryPath);
        var builtin = new EffectScriptPreset(Guid.NewGuid(), "内置", BuiltinEffectScripts.Get("fade-in").Source);
        var personal = Preset("selected");
        var builtinPath = Path.Combine(directory.Path, "builtin.aegifx");
        var personalPath = Path.Combine(directory.Path, "personal.aegifx");

        await library.ExportAsync(builtin, builtinPath);
        await library.ExportAsync(personal, personalPath);
        await Assert.ThrowsAsync<InvalidDataException>(() => library.ExportAsync(builtin, libraryPath));
        await Assert.ThrowsAsync<EffectScriptException>(() => library.ExportAsync(personal with { Source = "invalid" }, Path.Combine(directory.Path, "invalid.aegifx")));

        Assert.Equal(builtin.Source, (await EffectScriptPresetStore.ReadScriptAsync(builtinPath)).Source);
        Assert.Equal(personal.Source, (await EffectScriptPresetStore.ReadScriptAsync(personalPath)).Source);
        Assert.Same(snapshot, library.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(libraryPath));
    }

    private static EffectScriptPreset Preset(string scriptId)
    {
        return new(Guid.NewGuid(), scriptId, BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", $"\"{scriptId}\"", StringComparison.Ordinal));
    }
}

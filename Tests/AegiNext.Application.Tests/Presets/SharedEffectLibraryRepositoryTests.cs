using AegiNext.Application.Presets;
using AegiNext.Core.Presets;

namespace AegiNext.Application.Tests.Presets;

public sealed class SharedEffectLibraryRepositoryTests
{
    private const string SOURCE = """
        effect "shared-library-test" version 3
        short-clip compress
        scope clip current
            segment hold flex 1
                at 0 opacity base
                at 1 opacity base
            end
        end
        """;

    [Fact]
    public async Task IndependentlyLoadedRepositoriesDoNotReplaceEachOthersChanges()
    {
        using var directory = new TemporaryProjectDirectory();
        var path = Path.Combine(directory.Path, "library");
        using var first = new EffectLibraryRepository(path);
        using var second = new EffectLibraryRepository(path);
        using var styles = new SubtitleStylePresetLibrary(first);
        using var effects = new EffectScriptPresetLibrary(second);
        await first.LoadAsync();
        await second.LoadAsync();
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Shared style", new());
        var effect = new EffectScriptPreset(Guid.NewGuid(), "Shared effect", SOURCE);

        await Task.WhenAll(styles.UpsertAsync(style), effects.UpsertAsync(effect));
        await first.RefreshAsync();
        await second.RefreshAsync();

        Assert.Equal(style, Assert.Single(first.Snapshot.Styles.Presets));
        Assert.Equal(effect, Assert.Single(first.Snapshot.Effects.Presets));
        Assert.Equal(first.Snapshot.Revision, second.Snapshot.Revision);
        Assert.Equal(style, Assert.Single(second.Snapshot.Styles.Presets));
        Assert.Equal(effect, Assert.Single(second.Snapshot.Effects.Presets));
    }

    [Fact]
    public async Task AnExternallyChangedRevisionRejectsAnEditBeforeInvokingItsUpdate()
    {
        using var directory = new TemporaryProjectDirectory();
        var path = Path.Combine(directory.Path, "library");
        using var first = new EffectLibraryRepository(path);
        using var second = new EffectLibraryRepository(path);
        await first.LoadAsync();
        await second.LoadAsync();
        var staleRevision = second.Snapshot.Revision;
        var style = new SubtitleStylePreset(Guid.NewGuid(), "External style", new());
        await first.UpdateStylesAsync(snapshot => snapshot with { Presets = [style] });

        var applied = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => second.UpdateAsync(staleRevision, snapshot =>
        {
            applied = true;
            return snapshot;
        }));

        Assert.False(applied);
        Assert.Equal(first.Snapshot.Revision, second.Snapshot.Revision);
        Assert.Equal(style, Assert.Single(second.Snapshot.Styles.Presets));
    }
}

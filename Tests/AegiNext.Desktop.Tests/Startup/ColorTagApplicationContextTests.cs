using AegiNext.Application.ColorTags;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Startup;

namespace AegiNext.Desktop.Tests.Startup;

/// <summary>Verifying the successful deployment of the personal tagging library, as well as the sharing of resources and application lifecycle management.</summary>
[Collection("Workspace session")]
public sealed class ColorTagApplicationContextTests
{
    /// <summary>Commit failed. No new snapshot will be published. Subsequent operations can be resumed and resources can be used with shared settings.</summary>
    [Fact]
    public async Task FailedCommitDoesNotPublishAndOperationsShareTheSettingsResource()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        await using var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;
        var original = context.ColorTagLibrary.Snapshot;
        var changes = 0;
        context.ColorTagsChanged += (_, _) => changes++;
        var failure = new IOException("Rejected tag commit.");
        var replacement = new SubtitleColorTagLibraryDocument
        {
            Tags = [new SubtitleColorTag { Name = "User", ColorHex = "#123456" }]
        };

        await Assert.ThrowsAsync<IOException>(() => context.RunColorTagOperationAsync(() =>
            context.ColorTagLibrary.ReplaceAsync(replacement, () => throw failure)));

        Assert.Same(original, context.ColorTagLibrary.Snapshot);
        Assert.Same(failure, context.LastError);
        Assert.False(context.ColorTagsBusy);
        Assert.Equal(0, changes);
        Assert.Contains(context.GetLibraryResource(PersonalLibraryKind.COLOR_TAG), context.SettingsResources);
        await context.RunColorTagOperationAsync(() => context.ColorTagLibrary.ReplaceAsync(replacement));
        Assert.Equal(replacement.Tags[0], Assert.Single(context.ColorTagLibrary.Snapshot.Tags));
        Assert.Equal(1, changes);
    }

    /// <summary>The damaged files are retained in their original state, and the export setting is prevented. After successful replacement, any initialization errors will be cleared.</summary>
    [Fact]
    public async Task CorruptTagLibraryIsPreservedAndBlocksSettingsExportUntilValidPublication()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(directory.Path, "subtitle-color-tags.json");
        await File.WriteAllTextAsync(path, "{broken");
        await using var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;

        Assert.NotNull(context.SettingsLoadError);
        Assert.Equal("{broken", await File.ReadAllTextAsync(path));
        Assert.Empty(context.ColorTagLibrary.Snapshot.Tags);
        await context.RunColorTagOperationAsync(() => context.ColorTagLibrary.ReplaceAsync(new()));

        Assert.Null(context.SettingsLoadError);
    }

    /// <summary>The application terminates any ongoing operations, releases the personal database, and rejects any new requests for work.</summary>
    [Fact]
    public async Task DisposalDrainsTagOperationsAndDisposesTheLibrary()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = context.RunColorTagOperationAsync(async () =>
        {
            entered.TrySetResult();
            await release.Task;
            await context.ColorTagLibrary.ReplaceAsync(new());
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(context.ColorTagsBusy);
            var disposal = context.DisposeAsync().AsTask();
            Assert.False(disposal.IsCompleted);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => context.RunColorTagOperationAsync(() => Task.CompletedTask));
            release.TrySetResult();
            await Task.WhenAll(operation, disposal).WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => context.ColorTagLibrary.LoadAsync());
        }
        finally
        {
            release.TrySetResult();
            await operation;
            await context.DisposeAsync();
        }
    }
}

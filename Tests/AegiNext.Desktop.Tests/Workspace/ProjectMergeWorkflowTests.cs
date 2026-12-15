using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Tests.Workspace;

/// <summary>Verify the transactions, resources, and desktop lifecycle boundaries involved in merging multi-person project segments.</summary>
[Collection("Workspace session")]
public sealed class ProjectMergeWorkflowTests
{
    private const string IMAGE_BASE64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII=";

    /// <summary>Multiple branches of the same template should retain their original time and mix tracks, and be imported as a single undo transaction.</summary>
    [Fact]
    public async Task TemplateBranchesKeepIndependentTracksOriginalTimesAndMixedClipsWithOneUndoRedo()
    {
        var template = CreateTemplate();
        await using var context = new WorkspaceSessionTestContext(template);
        await context.InitializeAsync();
        var sourceA = CreateBranch(template, "First member", new(11, 3));
        var sourceB = CreateBranch(template, "Second member", new(23, 3));
        var pathA = await WriteSourceAsync(context.DirectoryPath, "member-a", sourceA);
        var pathB = await WriteSourceAsync(context.DirectoryPath, "member-b", sourceB);
        context.Dialogs.OpenPaths = [pathA, pathB];
        var originalDirectory = context.Session.ProjectDirectory;
        var originalViewState = context.Session.TimelineViewState;
        var changes = 0;
        context.Editor.Changed += (_, _) => changes++;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.Null(context.Session.LastError);
        var merged = context.Editor.Snapshot;
        Assert.Equal(9, merged.Tracks.Length);
        Assert.Equal(template.Tracks, merged.Tracks.TakeLast(template.Tracks.Length));
        Assert.Equal(template.Subtitles, merged.Subtitles.Take(template.Subtitles.Length));
        Assert.Equal(template.Layers, merged.Layers.Take(template.Layers.Length));
        Assert.Equal(9, merged.Tracks.Select(track => track.Id).Distinct().Count());
        Assert.Equal(3, merged.Subtitles.Select(cue => cue.Id).Distinct().Count());
        Assert.Equal(3, merged.Subtitles.Select(cue => new ProjectClipIndex(merged).GetSubtitleTrackId(cue.Id)).Distinct().Count());
        Assert.Equal(template.Assets.Length + 1, merged.Assets.Length);
        Assert.Equal(9, merged.Layers.Select(clip => clip.Id).Distinct().Count());
        AssertImportedBranch(sourceA, merged, merged.Subtitles[1], merged.Layers[3], context.Session.ProjectDirectory);
        AssertImportedBranch(sourceB, merged, merged.Subtitles[2], merged.Layers[6], context.Session.ProjectDirectory);
        Assert.Equal(template.Id, merged.Id);
        Assert.Equal(template.Name, merged.Name);
        Assert.Equal(template.FrameRate, merged.FrameRate);
        Assert.Equal(template.ReferenceWhiteNits, merged.ReferenceWhiteNits);
        Assert.Null(context.Session.ProjectPath);
        Assert.Equal(originalDirectory, context.Session.ProjectDirectory);
        Assert.Same(originalViewState, context.Session.TimelineViewState);
        Assert.Empty(context.Session.ApplicationContext.RecentProjects.Entries);
        Assert.Equal(ProjectStore.Serialize(sourceA), await File.ReadAllBytesAsync(pathA));
        Assert.Equal(ProjectStore.Serialize(sourceB), await File.ReadAllBytesAsync(pathB));
        Assert.Equal(1, changes);
        Assert.True(context.Editor.Undo());
        Assert.Same(template, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.True(context.Editor.Redo());
        Assert.Same(merged, context.Editor.Snapshot);
        Assert.False(context.Editor.CanRedo);
        Assert.All(merged.Assets.Skip(template.Assets.Length), asset =>
            Assert.True(File.Exists(ProjectAssetLocation.Resolve(asset, originalDirectory))));
    }

    /// <summary>Source projects with different frame rates are imported using their original absolute time, without modifying the target frame rate.</summary>
    [Fact]
    public async Task DifferentFrameRateKeepsRationalCueTimesAndTargetFrameRate()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var source = CreateTemplate() with { FrameRate = new(24000, 1001) };
        source = CreateBranch(source, "Rational timing", new(1001, 24000));
        context.Dialogs.OpenPaths = [await WriteSourceAsync(context.DirectoryPath, "rate", source)];
        var original = context.Editor.Snapshot;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.Null(context.Session.LastError);
        var imported = Assert.Single(context.Editor.Snapshot.Subtitles);
        Assert.Equal(source.Subtitles[0].Start, imported.Start);
        Assert.Equal(source.Subtitles[0].End, imported.End);
        Assert.Equal(original.FrameRate, context.Editor.Snapshot.FrameRate);
    }

    /// <summary>Canceling the file selection does not change the snapshot, undo history, or project list.</summary>
    [Fact]
    public async Task EmptyPickerSelectionLeavesSnapshotAndHistoryUntouched()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var original = context.Editor.Snapshot;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.Null(context.Session.LastError);
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.False(context.Session.IsProjectBusy);
        Assert.Equal(1, context.Dialogs.OpenFilesRequests);
        Assert.Empty(context.Session.ApplicationContext.RecentProjects.Entries);
    }

    /// <summary>When format errors occur in multiple source files, the entire merge process is not committed.</summary>
    [Fact]
    public async Task ValidFirstSourceAndInvalidSecondSourceDoNotPartiallyMerge()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var valid = await WriteSourceAsync(context.DirectoryPath, "valid", CreateTemplate());
        var broken = Path.Combine(context.DirectoryPath, "broken.aeginext");
        await File.WriteAllTextAsync(broken, "invalid project JSON");
        context.Dialogs.OpenPaths = [valid, broken];
        var original = context.Editor.Snapshot;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.NotNull(context.Session.LastError);
        AssertRejected(context, original);
    }

    /// <summary>The failure of the entire batch is caused by missing or mismatched hash values of the dependent resources. Temporary files have been cleared accordingly.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCorruptReferencedImageRejectsAllSourcesAndLeavesNoPublishedAssets(bool corruptHash)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var valid = await WriteSourceAsync(context.DirectoryPath, "valid", CreateTemplate());
        var source = CreateTemplate();
        if (corruptHash)
        {
            source = source with { Assets = [source.Assets[0] with { Sha256 = new string('0', 64) }] };
        }
        var broken = await WriteSourceAsync(context.DirectoryPath, "broken", source, corruptHash);
        context.Dialogs.OpenPaths = [valid, broken];
        var original = context.Editor.Snapshot;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.NotNull(context.Session.LastError);
        AssertRejected(context, original);
        var destination = context.Session.ProjectDirectory;
        Assert.Empty(Directory.Exists(destination)
            ? Directory.GetFiles(destination, "*", SearchOption.AllDirectories) : []);
    }

    /// <summary>Incompatible canvas or reference white colors caused the failure of the entire batch.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DifferentCanvasOrReferenceWhiteRejectsTheWholeBatch(bool differentWhite)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var original = context.Editor.Snapshot;
        var valid = await WriteSourceAsync(context.DirectoryPath, "valid", CreateTemplate());
        var source = CreateTemplate();
        source = differentWhite ? source with { ReferenceWhiteNits = 100 } : source with { Width = 1280 };
        var incompatible = await WriteSourceAsync(context.DirectoryPath, "incompatible", source);
        context.Dialogs.OpenPaths = [valid, incompatible];

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.NotNull(context.Session.LastError);
        AssertRejected(context, original);
        Assert.Empty(Directory.Exists(context.Session.ProjectDirectory)
            ? Directory.GetFiles(context.Session.ProjectDirectory, "*", SearchOption.AllDirectories) : []);
    }

    /// <summary>Source media and unreferenced bad resources will not be transferred to the target project or blocked from being used.</summary>
    [Fact]
    public async Task SourceMediaAndUnusedMissingImageAreExcludedWithoutReadingThem()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var source = CreateTemplate();
        var media = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, "missing-video.mkv");
        var unusedImage = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.IMAGE, "missing-unused.png", new string('0', 64));
        source = source with
        {
            Assets = source.Assets.Add(media).Add(unusedImage),
            Media = new(media.Id, 0, null, MediaTime.Zero)
        };
        context.Dialogs.OpenPaths = [await WriteSourceAsync(context.DirectoryPath, "references", source)];

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.Null(context.Session.LastError);
        Assert.Null(context.Editor.Snapshot.Media);
        Assert.Equal(ProjectAssetKind.IMAGE, Assert.Single(context.Editor.Snapshot.Assets).Kind);
        Assert.Single(context.Editor.Snapshot.Subtitles);
        Assert.Equal(0, context.Dialogs.UnavailableMediaRequests);
    }

    /// <summary>Merge and save to retain the current media, project position, and independently copied images.</summary>
    [Fact]
    public async Task MergeSaveAndReopenKeepCurrentMediaAndCopiedResourcesAfterSourceRemoval()
    {
        using var target = new TemporaryWorkbenchDirectory();
        using var sources = new TemporaryWorkbenchDirectory();
        await using var context = new ProjectMediaPathTestContext();
        await context.Session.Styles.Completion;
        var media = Path.Combine(target.Path, "target-video.mkv");
        await File.WriteAllTextAsync(media, "media fixture");
        await context.Session.OpenMediaAsync(media, true);
        context.Dialogs.SavePath = Path.Combine(target.Path, "target.aeginext");
        await context.Session.ExecuteCommandAsync(WorkbenchCommand.SAVE_PROJECT);
        await context.Session.Controller.SeekAsync(new(1, 10));
        var original = context.Session.Editor.Snapshot;
        var position = context.Session.Controller.Snapshot.Position;
        var history = context.Session.ApplicationContext.RecentProjects.Entries.ToArray();
        var probeCount = context.ProbePaths.Count;
        var timelineState = context.Session.TimelineViewState;
        var source = CreateTemplate() with { Width = 1, Height = 1 };
        var sourceMedia = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, "missing-source.mkv");
        source = source with
        {
            Assets = source.Assets.Add(sourceMedia), Media = new(sourceMedia.Id, 0, null, MediaTime.Zero)
        };
        var path = await WriteSourceAsync(sources.Path, "member", source);
        context.Dialogs.OpenPaths = [path];

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.Null(context.Session.LastError);
        Assert.Equal(original.Media, context.Session.Editor.Snapshot.Media);
        Assert.Equal(original.Assets[0], context.Session.Editor.Snapshot.Assets[0]);
        Assert.Equal(media, context.Session.Controller.Snapshot.FilePath);
        Assert.Equal(position, context.Session.Controller.Snapshot.Position);
        Assert.Equal(probeCount, context.ProbePaths.Count);
        Assert.Equal(context.Dialogs.SavePath, context.Session.ProjectPath);
        Assert.Equal(target.Path, context.Session.ProjectDirectory);
        Assert.Equal(history, context.Session.ApplicationContext.RecentProjects.Entries);
        Assert.Same(timelineState, context.Session.TimelineViewState);
        Assert.Equal(1, context.Session.Editor.Snapshot.Assets.Count(asset => asset.Kind == ProjectAssetKind.MEDIA));
        var importedAsset = Assert.Single(context.Session.Editor.Snapshot.Assets.Where(asset => asset.Kind == ProjectAssetKind.IMAGE));
        Assert.Equal(ImageBytes(), await File.ReadAllBytesAsync(ProjectAssetLocation.Resolve(importedAsset, target.Path)));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
        await context.Session.ExecuteCommandAsync(WorkbenchCommand.SAVE_PROJECT);
        Assert.Null(context.Session.LastError);
        context.Dialogs.OpenPath = context.Session.ProjectPath;
        await context.Session.ExecuteCommandAsync(WorkbenchCommand.OPEN_PROJECT);

        Assert.Null(context.Session.LastError);
        Assert.Equal(media, context.Session.Controller.Snapshot.FilePath);
        Assert.Single(context.Session.Editor.Snapshot.Subtitles);
        var savedImage = Assert.Single(context.Session.Editor.Snapshot.Assets.Where(asset => asset.Kind == ProjectAssetKind.IMAGE));
        Assert.Equal(importedAsset, savedImage);
        Assert.Equal(ImageBytes(), await File.ReadAllBytesAsync(ProjectAssetLocation.Resolve(savedImage, target.Path)));
    }

    /// <summary>Invalid draft is blocked, and the text that is being edited remains unchanged.</summary>
    [Fact]
    public async Task InvalidSubtitleDraftBlocksThePickerAndPreservesDraftAndHistory()
    {
        var template = CreateTemplate();
        await using var context = new WorkspaceSessionTestContext(template);
        await context.InitializeAsync();
        context.Session.SelectCue(template.Subtitles[0].Id);
        context.Session.ViewModel.Subtitles.Rows[0].EndText = "invalid";
        var original = context.Editor.Snapshot;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.Same(original, context.Editor.Snapshot);
        Assert.Equal("invalid", context.Session.ViewModel.Subtitles.Rows[0].EndText);
        Assert.Equal(0, context.Dialogs.OpenFilesRequests);
        Assert.False(context.Editor.CanUndo);
        Assert.False(context.Session.IsProjectBusy);
    }

    /// <summary>Direct model changes that occur during file selection will not be overwritten by expired merges.</summary>
    [Fact]
    public async Task ChangedSnapshotWhilePickerIsOpenCancelsMergeWithoutOverwritingTheNewEdit()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var path = await WriteSourceAsync(context.DirectoryPath, "member", CreateTemplate());
        context.Dialogs.PendingOpenFiles = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);
        await context.Dialogs.OpenFilesShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        context.Editor.Apply("Concurrent edit", document => document with { Name = "Edited while selecting" });
        var changed = context.Editor.Snapshot;
        var undo = context.Editor.UndoLabel;
        context.Dialogs.PendingOpenFiles.SetResult([path]);

        await pending;

        Assert.IsType<InvalidOperationException>(context.Session.LastError);
        Assert.Same(changed, context.Editor.Snapshot);
        Assert.Equal(undo, context.Editor.UndoLabel);
        Assert.Empty(context.Editor.Snapshot.Subtitles);
        Assert.False(context.Session.IsProjectBusy);
        Assert.True(context.Editor.Undo());
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>During the process of selecting files for merging, second merges and direct interface reentrances are prohibited.</summary>
    [Fact]
    public async Task PendingPickerDisablesCommandsAndRejectsReentrantMerge()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var original = context.Editor.Snapshot;
        context.Dialogs.PendingOpenFiles = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);
        await context.Dialogs.OpenFilesShown.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(context.Session.IsProjectBusy);
        Assert.False(context.Session.CanExecuteCommand(WorkbenchCommand.MERGE_PROJECT));
        Assert.False(context.Session.CanExecuteCommand(WorkbenchCommand.OPEN_PROJECT));
        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);
        await context.Session.MergeProjectsAsync([Path.Combine(context.DirectoryPath, "missing.aeginext")]);
        Assert.Equal(1, context.Dialogs.OpenFilesRequests);
        context.Dialogs.PendingOpenFiles.SetResult([]);
        await pending;

        Assert.Null(context.Session.LastError);
        AssertRejected(context, original);
    }

    /// <summary>Closing this will release the selected suspended files and cancel any unsent merges.</summary>
    [Fact]
    public async Task DisposingSessionCancelsPendingPickerWithoutPublishingChanges()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var original = context.Editor.Snapshot;
        context.Dialogs.PendingOpenFiles = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);
        await context.Dialogs.OpenFilesShown.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await context.Session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        context.Dialogs.PendingOpenFiles.TrySetResult([]);

        Assert.Null(context.Session.LastError);
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.True(context.Session.IsClosing);
        Assert.False(context.Session.CanExecuteCommand(WorkbenchCommand.MERGE_PROJECT));
    }

    /// <summary>The pre-emptive cancellation of the direct integration does not involve reading any files, nor does it alter the target project.</summary>
    [Fact]
    public async Task PreCancelledDirectMergeLeavesSnapshotAndErrorUntouched()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var original = context.Editor.Snapshot;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await context.Session.MergeProjectsAsync([Path.Combine(context.DirectoryPath, "missing.aeginext")], cancellation.Token);

        Assert.Null(context.Session.LastError);
        AssertRejected(context, original);
        Assert.Equal(0, context.Dialogs.OpenFilesRequests);
    }

    /// <summary>The repeated source paths must be completely rejected to prevent the accidental import of content related to the same members.</summary>
    [Fact]
    public async Task DuplicateSourcePathsAreRejectedBeforeAnyMutation()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var path = await WriteSourceAsync(context.DirectoryPath, "member", CreateTemplate());
        context.Dialogs.OpenPaths = [path, path];
        var original = context.Editor.Snapshot;

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.NotNull(context.Session.LastError);
        AssertRejected(context, original);
    }

    /// <summary>Neither project nor backup restoration can be used as a regular merge source.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveProjectOrBackupSourceIsRejected(bool backup)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        await context.Session.CreateProjectAsync(new ProjectCreationRequest("active", context.DirectoryPath));
        var path = context.Session.ProjectPath!;
        if (backup)
        {
            path = await ProjectBackupStore.WriteAsync(context.Editor.Snapshot, path, DateTimeOffset.UtcNow, 20);
        }
        context.Dialogs.OpenPaths = [path];
        var original = context.Editor.Snapshot;
        var history = context.Session.ApplicationContext.RecentProjects.Entries.ToArray();

        await context.Session.ExecuteCommandAsync(WorkbenchCommand.MERGE_PROJECT);

        Assert.NotNull(context.Session.LastError);
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.False(context.Session.IsProjectBusy);
        Assert.Equal(history, context.Session.ApplicationContext.RecentProjects.Entries);
    }

    private static ProjectDocument CreateTemplate()
    {
        var cue = new SubtitleLine { Start = new(1), End = new(2), Text = "Original" };
        var asset = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.IMAGE, "image.png",
            Convert.ToHexStringLower(SHA256.HashData(ImageBytes())));
        var subtitle = new ProjectLayer
        {
            Name = "Subtitle", Kind = LayerKind.SUBTITLE, SubtitleId = cue.Id, Start = cue.Start, End = cue.End
        };
        var shapeTrack = new ProjectTrack { Name = "Shapes" };
        var imageTrack = new ProjectTrack { Name = "Images" };
        var shape = new ProjectLayer
        {
            TrackId = shapeTrack.Id, Name = "Shape", Kind = LayerKind.SHAPE, Start = new(1), End = new(3),
            Shape = new(ShapeKind.RECTANGLE, 30, 40), Opacity = 0.5,
            Transform = new() { X = 25, Y = 35, Rotation = 12 }
        };
        var image = new ProjectLayer
        {
            TrackId = imageTrack.Id, Name = "Image", Kind = LayerKind.IMAGE, Start = new(3), End = new(4), Image = new(asset.Id, 1, 1)
        };
        return new()
        {
            Name = "Shared template", Assets = [asset], Tracks = [ProjectTrack.Default, shapeTrack, imageTrack],
            Subtitles = [cue], Layers = [subtitle, shape, image]
        };
    }

    private static ProjectDocument CreateBranch(ProjectDocument template, string text, MediaTime start)
    {
        var cue = template.Subtitles[0] with { Start = start, End = start + new MediaTime(5, 3), Text = text };
        var subtitle = template.Layers[0] with { Start = cue.Start, End = cue.End };
        return template with { Subtitles = [cue], Layers = template.Layers.SetItem(0, subtitle) };
    }

    private static async Task<string> WriteSourceAsync(string rootDirectory, string name, ProjectDocument document,
        bool writeImage = true)
    {
        var directory = Path.Combine(rootDirectory, name);
        Directory.CreateDirectory(directory);
        if (writeImage)
        {
            await File.WriteAllBytesAsync(Path.Combine(directory, "image.png"), ImageBytes());
        }
        var path = Path.Combine(directory, name + ".aeginext");
        await ProjectStore.SaveAsync(document, path);
        return path;
    }

    private static void AssertImportedBranch(ProjectDocument source, ProjectDocument merged, SubtitleLine cue,
        ProjectLayer subtitle, string destination)
    {
        Assert.Equal(JsonSerializer.Serialize(source.Subtitles[0] with { Id = cue.Id }), JsonSerializer.Serialize(cue));
        var offset = merged.Layers.IndexOf(subtitle);
        var shape = merged.Layers[offset + 1];
        var image = merged.Layers[offset + 2];
        Assert.NotEqual(source.Layers[0].Id, subtitle.Id);
        Assert.Equal(JsonSerializer.Serialize(source.Layers[0] with { Id = subtitle.Id, TrackId = subtitle.TrackId, SubtitleId = cue.Id }),
            JsonSerializer.Serialize(subtitle));
        Assert.Equal(JsonSerializer.Serialize(source.Layers[1] with { Id = shape.Id, TrackId = shape.TrackId }),
            JsonSerializer.Serialize(shape));
        Assert.NotEqual(subtitle.TrackId, shape.TrackId);
        Assert.NotEqual(shape.TrackId, image.TrackId);
        Assert.Equal(JsonSerializer.Serialize(source.Layers[2] with { Id = image.Id, TrackId = image.TrackId, Image = image.Image }),
            JsonSerializer.Serialize(image));
        var asset = merged.Assets.Single(item => item.Id == image.Image!.AssetId);
        Assert.Equal(ProjectAssetKind.IMAGE, asset.Kind);
        Assert.NotEqual(source.Assets[0].Id, asset.Id);
        Assert.Equal(source.Layers[2].Image! with { AssetId = asset.Id }, image.Image);
        Assert.True(File.Exists(ProjectAssetLocation.Resolve(asset, destination)));
        Assert.Equal(ImageBytes(), File.ReadAllBytes(ProjectAssetLocation.Resolve(asset, destination)));
        ProjectValidator.Validate(merged);
    }

    private static void AssertRejected(WorkspaceSessionTestContext context, ProjectDocument original)
    {
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.False(context.Session.IsProjectBusy);
        Assert.Empty(context.Session.ApplicationContext.RecentProjects.Entries);
    }

    private static byte[] ImageBytes() => Convert.FromBase64String(IMAGE_BASE64);
}

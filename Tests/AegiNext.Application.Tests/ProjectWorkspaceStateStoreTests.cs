using System.Text;
using System.Text.Json;
using AegiNext.Application.Workspace;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Tests;

public sealed class ProjectWorkspaceStateStoreTests
{
    [Fact]
    public async Task ConcurrentFieldUpdatesPreserveSiblingProjectsAndPlatformViewports()
    {
        var directory = Directory.CreateTempSubdirectory("aeginext-workspace-");
        try
        {
            var firstPath = Path.Combine(directory.FullName, "First.aeginext");
            var secondPath = Path.Combine(directory.FullName, "Second.aeginext");
            var firstId = Guid.NewGuid();
            var secondId = Guid.NewGuid();
            var desktop = new ProjectWorkspaceStateStore(firstPath, firstId);
            var phone = new ProjectWorkspaceStateStore(firstPath, firstId, "ios");
            var sibling = new ProjectWorkspaceStateStore(secondPath, secondId);
            var position = new MediaTime(1001, 30_000);
            var desktopViewport = new WorkspaceTimelineViewport(2, 80, 30);
            var mobileViewport = new WorkspaceTimelineViewport(4, 120, 10);
            var track = Guid.NewGuid();
            await Task.WhenAll(
                desktop.UpdateAsync(state => state with { LoopPlayback = true, Viewport = desktopViewport }),
                phone.UpdateAsync(state => state with { Position = position, Viewport = mobileViewport }),
                new ProjectWorkspaceStateStore(firstPath, firstId).UpdateAsync(state =>
                    state with { Timeline = state.Timeline with { CollapsedTrackIds = [track] } }),
                sibling.UpdateAsync(state => state with { FollowPlayback = false }));

            var loaded = Assert.IsType<ProjectWorkspaceState>(await desktop.ReadAsync());
            Assert.Equal(desktopViewport, loaded.Viewport);
            Assert.Equal(position, loaded.Position);
            Assert.True(loaded.LoopPlayback);
            Assert.Equal(track, Assert.Single(loaded.Timeline.CollapsedTrackIds));
            Assert.Equal(mobileViewport, (await phone.ReadAsync())?.Viewport);
            Assert.False((await sibling.ReadAsync())?.FollowPlayback);
            Assert.Null(await new ProjectWorkspaceStateStore(firstPath, secondId).ReadAsync());
            Assert.False(File.Exists(firstPath));
            Assert.False(File.Exists(secondPath));
            Assert.Single(directory.GetFiles("*.json", SearchOption.AllDirectories));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void PendingFieldsMergeWithoutOverwritingOtherState()
    {
        var id = Guid.NewGuid();
        var cue = Guid.NewGuid();
        var track = Guid.NewGuid();
        var effect = new TimelineEffectClipId(Guid.NewGuid(), new(AnimationProperty.POSITION));
        var existing = new ProjectWorkspaceState
        {
            CueId = cue, FollowPlayback = false, Timeline = new() { ExpandedAnimationClips = [effect] }
        };
        var pending = new ProjectWorkspaceState { LoopPlayback = true, Timeline = new() { CollapsedTrackIds = [track] } };
        var bytes = ProjectWorkspaceStateStore.Write([], "Project.aeginext", id, existing);
        var previous = Assert.IsType<ProjectWorkspaceState>(ProjectWorkspaceStateStore.Read(bytes, "Project.aeginext", id));
        var updated = ProjectWorkspaceStateStore.Merge(previous, pending, ["loopPlayback", "collapsedTrackIds"]);
        var next = ProjectWorkspaceStateStore.Write(bytes, "Project.aeginext", id, updated);
        var result = Assert.IsType<ProjectWorkspaceState>(ProjectWorkspaceStateStore.Read(next, "Project.aeginext", id));
        Assert.True(result.LoopPlayback);
        Assert.False(result.FollowPlayback);
        Assert.Equal(cue, result.CueId);
        Assert.Equal(track, Assert.Single(result.Timeline.CollapsedTrackIds));
        Assert.Equal(effect, Assert.Single(result.Timeline.ExpandedAnimationClips));
        Assert.Throws<InvalidDataException>(() =>
            ProjectWorkspaceStateStore.Write("{\"version\":2,\"projects\":{}}"u8, "Project.aeginext", id, pending));
    }

    [Fact]
    public void PreservesDeepExtensionDataWhenUpdatingProjectState()
    {
        var id = Guid.NewGuid();
        const int EXTENSION_DEPTH = 40;
        var extension = new string('[', EXTENSION_DEPTH) + "0" + new string(']', EXTENSION_DEPTH);
        var input = Encoding.UTF8.GetBytes($$"""{"version":1,"projects":{},"extension":{{extension}}}""");
        var next = ProjectWorkspaceStateStore.Write(input, "Project.aeginext", id, new() { LoopPlayback = true });

        Assert.True(ProjectWorkspaceStateStore.Read(next, "Project.aeginext", id)?.LoopPlayback);
        using var document = JsonDocument.Parse(next);
        var value = document.RootElement.GetProperty("extension");
        for (var index = 0; index < EXTENSION_DEPTH; index++)
        {
            value = value[0];
        }

        Assert.Equal(0, value.GetInt32());
    }
}

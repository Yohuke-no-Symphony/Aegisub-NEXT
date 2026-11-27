using AegiNext.Desktop.Workspace;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class ProjectFileLeaseTests
{
    [Fact]
    public void PathRemainsExclusiveUntilItsOwnerDisposesTheLease()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var project = Path.Combine(directory.Path, "project.aeginext");
        var other = Path.Combine(directory.Path, "other.aeginext");

        using var owner = Assert.IsType<ProjectFileLease>(ProjectFileLease.TryAcquire(directory.Path, project));
        Assert.Null(ProjectFileLease.TryAcquire(directory.Path, project));
        using var otherOwner = Assert.IsType<ProjectFileLease>(ProjectFileLease.TryAcquire(directory.Path, other));

        owner.Dispose();
        using var nextOwner = Assert.IsType<ProjectFileLease>(ProjectFileLease.TryAcquire(directory.Path, project));
        Assert.Equal(owner.Key, nextOwner.Key);
    }

    [Fact]
    public void AliasDirectoryAndRealDirectoryHaveTheSameLease()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var directory = new TemporaryWorkbenchDirectory();
        var parent = Directory.CreateDirectory(Path.Combine(directory.Path, "source")).FullName;
        var alias = Path.Combine(directory.Path, "alias");
        Directory.CreateSymbolicLink(alias, parent);
        var realPath = Path.Combine(parent, "project.aeginext");
        var aliasPath = Path.Combine(alias, "project.aeginext");

        using var owner = Assert.IsType<ProjectFileLease>(ProjectFileLease.TryAcquire(directory.Path, realPath));
        Assert.Equal(owner.Key, ProjectFileLease.GetKey(aliasPath));
        Assert.Null(ProjectFileLease.TryAcquire(directory.Path, aliasPath));
    }
}

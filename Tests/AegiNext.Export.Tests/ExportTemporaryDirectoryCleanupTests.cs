namespace AegiNext.Export.Tests;

/// <summary>It can be verified that the temporary directory only performs bounded asynchronous retries in case of shared lock conflicts.</summary>
public sealed class ExportTemporaryDirectoryCleanupTests
{
    private const int SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int LOCK_VIOLATION = unchecked((int)0x80070021);
    private static readonly TimeSpan[] retryDelays =
    [
        TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(500)
    ];

    /// <summary>If there is a conflict between shared locks and byte locks, the process will wait and try again. After the conflict is resolved, the entire directory will be deleted.</summary>
    [Theory]
    [InlineData(SHARING_VIOLATION)]
    [InlineData(LOCK_VIOLATION)]
    public async Task TransientLockFailuresRetryUntilTheDirectoryIsDeleted(int hResult)
    {
        using var directory = new ExportTestDirectory();
        var temporary = Directory.CreateDirectory(Path.Combine(directory.Path, "temporary")).FullName;
        var attempts = 0;
        var delays = new List<TimeSpan>();

        await ExportTemporaryDirectoryCleanup.DeleteAsync(temporary, path =>
        {
            Assert.Equal(temporary, path);
            if (++attempts < 3)
            {
                throw new IOException("The temporary video is locked.", hResult);
            }

            Directory.Delete(path, true);
        }, delay =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });

        Assert.Equal(3, attempts);
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50) }, delays);
        Assert.False(Directory.Exists(temporary));
    }

    /// <summary>Do not delete the directory again until the asynchronous process is completed.</summary>
    [Fact]
    public async Task RetryWaitsForTheInjectedDelayBeforeDeletingAgain()
    {
        using var directory = new ExportTestDirectory();
        var temporary = Directory.CreateDirectory(Path.Combine(directory.Path, "temporary")).FullName;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var task = ExportTemporaryDirectoryCleanup.DeleteAsync(temporary, path =>
        {
            if (++attempts == 1)
            {
                throw new IOException("The temporary video is locked.", SHARING_VIOLATION);
            }

            Directory.Delete(path, true);
        }, _ => release.Task).AsTask();
        try
        {
            Assert.Equal(1, attempts);
            Assert.False(task.IsCompleted);
            Assert.True(Directory.Exists(temporary));
            release.SetResult();
            await task;

            Assert.Equal(2, attempts);
            Assert.False(Directory.Exists(temporary));
        }
        finally
        {
            release.TrySetResult();
            await task;
        }
    }

    /// <summary>Continuous lock conflicts are propagated as an original exception after eight attempts have been made. The maximum waiting time is 500ms.</summary>
    [Theory]
    [InlineData(SHARING_VIOLATION)]
    [InlineData(LOCK_VIOLATION)]
    public async Task PersistentLockFailureStopsAtTheRetryLimit(int hResult)
    {
        using var directory = new ExportTestDirectory();
        var attempts = 0;
        var delays = new List<TimeSpan>();
        var failure = new IOException("The temporary video remains locked.", hResult);

        var error = await Assert.ThrowsAsync<IOException>(() => ExportTemporaryDirectoryCleanup.DeleteAsync(directory.Path, _ =>
        {
            attempts++;
            throw failure;
        }, delay =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        }).AsTask());

        Assert.Same(failure, error);
        Assert.Equal(8, attempts);
        Assert.Equal(retryDelays, delays);
    }

    /// <summary>File missing, disk full, and general IO errors are all transmitted directly. Avoid retrying recoverable failures.</summary>
    [Theory]
    [InlineData(unchecked((int)0x80070002))]
    [InlineData(unchecked((int)0x80070070))]
    [InlineData(unchecked((int)0x80131620))]
    public async Task OtherIoFailuresAreNotRetried(int hResult)
    {
        using var directory = new ExportTestDirectory();
        var attempts = 0;
        var delays = 0;
        var failure = new IOException("The directory cannot be deleted.", hResult);

        var error = await Assert.ThrowsAsync<IOException>(() => ExportTemporaryDirectoryCleanup.DeleteAsync(directory.Path, _ =>
        {
            attempts++;
            throw failure;
        }, _ =>
        {
            delays++;
            return Task.CompletedTask;
        }).AsTask());

        Assert.Same(failure, error);
        Assert.Equal(1, attempts);
        Assert.Equal(0, delays);
    }

    /// <summary>Permission denial does not involve any conflicts with shared locks. It must be propagated immediately.</summary>
    [Fact]
    public async Task PermissionFailuresAreNotRetried()
    {
        using var directory = new ExportTestDirectory();
        var attempts = 0;
        var delays = 0;
        var failure = new UnauthorizedAccessException("The directory cannot be accessed.");

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ExportTemporaryDirectoryCleanup.DeleteAsync(directory.Path, _ =>
        {
            attempts++;
            throw failure;
        }, _ =>
        {
            delays++;
            return Task.CompletedTask;
        }).AsTask());

        Assert.Same(failure, error);
        Assert.Equal(1, attempts);
        Assert.Equal(0, delays);
    }

    /// <summary>When the root directory no longer exists, it is considered that the cleanup is complete.</summary>
    [Fact]
    public async Task MissingRootDirectoryIsAlreadyCleaned()
    {
        using var directory = new ExportTestDirectory();
        var temporary = Path.Combine(directory.Path, "missing");
        var attempts = 0;
        var delays = 0;

        await ExportTemporaryDirectoryCleanup.DeleteAsync(temporary, _ =>
        {
            attempts++;
            throw new DirectoryNotFoundException("The root directory is missing.");
        }, _ =>
        {
            delays++;
            return Task.CompletedTask;
        });

        Assert.Equal(1, attempts);
        Assert.Equal(0, delays);
        Assert.False(Directory.Exists(temporary));
    }

    /// <summary>An exception occurs when the sub-path is missing, but the root directory still exists. This situation will not be reported as a success. All errors will be corrected accordingly.</summary>
    [Fact]
    public async Task MissingChildDirectoryDoesNotHideAnExistingRoot()
    {
        using var directory = new ExportTestDirectory();
        var attempts = 0;
        var delays = 0;
        var failure = new DirectoryNotFoundException(Path.Combine(directory.Path, "missing-child"));

        var error = await Assert.ThrowsAsync<DirectoryNotFoundException>(() => ExportTemporaryDirectoryCleanup.DeleteAsync(directory.Path, _ =>
        {
            attempts++;
            throw failure;
        }, _ =>
        {
            delays++;
            return Task.CompletedTask;
        }).AsTask());

        Assert.Same(failure, error);
        Assert.Equal(1, attempts);
        Assert.Equal(0, delays);
        Assert.True(Directory.Exists(directory.Path));
    }

    /// <summary>The root directory that is deleted during the waiting period for the lock to be released can still be cleaned up properly.</summary>
    [Fact]
    public async Task ADirectoryRemovedDuringRetryIsAlreadyCleaned()
    {
        using var directory = new ExportTestDirectory();
        var temporary = Directory.CreateDirectory(Path.Combine(directory.Path, "temporary")).FullName;
        var attempts = 0;
        var delays = new List<TimeSpan>();

        await ExportTemporaryDirectoryCleanup.DeleteAsync(temporary, _ =>
        {
            if (++attempts == 1)
            {
                throw new IOException("The temporary video is locked.", SHARING_VIOLATION);
            }

            throw new DirectoryNotFoundException("The root directory was removed concurrently.");
        }, delay =>
        {
            delays.Add(delay);
            Directory.Delete(temporary, true);
            return Task.CompletedTask;
        });

        Assert.Equal(2, attempts);
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(25) }, delays);
        Assert.False(Directory.Exists(temporary));
    }
}

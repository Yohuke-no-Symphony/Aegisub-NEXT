using AegiNext.Application.Tasks;
using AegiNext.Desktop.Rendering;

namespace AegiNext.Desktop.Settings.UserData;

internal sealed class UserDataCacheCleanupTask(string directory, FontNamePreviewCache previews)
    : AegiTask<(long DeletedBytes, int FailedCount)>
{
    public override string Name => "Tasks.UserDataCacheCleanup";
    public override IReadOnlyCollection<AegiTaskResource> Resources => [AegiTaskResource.DeferredStoragePath(directory)];

    protected override Task<(long DeletedBytes, int FailedCount)> ExecuteResultAsync(AegiTaskExecutionContext context)
    {
        context.ReportProgress(new(Name));
        return previews.ClearDiskAsync(directory, () => context.EnterCommit(), context.CancellationToken);
    }
}

using AegiNext.Application.Tasks;

namespace AegiNext.Desktop.Settings.UserData;

internal sealed class UserDataScanTask(string directory) : AegiTask<UserDataUsageSnapshot>
{
    public override string Name => "Tasks.UserDataScan";
    public override IReadOnlyCollection<AegiTaskResource> Resources => [AegiTaskResource.DeferredStoragePath(directory)];

    protected override Task<UserDataUsageSnapshot> ExecuteResultAsync(AegiTaskExecutionContext context)
    {
        context.ReportProgress(new(Name));
        var token = context.CancellationToken;
        return Task.Run(() => UserDataUsageScanner.Scan(directory, token), token);
    }
}
